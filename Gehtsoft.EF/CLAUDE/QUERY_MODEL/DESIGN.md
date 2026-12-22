# Query model — design

*Drafted 2026-12-17. Status: **implemented on the branch `query-model`** by phases 0–9 of `PLAN.md`; what
changed on the way is in the outcome of each phase plan. Type and member names below are those of the design, the
code has the final ones. Names must not collide with the SQL-parser
CodeDom (`SqlSelectStatement`, `SqlBinaryExpression`, `SqlStatement`, …) or with
`System.Linq.Expressions`.*

## 1. Motivation

Today every layer produces SQL **text** on the first call. `GetAlias()` returns `"alias.col"`,
`ConditionBuilder` appends to a `StringBuilder`, and the dialect layer (`GetOp`, `GetSqlFunction`,
`JsonExtract`, `GeometryFunction`) is string-in / string-out. Four places render an expression tree
to text independently: `ConditionBuilder`, the LINQ `ExpressionCompiler`, `GetStrExpression` in the
SQL-parser runners and `GetStrExpression` in OData.

Because text cannot be inspected or changed, the code works around it:

| Workaround | Where |
|---|---|
| Alias / column / parameter placeholders, resolved by regex on every execute | `QueryNames`, `SqlQuery.cs:408` |
| Oracle statement cache switched off for builder texts | `OracleQuery.cs` |
| `Replace("owner.", "entityN.")` to move a WHERE into another statement | `DynamicPropertiesSaver.cs:137` |
| "Does the WHERE read `_props`" answered by `ToString().Contains(tableName)` | `DynamicPropertiesSaver.cs` |
| `Replace("FROM t AS ", "FROM (SELECT * FROM t) AS ")` | `MySql8UpdateQueryBuilder.cs:25` |
| `Substring(With.Length)` to hoist a CTE | `MssqlSelectQueryBuilder.cs:32` |
| `Replace("''", "'")` on rendered DDL, plus the `forDdl` flag | Oracle `AlterTableQueryBuilder.cs:36`, `JsonExtract` |
| `rightSide.StartsWith("(")` to decide on parentheses | `SqlLanguageSpecifics.cs:467-488` |
| GROUP BY completion by string equality of expressions | `SelectQueryBuilder.BuildGroupBy` |
| `IsInsert` by sniffing `"INSERT "` | `SqlQuery.cs:66` |
| `new TableDescriptor("(SELECT …)")` standing for a subquery | `SelectQueryBuilder`, `HierarchicalSelectQueryBuilder` |
| Scalar-injection guard with bypass entry points for generated JSON / geo text | `AddRawJsonExpressionTo…`, `SuppressScalarProtection` |
| FROM walked twice because ON text needs aliases that do not exist yet | `SelectRunner.cs:96-98` |
| `ResetResultset()` on a built query to reuse it as a count | `ODataProcessor.cs:264` |

And there are things that cannot be done at all:

- A dynamic property must be projected **before** it is filtered, ordered, grouped or used in HAVING
  (the condition is rendered when it is written). Documented in the archived
  `DYNAMIC_PROPERTIES/PHASE_3/PHASE_3_PLAN.md`.
- One predicate cannot be used in two statements (`CLAUDE/ENTITY_WHERE_PROBLEM.md`).
- `PrepareQuery` of `MssqlSelectQueryBuilder` and `InsertSelectQueryBuilder` **mutates** the builder
  (adds an ORDER BY, adds a resultset column), so rendering twice is not safe.

## 2. Decisions already made (NG, 2026-12-17)

- Generated SQL must be **equivalent**, not byte-identical.
- The external interface **may change**. There are no drivers outside the repository.
- A subquery is a **live node**: it is compiled together with the outer query.
- **No string aliases**: `GetAlias()` and every other API that returns an alias string go away.
  A reference is an object.
- **No raw SQL fragments** anywhere in the model. A raw **whole statement** stays, at the
  `SqlDbQuery` level only (`GetQuery(string)`), and cannot be embedded into a model.
- Placeholders (`QueryNames`) disappear entirely.
- People **keep using the builders**; the model was not meant to be a public API. Opening it is
  acceptable, but not a goal (§11.0).
- The public DDL builders (`CreateTableBuilder`, `AlterTableQueryBuilder`, `DropTableBuilder`,
  `CreateIndexBuilder`, `DropIndexBuilder`, `CreateViewBuilder`, `DropViewBuilder`) **stay**, as
  facades. What goes is `TableDdlBuilder` and the driver subclasses.
- A builder or query changed after it was compiled **throws**.
- Oracle paging is rendered as `OFFSET … FETCH`. Oracle 11 is no longer supported.
- A dynamic property behaves **like a nullable column**: an absent property is NULL (§7.1).

## 3. Goals and non-goals

**Goals**

- Builders build an object model. Text appears once, in a per-driver generator.
- The model can be edited in any order until it is compiled; compiling does not change it.
- A predicate can be copied to another statement.
- One generator per dialect, with a standard one to inherit from.
- DDL goes through the same model and generator; `TableDdlBuilder` and the per-driver DDL builder
  subclasses are removed.

**Non-goals** (the model makes them possible; this design does not deliver them)

- New query features: window functions, a public CTE API, identifier quoting.
- Lifting LINQ restrictions such as "`Where` after `Take` throws".
- Any change to MongoDB, entity discovery, catalogue storage, transactions or the resiliency policy.
- Cleaning up `TableDescriptor` oddities that are not about SQL text (name-only descriptors passed to
  ALTER, the `"dummytable"` FK marker, the lazily cached `ColumnInfo.FullName`).

## 4. Layers

```
Facades:  SelectQueryBuilder / ConditionBuilder · EntityQuery.Where · LINQ · SQL parser · OData
    │ build
Model with logical nodes        (entity layer: dynamic-property references)
    │ lowering — common code, not per driver
Model, SQL nodes only           (one or several statements)
    │ generator of the driver:  rewrite (tree → tree), then render (tree → text), then package
CompiledCommand / CompiledScript
    │
SqlDbQuery → DbCommand
```

There is **one node framework**, not two parallel class hierarchies. Almost everything an entity
query says resolves to SQL nodes at the moment it is said: a property path resolves to a column of a
source object as soon as the entity is in the query, which also keeps `ColumnNotFound` thrown early.
The entity layer adds only:

- a small set of **logical nodes** that a common lowering pass replaces with SQL nodes (§7);
- the **result binding** of a query (which result column feeds which property, and how it is decoded);
- the **operation planner** for operations that need more than one statement (§8).

## 5. The model

### 5.1 Common rules

- **Expressions are immutable.** They can be shared between statements freely.
- **Statements are mutable containers**: lists of sources, result columns, assignments; the `Where`
  and `Having` expressions are replaceable properties.
- **Structural equality** on every node. Two column references are equal when they name the same
  source *object* and the same column. Two sources are equal only when they are the same object.
- **Clone with a source map.** `Clone` deep-copies a statement or an expression. Sources that belong
  to the copied subtree are replaced by their copies; references to outer sources are kept, unless
  the map says otherwise. `Rebind(from, to)` on an expression is the special case used to move a
  predicate to another statement.
- **Freeze on compile.** The first compile of a statement freezes it and every statement nested in
  it; a later mutation throws. To get a variant, clone. Today such a change is silently ignored,
  because the text is already cached.
- **A copy remembers its origin.** Lowering and rewrite return copies, while binders hold the
  result-column objects of the original statement. So every copied result column keeps a link to the
  column it was copied from, and the compiled `ResultColumns` map back to the original objects.
  A column added by a rewrite has no origin and is hidden from readers.
- **No copy without a change.** Lowering and each rewrite return the *same instance* when they have
  nothing to do, so a plain query costs one walk of the tree and one render per query object.

### 5.2 Sources (what stands in FROM)

A source is an object with identity. It has no alias; the renderer gives it one.

| Node | Meaning |
|---|---|
| `SqlTableSource(TableDescriptor)` | A table or a view. |
| `SqlQuerySource(query)` | A derived table. Its columns are the result columns of the query. Replaces the `TableDescriptor("(SELECT …)")` behind `QueryTableDescriptor`. |
| `SqlCteSource(cte)` | A reference to a CTE of an enclosing statement. |
| `SqlHierarchySource(table, parentColumn, root, idOnly)` | The walk of a self-referencing table, with output columns `id`, `parent`, `level`. The dialect turns it into a recursive CTE or into `CONNECT BY`. |

A `SqlSelect` keeps a flat list of `SqlFromItem { Source, JoinType, On }`, the shape
`QueryBuilderEntity` has today. The first item is the root and has no join.

### 5.3 Expressions

Every expression knows its result `DbType` where it can be known, whether it is a **predicate** or a
**value**, and whether it contains an aggregate.

| Node | Notes |
|---|---|
| `SqlColumnRef(source, column)` | Column of a table source. |
| `SqlOutputRef(source, resultColumn)` | Column of a derived source, a CTE or a hierarchy. |
| `SqlValue(value, DbType)` | A bound value. Becomes a parameter at compile; the generator names it. May carry an encoding tag (§7.2). |
| `SqlParam(name, DbType?)` | A named parameter the caller binds later with `BindParam`. |
| `SqlValueList(items)` | The right side of `IN (…)`. |
| `SqlLiteral(value)` | An inline constant: `NULL`, a boolean, an integer or a real number. **Strings are not allowed**; a string in DML is always a `SqlValue`. |
| `SqlBinary(op, left, right)` | `=`, `<>`, `<`, `<=`, `>`, `>=`, `LIKE`, `+`, `-`, `*`, `/`, concatenation. |
| `SqlLogical(And / Or, operands)`, `SqlNot(operand)` | Replace `LogOp` flags and brackets. |
| `SqlIsNull(operand, negated)` | |
| `SqlIn(operand, list or subquery, negated)`, `SqlExists(subquery, negated)` | |
| `SqlSubquery(query)` | A query used as a scalar value or as the operand of `IN` / `EXISTS`. |
| `SqlAggregate(AggFn, argument, distinct)` | `argument == null` is `COUNT(*)`. |
| `SqlCall(SqlFunctionId, arguments)` | The portable function set (`Upper`, `Year`, `ToInteger`, `Now`, `LinuxSeconds`, …). |
| `SqlNamedCall(name, arguments, DbType?, isAggregate)` | A vendor function by name. The name is validated as an identifier. The only escape hatch inside the model. |
| `SqlCase(whens, else)` | |
| `SqlJsonValue(column, path, DbType)` | The path is validated, as `ValidateJsonPath` does today. |
| `SqlGeoFunction(SqlGeoFunctionId, a, b, srid, tolerance)`, `SqlGeoPredicate(SqlGeoPredicateId, a, b, distance)` | |

Points that differ from today's behaviour and are preserved by the facades, not by the model:

- `AggFn.Count` with an argument renders `COUNT(DISTINCT x)` today, while `SqlFunctionId.Count`
  renders `COUNT(x)`. The model has an explicit `distinct` flag; each facade sets it to match what it
  produces today.
- The renderer owns operator precedence and parentheses. Today `GetOp` emits `a = b` with no
  parentheses and every caller adds its own.

`SqlExpr` (the expression base class) carries the static factory: `SqlExpr.Value(…)`,
`SqlExpr.Param(…)`, `SqlExpr.Call(…)`, `SqlExpr.Case(…)`, `SqlExpr.Null`, and so on. A column
reference is not created by the factory; a caller gets it from the builder or the query that owns
the source (§11.0).

### 5.4 Statements

| Node | Content |
|---|---|
| `SqlSelect` | `With`, `From`, `Columns`, `Distinct`, `Where`, `GroupBy`, `Having`, `OrderBy`, `Skip`, `Limit`. |
| `SqlUnion` | Queries with an `ALL` flag each, and an ORDER BY over result columns. |
| `SqlInsert` | Target table; assignments (column, expression) **or** a source query with a target column list; `IdentityMode` (generated by the database / explicit values); `ReturnGeneratedKey`. |
| `SqlUpdate` | Target table source, assignments, `Where`. |
| `SqlDelete` | Target table source, `Where`. |
| `SqlBatch` | An ordered list of statements meant to run together. |
| DDL operations | §10. |

A **result column** is an object: `SqlResultColumn { Expression, Name?, DbType, Decoder }`.
Binders and readers hold the column object, never its position; positions are assigned at compile.
`Name` is set only when the caller asked for one; otherwise the renderer names the column.
The list of columns is editable (insert, remove, replace).

What disappears from the statements, compared to today's builders:

- `InsertQueryBuilder`'s autoincrement virtuals (`HasExpressionForAutoincrement`,
  `ExpressionForAutoincrement`, `BuildQuery`). The statement says *what* (`IdentityMode`,
  `ReturnGeneratedKey`); the dialect decides *how* (`nextval`, `OUTPUT INSERTED`, `RETURNING … INTO`,
  `SET IDENTITY_INSERT`, sequence resync).
- The geometry auto-wrap written into `InsertQueryBuilder` and `UpdateQueryBuilder`. It becomes a
  common rewrite: an assignment to a geometry column whose expression is a plain value or parameter
  is wrapped into `SqlGeoFunction(FromWkb, …, srid)`.

## 6. Compile contract

```
CompiledCommand
    Text                 final command text, packaging included
    Kind                 Select / Insert / Update / Delete / Ddl / Batch
    Parameters           name, DbType, direction, and the value for parameters that came from SqlValue
    ResultColumns        ordinal, name, DbType, decoder, and the SqlResultColumn it came from
    GeneratedKey         none / first resultset / output parameter (name)

CompiledScript           an ordered list of CompiledCommand
```

- A `SqlValue` becomes a parameter named by the generator (`p0`, `p1`, … in render order, skipping
  names taken by `SqlParam`). A `SqlParam` keeps its name and is bound by the caller.
- Aliases are assigned by the generator: one counter per command, so a name is never shadowed in a
  nested scope. The same model gives the same text every time.
- `SqlDbQuery` receives a `CompiledCommand`: it sets the text, binds the value parameters and keeps
  `ResultColumns` and `Kind`. `QueryNameResolver`, `ResolveNames`, the Oracle `HasPlaceholders` check
  and `IsInsert` text sniffing are removed.
- Compilation happens at the first `PrepareQuery` / `Execute`, as entity queries do today.
- `AQueryBuilder.Query` stays as a **read-only text output** for diagnostics and tests.
  Text never flows back into the model.

**Names a caller can see** in a dynamic row (`ReadOneDynamic`) or pass to `Field(name)`: the explicit
`Name` when given; otherwise the column name for a plain column reference when it is unique in the
resultset; otherwise a generated name. The exact rule is a planning detail; it must be deterministic.

## 7. Logical nodes and lowering

Lowering is common code in the entity layer. It takes a statement that may contain logical nodes and
returns statements that contain none. It never changes its input. A generator that meets a logical
node throws.

### 7.1 Dynamic properties

`DynamicPropertyRef(ownerSource, name, valueType)` is an expression that stands for the value of a
dynamic property. It can be used anywhere: resultset, WHERE, ORDER BY, GROUP BY, HAVING.

**Semantics: an absent property is NULL**, as for a nullable regular column. With three owners
(A has `color = 5`, B has `color = 7`, C has no `color`):

| Condition | Result |
|---|---|
| `color = 5` | A |
| `color <> 5` | B |
| `NOT (color = 5)` | B |
| `color <> 5 OR color IS NULL` | B and C |

This is what LINQ does today (it always joins the side table), and what the fluent `Where` does when
the property was projected first. The fluent `Where` **without** a projection renders a subquery
today and returns B and C for `NOT (color = 5)`; that result changes. Positive comparisons are not
affected.

Lowering decides per key (owner source, name, value type), looking at the **whole** statement:

- If the reference occurs outside a simple WHERE comparison (resultset, ORDER BY, GROUP BY, HAVING,
  or inside a larger expression), the side table is joined once (`LEFT JOIN … ON owner = pk AND
  name = value`) and every occurrence becomes a column of that join.
- Otherwise each simple comparison `ref op value` in WHERE becomes
  `pk IN (SELECT owner FROM props WHERE name = value AND column op value)`. This form is an
  optimisation and is used only where it gives the same rows as the join: when the comparison is
  not under a `NOT`.
- A comparison under a `NOT` uses the join. Where there is no FROM to join into (UPDATE, DELETE),
  the negation is moved inside the subquery: `pk IN (SELECT owner … AND NOT (column op value))`.

So the order of calls no longer matters, and `AddDynamicPropertyToOrderBy` no longer requires a prior
projection. The compared value is encoded to its storage form (bool → 0/1, DateTime → ticks) by the
lowering; a projected column gets the matching decoder.

**The absence check.** The fluent dynamic-property condition has `Eq`, `Neq`, `Gt`, `Ge`, `Ls`, `Le`
and `Like` today; `IsNull` / `NotNull` are added. Values live in a column per type (`v_int`,
`v_str`, `v_real`) and the fluent condition takes the type from the compared value, which an absence
check does not have. So in the fluent API "is null" means "the owner has no row with this name,
whatever its type" (`pk NOT IN (SELECT owner FROM props WHERE name = value)`); in LINQ the type
comes from `Get<T>`, so it is NULL in the joined column of that type. *(Confirmed by NG, 2026-12-17.)*

UPDATE and DELETE have no FROM to join into, so there a dynamic-property reference is allowed only
in a WHERE comparison and always takes a subquery form. In any other position of an UPDATE or DELETE
the lowering throws; this is not possible today either.

### 7.2 Value encoding and result decoding

- A value compared with a JSON `bool` / `DateTime` extraction must be encoded per dialect
  (`JsonEncodeValue`). A common pass tags the `SqlValue` with the encoding; the generator applies it
  when it emits the parameter.
- A result column gets a decoder from its expression: JSON (`JsonDecodeValue`), dynamic property
  (`DynamicPropertiesValueMapper.Decode`) or geometry WKB. This replaces the index-keyed registries
  in `SelectEntitiesQueryBase` (`RegisterJsonColumn`, `TryGetDynamicPropertyColumn`).

### 7.3 What stays an abstract SQL node down to the dialect

JSON extraction, geometry functions and predicates, `SqlFunctionId` functions, paging, the
hierarchy source, CTEs. They differ per database, so the dialect renders or rewrites them.

## 8. Multi-statement operations

One entity operation can need several statements and client-side steps. This is an **execution
plan** built in the entity layer, not something the generator does.

```
EntityOperationPlan      ordered steps, optionally inside a (nested) transaction
    Execute(statement or batch)
    MaterializeKeys(select)                     → key set
    ForEachBatch(keys, size, statement template)
```

The planner reads the model and the capability flags. It keeps today's shapes of the cascades:

| Case | Plan |
|---|---|
| Delete by a condition on regular columns | One batch: delete side rows `WHERE owner IN (SELECT pk FROM owner WHERE P′)`, then delete owners `WHERE P`. |
| Delete by a condition that reads the side table | Materialize the matching keys; then, in a nested transaction, delete side rows and owners by key batches. |
| Update with dynamic properties | Materialize keys; update owner columns by the original condition; apply property changes by key batches. |
| Insert or delete of one entity with dynamic properties | Owner statement plus a batch over the side table. |

`P′` is `P` cloned and rebound to the source of the inner select. "Reads the side table" is a walk of
the lowered tree. This is the fix `ENTITY_WHERE_PROBLEM.md` asked for, without a separate predicate
recorder.

## 9. Generator

### 9.1 Shape

```
SqlGenerator                              standard SQL; one subclass per dialect
    Compile(statement)        → CompiledCommand
    CompileScript(statements) → CompiledScript
    Rewrite(statement)        → statement         override point 1: tree → tree, input untouched
    Render…(node, writer)                         override point 2: one virtual method per node kind
    Package(…)                                    blocks, terminators, generated-key read-back
```

The generator is stateless and is obtained from the connection. Builders are no longer subclassed
per driver, so the `Get…Builder` factory methods of the connections stop being virtual.

The `SqlWriter` holds the text, the scope stack (source → alias), the parameter collector and the
result-column collector.

### 9.2 Standard rewrites

| Rewrite | Driven by | Replaces |
|---|---|---|
| Predicate ↔ value normalisation (`CASE WHEN p THEN @true ELSE @false END`, `value = @true`; the bool constants are bound values the driver encodes, since Oracle stores `'true'`/`'false'` — Phase 0 spike B) | whether a boolean is a value in the dialect (an optimisation only: the general form is correct everywhere) | `AsCondition` in the LINQ compiler |
| GROUP BY completion with the non-aggregate result columns | `AllNonAggregatesInGroupBy` | string comparison in `BuildGroupBy` |
| ORDER BY added when paging needs one | MSSQL | mutation in `MssqlSelectQueryBuilder.PrepareQuery` |
| Hierarchy source → recursive CTE or `CONNECT BY` | dialect | five `…HierarchicalSelectQueryBuilder` classes |
| CTE hoisting to the top-level statement | MSSQL | `With` property and `Substring(With.Length)` |
| Derived-table wrap of the target table read by a subquery of UPDATE / DELETE | `SelfReferenceInDeleteAllowed == false` | `MySql8UpdateQueryBuilder.TransformSubquery` |
| `FromWkb` wrap of values assigned to geometry columns | column metadata | code in the insert and update builders |

### 9.3 Rendering rules

- References to the target of UPDATE / DELETE are qualified by the table name by default (SQLite
  does not allow an alias there); other sources get aliases. This was the reason for
  `RealignQualifier`; now it is a rendering choice.
- A reference to a source that is neither in the current statement nor in an enclosing one is a
  **compile error** with a message that names the source. Today such a query is sent to the server.
- Parentheses come from the precedence of the nodes.
- Paging is a rendering matter in every dialect, Oracle included (`OFFSET … FETCH`). The `rownum`
  wrap and `PagingSupport.Emulated` are removed.

### 9.4 Packaging

Packaging knows the context a statement is placed in, so the renderers do not. A statement is
rendered once, normally; when it goes inside `EXECUTE IMMEDIATE '…'`, packaging doubles the quotes of
the whole text. This removes the `forDdl` flag, the hand-doubled quotes in the Oracle builders and
`Replace("''", "'")`.

Packaging also decides whether several statements go into one command or into several. Today that
choice is split between `MultiSqlQueryBuilder` (one command) and the ALTER path (one command each),
and the multi-statement command needed driver-specific fixes (archived
`DYNAMIC_PROPERTIES/KNOWN_ISSUES.md`).

### 9.5 `SqlDbLanguageSpecifics` after the split

| Stays (capabilities, types, value codecs) | Moves into the generator |
|---|---|
| `DbName`, `Supports…`, `…Supported` flags, `SelfReferenceInDeleteAllowed`, `AllNonAggregatesInGroupBy`, `IndexForFKCreatedAutomatically` | `GetOp`, `GetLogOp`, `CloseLogOp`, `GetAggFn`, `GetSqlFunction` |
| `TypeName`, `TypeToDb`, `ToDbValue`, `TranslateValue`, `MapType` | `JsonExtract`, `GeometryFunction`, `GeometryPredicate`, `GeometryColumnDDL` |
| `JsonEncodeValue`, `JsonDecodeValue` | `FormatValue` |
| `MinDate` … `MaxTimestamp`, `MaxNumericValue`, `CaseSensitiveStringComparison` | `PreBlock`, `PostBlock`, `PreQueryInBlock`, `PostQueryInBlock`, `StatementTerminator`, `TerminateWithSemicolon` |
| `ParameterPrefix` (binding), `AutoincrementReturnedAs`, `IndexName` | `ParameterInQueryPrefix`, `TableAliasInSelect`, `SelectRequiresLimitWhenOffsetIsSet`, `GetParameterGroupBuilder` |

## 10. DDL

### 10.1 Operations

DDL operations are statements of the model. Their input is the existing metadata: `TableDescriptor`,
`ColumnInfo`, `CompositeIndex`.

| Operation | Notes |
|---|---|
| `CreateTable(table)`, `DropTable(table)` | |
| `AddColumn(table, column)`, `DropColumn(table, column)` | Geometry columns are columns with geometry metadata, not a separate kind. |
| `CreateIndex(table, definition)`, `DropIndex(table, definition)` | One operation; the definition is a single column, a composite (with function and JSON fields) or a spatial index. |
| `CreateView(name, select)`, `DropView(name)` | The select is a model, compiled with the view. |

`CatalogDiff` already produces a pure list of `CatalogChange`; the controllers map each change to an
operation. The dynamic-properties side table is one more `CreateTable` / `DropTable`.

There is no "alter column" operation. `CatalogEntityController` refuses a `CatalogChangeKind.AlterColumn`
change on purpose (`CatalogColumnAlterNotSupported`, to be done by a coded patch), and that stays.

### 10.2 Generation

Each dialect has a DDL generator next to its DML generator. It turns one operation into an **ordered
list of statements**; packaging then produces a `CompiledScript`. Expressions inside DDL (functional
and JSON index fields) are model expressions rendered by the DML generator.

"Do nothing if the object is not there" is part of a drop operation, and the dialect renders it in
the text, as today: `IF OBJECT_ID(…) IS NOT NULL` on MSSQL, `DROP … IF EXISTS` on PostgreSQL and
MariaDB, a PL/SQL block that swallows the error on Oracle, a prepared-statement guard on MySQL 8.
Nothing of it reaches the executor.

Everything that is dialect knowledge moves into the DDL generator:

- autoincrement, which is spread over three layers today (`TypeName` for MSSQL and PostgreSQL, a
  keyword in the DDL builder for MySQL and SQLite, a sequence in `HandleAfterQuery` for Oracle);
- constraint and index names, NOT NULL rules, "needs an index" rules;
- spatial index statements, written once instead of twice per driver.

### 10.3 What is removed

- `TableDdlBuilder` and its five driver subclasses: the fragment helper that holds the dialect
  knowledge today.
- Every driver subclass of the DDL builders: `…CreateTableBuilder`, the per-driver
  `AlterTableQueryBuilder`, `…DropTableBuilder`, `…DropIndexBuilder`, `…DropViewBuilder`
  (about 18 classes).
- The three copies of the composite-index column logic and the two places that name a
  single-column index.

The public builder classes themselves (`CreateTableBuilder`, `DropTableBuilder`,
`AlterTableQueryBuilder`, `CreateIndexBuilder`, `DropIndexBuilder`, `CreateViewBuilder`,
`DropViewBuilder`) stay as thin facades over the operations, with their current outputs: one text,
or an array of texts for ALTER.

## 11. Public API after the change

### 11.0 What is public and what is internal

People keep using the builders. The model is an implementation detail, with one exception.

| Part | Visibility |
|---|---|
| Builders and entity queries (the facades) | public, as today |
| The expression type `SqlExpr` and its factory methods | **public, opaque**: a caller can create an expression and pass it to a builder, but cannot look inside it. Needed because expressions replace the removed string inputs. |
| `QueryBuilderEntity` | public: the handle of a source in a query. It has no alias any more. |
| Reference objects returned by `GetReference` | public, opaque; a reference **is** an `SqlExpr` |
| Node classes, statements, sources, clone / rebind, lowering | internal |
| Generator, writer, compiled command and script | internal |

- A column reference is obtained where the source lives: `builder.GetReference(column, entity)` at
  the low level, `query.GetReference(path)` or `GetReference(type, occurrence, property)` at the
  entity level. No public API takes an internal source type.
- A subquery is still passed as a **builder**: `.Query(builder)` in a condition, and
  `AddTable(queryBuilder, joinType)` to put it into FROM. The library reads the builder's statement
  internally, so passing a subquery does not require access to the model.
- `AQueryBuilder` can no longer be subclassed outside the friend assemblies: a builder is a facade
  over an internal statement.
- The in-repo assemblies that need the internals get them through `InternalsVisibleTo`. The SQL
  parser, FTS and the tests have it today; the five drivers and OData must be added.
- Opening more of the model later does not break anyone; closing something that was public does.
  That is the reason to start closed.

### 11.1 Facades that stay

The fluent builders stay as thin facades that build the model.

- `SelectQueryBuilder`, `UnionQueryBuilder`, `InsertQueryBuilder`, `InsertSelectQueryBuilder`,
  `UpdateQueryBuilder`, `DeleteQueryBuilder`, `HierarchicalSelectQueryBuilder`, `MultiSqlQueryBuilder`.
- The DDL builders: `CreateTableBuilder`, `AlterTableQueryBuilder`, `DropTableBuilder`,
  `CreateIndexBuilder`, `DropIndexBuilder`, `CreateViewBuilder`, `DropViewBuilder`, and the
  `Get…Builder` methods of the connection that return them.
- `ConditionBuilder` / `SingleConditionBuilder`: `Property`, `Parameter`, `Parameters`, `Query`,
  `Reference`, the comparison verbs, the function wraps (`Sum`, `Upper`, `Year`, …), groups,
  `JsonValue`, `GeoPredicate`, `GeoScalar`.
- `QueryBuilderEntity` as the facade of a source: `Table`, `JoinType`, `On`.
- Every entity query type and its factory method in `EntityConnection`. `Where.Property(path)…Value(v)`,
  `PropertyOf<T>`, `DynamicPropertyOf<T>`, `JsonProperty`, `GeoPredicateOf`, the lambda overloads.
- `GetReference(…)`, returning a reference object.

### 11.2 Additions

- An expression accepted wherever a string was: `AddToResultset(expr, alias)`,
  `AddOrderBy(expr, direction)`, `AddGroupBy(expr)`, `AddUpdateColumn(column, expr)`,
  `SetColumnValue(column, expr)` on insert, `.Expression(expr)` as a side of a condition.
- `.Value(object, DbType)` on the low-level condition builder (a bound value; today only the entity
  level has it).
- `AddTable(queryBuilder, joinType)` on the select builder: a select, a union or a hierarchy as a
  source, with references to its result columns.
- An editable resultset on the select builders (remove, replace, reorder).
- `IsNull` / `NotNull` on the dynamic-property condition (§7.1).

### 11.3 Removals

| Removed | Use instead |
|---|---|
| `GetAlias(…)`, `IInQueryFieldReference.Alias`, `InQueryName.Alias`, `QueryBuilderEntity.Alias` | the reference or source object |
| `Raw(string)`, `Add(LogOp, string)`, `Add(LogOp, string, CmpOp, string)` on all three condition builders | `.Expression(expr)` and the typed verbs |
| `PropertyName`, `PropertyOfName`, `ReferenceName`, `ParameterName`, `ParameterList`, and the string-returning `Parameter`, `Parameters`, `Value`, `Query` helpers | not needed; they existed to compose raw text |
| `AddExpressionToResultset(string, …)`, `AddOrderByExpr(string)`, `AddGroupByExpr(string)` | the expression overloads |
| `AddUpdateColumnExpression(column, string)`, `AddUpdateColumnByExpression(property, string)`, `SetColumnValueExpressions` | the expression overloads |
| `SingleConditionBuilder.Value(string)` (renders a double-quoted literal) | a bound value |
| `SelectQueryBuilderResultsetItem.Expression`, `SelectQueryBuilderByItem.Expression` (text) | the expression node |
| The text of `QueryTableDescriptor` (the table named `({query})`); the descriptor stays as the list of the result columns, names and types (Phase 8 decision 5 b) | `AddTable(queryBuilder, …)` for a query as a source |
| `SingleEntityQueryConditionBuilder.ParameterName` / `ParameterNames` | nothing; an auto parameter has no name before compile. Used only by the obsolete compatibility extensions and one legacy test. |
| `RawSqlQueryBuilder`, `GetRawSqlQueryBuilder` | `GetQuery(string)` |
| `ParameterGroupQueryBuilder`, `GetParameterGroupBuilder` | `SqlValueList` |
| `QueryNames`, `QueryNameResolver`, `SqlDbQuery.ResolveNames` | nothing |
| `WhereParamPrefix`, `CopyParametersFrom` | nothing; values travel with their tree |
| `SuppressScalarProtection` on builders | nothing; see §12 |
| The `[Obsolete]` backward-compatibility extension classes that take or produce text | nothing |
| The driver subclasses of the DDL builders, `TableDdlBuilder` | the DDL generator (§10); the public DDL builders stay |
| The string renderers of `SqlDbLanguageSpecifics` (§9.5) | the generator |

`EF.md`, `skill/SKILL.md` and the docgen sources describe several of these and must follow.

## 12. Injection protection

The model cannot carry caller text into DML: `SqlLiteral` takes no strings, function names and
aliases are validated identifiers, JSON paths are validated. `ContainsScalar`, the bypass entry
points for generated JSON and geometry text, and `SuppressScalarProtection` on builders are removed.
`SqlInjectionProtectionPolicy.ProtectFromScalarsInQueries` applies to `GetQuery(string)` only.

DDL default values are the one place a string literal is rendered (`FormatValue`); that stays inside
the DDL generator with its current restrictions.

## 13. Consumers

| Consumer | Change |
|---|---|
| LINQ `ExpressionCompiler` | `Result` becomes an expression node. Its `Params` list goes away (values are `SqlValue`); `HasAggregates`, `DynamicPropertyType`, `JsonValueType` become properties of the node. `Take(0)` becomes a false literal predicate instead of the text `1 = 0`. Boolean normalisation moves to the generator. |
| `QueryableEntityProvider` | Reads rows through result-column descriptors instead of `TryGetJsonColumn(i)` / `TryGetDynamicPropertyColumn(i)`. |
| SQL parser (`Gehtsoft.EF.Db.SqlDb.Sql`) | The CodeDom stays the parse tree. The runners translate it to the model instead of calling `GetStrExpression`. A correlation name becomes a source, which fixes the self-join that cannot be told apart, removes the double FROM pass and addresses `KNOWN_BUGS.md` item 4. Constants become `SqlValue`. |
| OData | `GetStrExpression` becomes a translation to nodes. Collection literals and keys become values (today `LiteralText` and `id.ToString()` are pasted into the text). "Is the key already in the resultset" becomes node equality. The count variant is a clone with another projection. |
| FTS | Aggregate HAVING, `ToInteger(column)` (today the bare column name with no alias) and the `ftsparam` placeholders become nodes. `FtsSelectQueryBuilder` returns a select. |
| `GenericEntityAccessor` | Only the manual `WhereParamPrefix` assignment is removed. |
| Instance lock | `{now} + @lease`, `"NULL"`, `"0"` become `SqlCall(LinuxSeconds) + SqlParam`, `SqlExpr.Null`, a literal. |
| Dynamic properties | `RealignQualifier`, `ConditionReferencesProps`, `BuildMatchedIdsSelect` are replaced by clone / rebind and a tree walk. `DynamicPropertyConditionBuilder` and `DynamicPropertyProjection.EnsureJoin` are replaced by the logical node and its lowering. |
| `MultiDeleteEntityQuery`, `MultiUpdateEntityQuery` | Become plans (§8). |
| Binders | `SelectQueryResultBinder` binds to result-column objects. `UpdateQueryToTypeBinder` keeps binding parameters by column name and reads the generated-key style from the compiled command; whether a command is an insert is the caller's argument (Phase 9 gate: `insert` required, `SqlDbQuery.IsInsert` removed). |
| Schema controllers | `CreateEntityController`, `CatalogEntityController`, `EfPatchProcessor`, the instance lock table: build DDL operations and run scripts. |
| MongoDB | None. It shares only the enums and the context interfaces. |

## 14. Open points

None. Every point raised by the drafts was closed by NG on 2026-12-17 and is recorded in §2 and §7.1.

**Read for this design, and how.** The core builders, the entity builders and queries, the LINQ
provider and the driver overrides were read directly. The DDL builders and controllers, the SQL
parser, OData, FTS and the query pipeline were inventoried by sub-agents and spot-checked. Not read:
`EntityQueries/Context/ContextQuery.cs` (the `IEntityContext` implementation) and the per-driver
hierarchical builders of MySQL and SQLite. The plan should confirm these before relying on §13.

## 15. Verification

- **Behaviour tests on every driver** are the main proof of equivalence: they run the queries
  against real databases.
- **The AST tier** (23 test files parse the generated text with `SqlTest.g4`) keeps working as long
  as a test does not depend on alias names.
- **Existing tests are changed only with NG's explicit permission** (rule of 2026-12-17; see
  `PLAN.md` §1.2). The text asserts (31 in 9 files), `QueryNamesTest`, `RawSqlQueryBuilderTest` and
  the tests of the removed string API are candidates to propose, not changes to make.
- **New tiers:** model tests (equality, clone and rebind, freeze, lowering) and generator tests per
  dialect, including "the same model renders the same text twice".

## 16. Notes for planning (not a plan)

- The low-level builders, the entity layer, LINQ, the SQL parser and OData all feed **text** into
  the same builders today, so removing text input at the bottom affects every consumer at once.
  A raw node that is `internal`, exists only during the transition and is deleted at the end would
  let the layers move one at a time. Whether to allow it is the first decision of the plan.
- The standard generator can call the existing string renderers of `SqlDbLanguageSpecifics` for
  leaf nodes at first and absorb them later.
