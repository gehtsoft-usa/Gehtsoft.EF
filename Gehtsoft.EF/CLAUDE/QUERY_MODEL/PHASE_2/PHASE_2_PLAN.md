# Phase 2 — Low-level DML builders become facades (plan)

*Drafted 2026-12-17. Status: **approved by NG 2026-12-17, with the recommendations of §6 (decisions 1–5).**
Part of `../PLAN.md` (approved, Gate 1). The
rules of `../PLAN.md` §1 apply; in particular §1.2: existing tests are not changed without NG's explicit
permission; new tests go into new files.*

## 1. Goal

`ConditionBuilder`, `SelectQueryBuilder`, `UnionQueryBuilder`, `InsertQueryBuilder`,
`InsertSelectQueryBuilder`, `UpdateQueryBuilder`, `DeleteQueryBuilder` and `HierarchicalSelectQueryBuilder`
build a statement of the model; `PrepareQuery` compiles it with the dialect's generator; `Query` returns the
compiled text. The driver subclasses of these builders are deleted; what they do moves into the dialect
generators. Every caller (entity layer, LINQ, SQL parser, OData, FTS, instance lock) keeps working unchanged,
through the string API and the transitional node.

After this phase every DML statement the library sends is produced by the generator. The command still leaves
the builder as text (`Query`), as today; values the caller binds are bound by the caller, as today.

## 2. Scope

**In:** the builders above; `QueryBuilderEntity` as the facade of a source; the driver builder subclasses
(deleted) and the dialect generators (filled in); the behaviour changes listed in §2.1.

**Out:**

- DDL builders (Phase 3); `MultiSqlQueryBuilder`, which only joins the texts of other builders (it stays until
  DDL builders are facades too, Phase 3; `../PLAN.md` lists it under Phase 2); `RawSqlQueryBuilder` and `ParameterGroupQueryBuilder` (text by nature,
  removed in Phase 9); every caller of the builders (Phases 4–7).
- **Live subqueries.** A builder used inside another builder (`.Query(builder)`, `AddToResultset(builder)`,
  `AddUpdateColumnSubquery`, `QueryTableDescriptor` in `AddTable`) stays a **text snapshot**, taken when it is
  used, exactly as today. A subquery that follows later changes of its builder is a behaviour change; it moves
  to Phase 4, with a census of the callers that change a builder after using it.
- **Bound values.** `Query` is a string, so nothing carries a value from the builder to the command. The
  facades create no `SqlValue`; the boolean normalisation (it binds `@true` / `@false`) is off for the facades'
  compiles. Both come with Phase 4, when the entity layer executes `CompiledCommand` (`../PLAN.md`, Phase 4,
  steps 1 and 2 already put them there).
- **The out-of-scope check as an exception** (`../PLAN.md`, Phase 2, step 5) — proposed to move to Phase 4,
  decision 3 of §6.
- **The public expression API** (`../PLAN.md`, Phase 2, step 6) — proposed to move to Phase 4, decision 4.

### 2.1 Behaviour changes in this phase

Each is its own commit or is named in the corpus review of step 9:

1. Oracle paging is `OFFSET … FETCH` instead of the `rownum` wrap (step 6).
2. Oracle insert-select no longer adds the `nextval` column to the caller's select builder; the SQL is the
   same. No existing test reads that builder's `Resultset` after the insert (checked: the insert-select tests
   in `SqlDb`, `Entity`, `Legacy`, `JsonProperties`, `DynamicProperties`, `Geo`).
3. The MSSQL select builder no longer changes its own state in `PrepareQuery` (today it adds an ORDER BY item
   for paging and sets `Limit` / `Skip` to 0 when every column is an aggregate). The text of that command is
   the same; a builder prepared again after a change (`ResetResultset` for a count) no longer carries the
   added ORDER BY. The corpus shows whether any caller hits it.

**Constraints from existing tests** (they may not change, §1.2):

- `DummySqlConnection` overrides `GetHierarchicalSelectQueryBuilder` and `GetAlterTableQueryBuilder`, so those
  two connection methods stay overridable (`DESIGN.md` §9.1 said the `Get…Builder` methods would stop being
  virtual; for these two that is not possible without changing the test infrastructure).
- `SqlDb/SqlQueryBuilder/Select.cs` derives from `HierarchicalSelectQueryBuilder` through its protected
  constructor and overrides `PrepareQuery`; `QueryTableDescriptor` calls `PrepareQuery`. That class keeps its
  public and protected shape.
- `InsertQueryBuilder.ParameterToken` stays (used by two geo tests).
- `DummyDbSpecifics` derives from `Sql92LanguageSpecifics`; the standard generator stays its generator.
- A hierarchy is used as a subquery on every connection but MySQL (`HierarchicalSelectTest`:
  `Where.Property(…).In().Query(treeSelect)` with `IdOnlyMode`; `SelectEntityTreeQueryBuilder`).

**Existing tests to change: none expected.** An existing test that turns red is reported to NG with the reason
before anything is done about it (§1.2).

## 3. Rules for the transition

These hold for every step and are checked by new tests.

1. **Transitional names are stable.** Transitional text written by a caller (`GetAlias`, `PropertyName`,
   `Where.ToString()`, `AddExpressionToResultset("…")`) refers to a source by its transitional name, so a
   source keeps its name through every step of a compile:
   - the facades build statements directly; they never copy one with the cloner (a clone gets new names, as
     Phase 1 does on purpose);
   - a rewrite that changes a statement builds a new statement that **shares** the unchanged sources;
   - a rewrite that **replaces** a source gives the new source the old one's transitional name. No rewrite of
     this phase replaces a source (MySQL 8 stays a text operation, Oracle `nextval` adds a column to a
     statement that shares the sources); the rule is for Phase 4 on, while transitional text still exists.
2. **Explicit groups keep their parentheses.** `SqlLogical` gets a `Parenthesized` flag, set by the facade for
   a group written with `AddGroup` / `And(c => …)` and always rendered in parentheses. The AND-chains that the
   facade gets by splitting a flat frame at OR carry no flag and render flat, as today's text does. (The AST
   tests drop parentheses but compare the tree: `a AND (b AND c)` and `a AND b AND c` are different trees.)
3. **GROUP BY completion compares rendered text** while transitional text exists: a result column is "already
   grouped" when its text in transitional mode equals the text of a GROUP BY item. Otherwise a column reference
   and the same column written as text (`AddGroupByExpr`) would both end up in GROUP BY, which MSSQL, Oracle
   and PostgreSQL reject. Structural comparison returns in Phase 9 with the transitional node.
4. **A subquery is text.** A builder used in another builder is prepared (if it is not yet) and its `Query` is
   put in as transitional text `(…)`, as today. The one structured exception is MSSQL's `WITH` (step 5): the
   `CompiledCommand` of a select keeps the CTE prefix and the body apart, and an outer select that takes a
   subquery with a prefix registers the prefix as its own transitional CTE text, in front of its own `WITH`
   (today it cuts the text with `Substring`). The path is `ConditionBuilder.Query(builder)`, the one that
   `MssqlConditionBuilder` overrides today; it is how both the hierarchy tests and
   `SelectEntityTreeQueryBuilder` embed a hierarchy (`Where.Property(pk).In().Query(hierarchy)`).

## 4. Steps

Each step is a commit (or a few), green on the full tier (it takes about 5 minutes, so the fast tier is the
full tier in this phase).

### Step 0 — Generator details the facades need

- `SqlLogical.Parenthesized` (rule 2).
- `SqlCompileOptions.NormalizeBooleans` (default on; the facades turn it off, §2).
- GROUP BY completion by rendered text in transitional mode (rule 3).
- **Standalone text of an expression** in transitional mode, for the text-returning parts of the string API
  (`ConditionBuilder.ToString()`, `SelectQueryBuilderResultsetItem.Expression`, `PropertyName` and friends):
  a source not in any scope is named by its transitional name, without a diagnostic.
- **A comparison whose side is transitional text that is not a plain name** keeps today's text: the whole
  predicate is rendered through `SqlDbLanguageSpecifics.GetOp` (today's `IN (…)` / `EXISTS (…)` parenthesis
  rule included) and carried as one transitional condition.
- Transitional CTE text on `SqlSelect` and the prefix / body split of `CompiledCommand` (rule 4).

### Step 1 — ConditionBuilder builds an expression

- **Structure.** A frame per group: a list of `(LogOp, expression)`. A frame becomes an expression by SQL
  precedence, exactly what today's flat text means: the items are split at OR into AND-chains; `NOT` applies to
  its item; the `LogOp` of the first item is ignored except for its `NOT`, as today. A group becomes a
  `Parenthesized` logical node (rule 2). An empty group still throws `WhereBracketIsEmpty`.
- **`SingleConditionBuilder` holds expressions** for its two sides instead of strings:

  | Call | Side becomes |
  |---|---|
  | `Property(column[, entity])`, `Property(aggFn, …)` | column reference (aggregate around it) of the entity's source |
  | `Parameter(name)` / `Parameters(names)` | `SqlParam` / list of `SqlParam` |
  | `Query(builder)`, any builder | transitional text `(…)`, as today (rule 4) |
  | `Raw(text)`, `Value(string)`, `Reference(reference)` | transitional text, as today |
  | `Value(int / double)` | number literal |
  | `JsonValue`, `GeoPredicate`, `GeoScalar` | JSON / geometry nodes |
  | `Sum`, `Upper`, `Year`, … (function wraps) | `SqlCall` / aggregate around the side |
  | `Is(op)` | the comparison, `IN`, `IS [NOT] NULL` or `[NOT] EXISTS` node |

- **The string API keeps working:** `Add(LogOp, string)`, `Add(LogOp, left, op, right)` add transitional
  conditions; `PropertyName`, `ParameterName`, `ParameterList`, `Query(builder)` return the same text as today;
  `ToString()` renders the expression (step 0); `IsEmpty` as today.
- `MssqlConditionBuilder` (it moved a hierarchy's `WITH` into the outer query by cutting text) is deleted; the
  prefix travels as in rule 4.

Must pass unchanged: `SqlDb/SqlQueryBuilder/ConditionBuilder.cs` (AST shape of conditions), the entity
condition tests, everything else.

### Step 2 — SelectQueryBuilder and UnionQueryBuilder build a statement

- `QueryBuilderEntity` wraps a source of the statement; its `Alias` is the source's transitional name, so
  `GetAlias` returns the same text as today. `On` is the entity's `ConditionBuilder`, turned into the join
  condition at compile. `AddTable` (all overloads, the auto-connect search included) adds a `SqlFromItem`.
- Resultset: `AddToResultset(column…)` → column reference (no `AS` without an alias, as today);
  `AddToResultset(aggFn, …)` → aggregate, `COUNT(DISTINCT x)` for a column as today's `GetAggFn` does;
  `AddExpressionToResultset(string, …)` → transitional value; `AddToResultset(SelectQueryBuilder, …)` →
  transitional text `(…)` (rule 4); the JSON and geometry entry points → their nodes. Every generated alias is
  computed by the facade exactly as today (`column{n}` from the builder's counter) and passed as an explicit
  name, so the names `ReadOneDynamic` and `Field(name)` see do not change (`../PLAN.md` §4, item 2).
- `SelectQueryBuilderResultsetItem` keeps `Expression` (text, step 0), `Alias`, `IsAggregate`, `DbType`.
- ORDER BY / GROUP BY: column overloads → column references; `AddOrderByExpr` / `AddGroupByExpr` → transitional
  text. `Distinct`, `Skip`, `Limit`, `Having` as today. GROUP BY completion is the generator's (rule 3).
- `PrepareQuery` compiles in transitional mode, booleans not normalised, and stores the text.
  `ResetResultset` replaces the columns. `QueryTableDescriptor` stays as today (a descriptor named `(…text…)`),
  so a caller that puts it into `AddTable` gets the same text.
- `UnionQueryBuilder` → `SqlUnion`; its checks on column names and types read the parts' result columns.

Must pass unchanged: `SqlDb/SqlQueryBuilder/Select.cs` and `UpdateQueries.cs`, the entity select tests.

### Step 3 — Insert, InsertSelect, Update, Delete build statements

- Insert: columns from the table minus the autoincrement (unless `ignoreAutoIncrement`), `IncludeOnly`,
  `SetParameterNames`, `SetColumnValueExpressions` (the `{param}` token replaced by the parameter, carried as
  transitional text); `ReturnAutoincrement` → `ReturnGeneratedKey`; `ignoreAutoIncrement` → explicit identity.
  The geometry wrap is the generator's (Phase 1).
- InsertSelect: the source is the select builder's statement as it is when the insert is prepared (today the
  insert reads the select's text at that moment too). Oracle's extra `nextval` column becomes a rewrite: a new
  select that shares the sources and has one more result column (rule 1). Today the caller's select gets that
  column added for good; after this step it does not. The SQL is the same; the caller's `Resultset` no longer
  grows (a test reads it → reported to NG).
- Update: `AddUpdateColumn`, `AddUpdateColumnExpression` (delimiter replacement as today, transitional value),
  `AddUpdateColumnSubquery` (transitional text, rule 4), `AddUpdateAllColumns`, `UpdateById`. Delete:
  `DeleteById`.
- Targets are qualified by the table name (Phase 1), which is what `GetAlias` of these builders returns today.

### Step 4 — Hierarchy

- `HierarchicalSelectQueryBuilder` keeps its public and protected shape (constructor, `IdOnlyMode`, virtual
  `PrepareQuery`, `QueryTableDescriptor`) and becomes concrete: its statement selects from a
  `SqlHierarchySource`. `GetHierarchicalSelectQueryBuilder` stays virtual and returns it; the five driver
  subclasses are deleted.
- The dialect generators render the hierarchy: SQLite and PostgreSQL a recursive CTE (the standard form of
  Phase 1, which also names the CTE's own `id` column where today's text names the table's primary key; the
  same rows while the key is called `id`), MSSQL a CTE whose prefix is kept apart (rule 4), Oracle
  `CONNECT BY`, MySQL / MariaDB `FeatureNotSupported` as today.
- New tests: the hierarchy used as `.In().Query(…)` and through `SelectEntityTreeQueryBuilder` on every
  connection but MySQL, `IdOnlyMode` on and off.

### Step 5 — Driver builder logic moves into the dialect generators

| Today (driver subclass) | Becomes |
|---|---|
| MSSQL select: ORDER BY added for paging (first GROUP BY item, else the first entity's key), paging dropped when every column is an aggregate, `OFFSET … ROW FETCH NEXT … ROWS ONLY` | MSSQL rewrite (a new statement sharing the sources, rule 1; the builder's own ORDER BY list is no longer changed) and paging render |
| MSSQL: `WITH` of a hierarchical subquery moved in front of the outer select (`MssqlConditionBuilder`, `Substring`) | prefix / body of `CompiledCommand`, registered by the outer select (rule 4) |
| Oracle select: `rownum` paging wrap | Oracle rewrite (kept as is in this step; changed in step 6) |
| MSSQL / Oracle / PostgreSQL / MySQL / SQLite insert: generated-key read-back (`OUTPUT INSERTED`, `RETURNING … INTO`, `last_value` of the sequence, `LAST_INSERT_ID()`, `last_insert_rowid()`), Oracle `nextval` for the key | dialect render of `SqlInsert` with `ReturnGeneratedKey`; Oracle `nextval` assignment as a rewrite |
| MSSQL `SET IDENTITY_INSERT … ON/OFF`, PostgreSQL sequence resync after an explicit id | dialect packaging of `SqlInsert` with explicit identity |
| Insert-select read-back: MSSQL `OUTPUT INSERTED`, Oracle `BEGIN … currval INTO … END;`, MySQL `SELECT MAX(pk)`, PostgreSQL, SQLite | the same per dialect, for an insert with a source |
| MySQL: empty insert `() VALUES ()` | MySQL override of the empty-insert clause |
| MySQL 8 update: a **SET** subquery reading the target wrapped as `FROM (SELECT * FROM t) AS` | MySQL 8 generator hook on the SET subquery's text, the same replacement as today (the subquery is text, rule 4); WHERE subqueries are not touched, as today. It becomes structural when subqueries are live (Phase 4). A new text-level test with `MySql8LanguageSpecifics` checks that the wrap fires on the text the generator now produces; the live matrix runs both `mysql8@25` and `mariadb@25` |

The compiled command reports the generated-key style (`FirstResultset` / `OutputParameter`), which
`UpdateQueryToTypeBinder` keeps reading from the specifics as today.

### Step 6 — Behaviour change: Oracle paging is `OFFSET … FETCH`

Own commit. Proof: the Oracle paging tests (entity, LINQ, generic accessor, OData) pass before and after; the
corpus diff shows the paging construct only on Oracle.

### Step 7 — The out-of-scope check (proposed: Phase 4, decision 3)

The diagnostic of Phase 1 stays a diagnostic in this phase. As an exception it cannot work while subqueries are
text (rule 4): an inner builder is compiled on its own, often before it is embedded, and a correlated
`Property(column, outerEntity)` in it is a reference to a source outside that compile. With live subqueries
(Phase 4) the inner statement is compiled inside the outer one and the check sees the outer scope. Then: a census
run with the diagnostic recorded, the throw, the negative tests.

### Step 8 — Expression API next to the string API (proposed: Phase 4, decision 4)

What it will be, wherever it lands:

- Public `SqlExpr`: an abstract class with a `private protected` constructor and only internal members, so code
  outside the library can hold and pass an expression but not derive from it or look inside. Every node type
  stays internal.
- A public static factory (name: decision 1): values, parameters, numbers, comparisons, AND / OR / NOT,
  functions, aggregates, CASE. Column references come from the builders that own the sources
  (`builder.Column(column[, entity])`).
- Overloads next to the string ones: `AddToResultset(SqlExpr, …)`, `AddOrderBy(SqlExpr, …)`,
  `AddGroupBy(SqlExpr)`, `.Expression(SqlExpr)` as a side of a condition, `.Query(statement)` for a live
  subquery, `UpdateQueryBuilder.AddUpdateColumn(column, SqlExpr)`, `InsertQueryBuilder.SetColumnValue(column,
  SqlExpr)`. The string overloads stay.
- XML documentation written by the docgen rules (the docgen skill is loaded before it is written). New tests
  only.

In Phase 2 it would have no bound values and no live subqueries (§2), the two things the open model is for
(subqueries were the reason to open it), so it would be published twice.

### Step 9 — Gate

- Full tier twice; corpus diff of the second run against the baseline. **No difference outside these named
  constructs**, each one reviewed and listed in the outcome:
  - parentheses and whitespace that the normaliser does not remove, inside an otherwise equal command;
  - the hierarchical query on SQLite and PostgreSQL (the standard CTE);
  - MSSQL paging (`ROW` / `ROWS`, the added ORDER BY) and a re-prepared MSSQL builder without the old added
    ORDER BY (§2.1, item 3);
  - Oracle paging (step 6).

  Any other difference blocks the gate until it is explained and NG agrees.
- Schema snapshot compare (DDL is untouched, so identical).
- Benchmark: Build and Execute within 10% of the baseline. This is the first phase where the Build path goes
  through the model.
- Coverage and Sonar (quality gate on new code).
- The count of the transitional node per project: whatever the facades need in `Gehtsoft.EF.Db.SqlDb` (fixed in
  the count test at the gate), 0 elsewhere.

## 5. Acceptance

- All existing tests pass unchanged; no existing test file changed.
- Corpus: only the named constructs of step 9. Schema snapshot identical.
- No driver builder subclass of the DML builders left; their behaviour is in the dialect generators.
- Benchmark, coverage and Sonar as in step 9. NG approves the gate.

## 6. Decisions for NG

1. **Name of the public expression factory** (step 8). *Recommendation:* `SqlExpressions` (static class:
   `SqlExpressions.Parameter(…)`, `SqlExpressions.And(…)`). A factory on the abstract `SqlExpr` itself clashes
   with property names of the node classes (seen in Phase 1).
2. **Order.** *Recommendation:* the facades first (steps 1–5, the corpus must show only text constructs and
   §2.1 items 2–3), then Oracle paging (step 6) alone, so that a red test is unambiguous.
3. **The out-of-scope exception moves to Phase 4** (step 7). *Recommendation:* yes; with text subqueries it
   would throw on every correlated subquery.
4. **The public expression API moves to Phase 4** (step 8). *Recommendation:* yes; published once, with values
   and live subqueries. If NG wants it in Phase 2, it comes without `Value(object)` and without
   `.Query(statement)`.
5. **Deviations from `../PLAN.md` Phase 2**, to record there once approved: `MultiSqlQueryBuilder` goes to
   Phase 3; `GetHierarchicalSelectQueryBuilder` and `GetAlterTableQueryBuilder` stay virtual (§2, test
   constraints); MySQL 8 wrap stays a text operation until Phase 4 (step 5).

## 7. Risks

| Risk | Mitigation |
|---|---|
| The facades change the SQL shape that AST tests check (groups, parentheses) | rule 2; plain names unwrapped; a red test stops the step |
| Callers read builder state as text (`Resultset[i].Expression`, `Where.ToString()`, `GetAlias`, `QueryTableDescriptor`) | the text API is kept and rendered from the model in transitional mode (step 0); names stable (rule 1) |
| A rewrite renames a source that caller text refers to | rule 1, with a test per rewrite that renders caller text against the rewritten statement |
| Transitional text and structure duplicate a GROUP BY item | rule 3 |
| The Build path gets slower | benchmark at every step that touches the select builder; the gate allows 10% |
| MSSQL CTE prefix differs from today's text cut | rule 4; the hierarchy-as-subquery tests run on MSSQL in the full tier; the corpus shows any change |
| Today's hierarchy text names the table key on the CTE (`h.pk`), the new one the CTE's `id` | equal while the key is `id` (all current tests); recorded as a fix, not a change, if the corpus shows it |
| The out-of-scope check fires on a legal pattern | it stays a diagnostic until live subqueries (step 7) |
| The MySQL 8 wrap no longer matches the generator's text | a text-level test with `MySql8LanguageSpecifics` (step 5) |

## 8. Outcome

| Step | Commit | Notes |
|---|---|---|
| 0 | `2d6a7a4` | Generator details. GROUP BY completion by text first used the compile's own names, which gave false matches in own mode; fixed in step 1's commit (always transitional names). |
| 1 | `c34d1a8` | `ConditionBuilder` builds expressions. Text written by the caller is **verbatim** transitional text (never put in parentheses), so a flat chain means what it meant. Corpus: one class, a one-predicate group loses its parentheses (`WHERE (x IN (…))` → `WHERE x IN (…)`). `MssqlConditionBuilder` kept until step 4. |
| 2 | `a56361a` | `SelectQueryBuilder` builds a statement. Corpus against the baseline: whitespace and the step 1 class only. `UnionQueryBuilder` moved to step 5 (its parts depend on the MSSQL driver paging). |
| 3, 4 | `a67c7a4` | One commit (they share a generator change). Update / delete facades: SET written `column=value` as before, through the facade compile option `CompactAssignments` (existing geo tests pin that text). Insert / InsertSelect moved to step 5 (their driver subclasses read and change the select builder). Hierarchy: one concrete builder, `SqlGenerator.CompileHierarchy` renders the walk as a query of its own; five driver builders and `MssqlConditionBuilder` deleted. The tests of step 4 are text-level (per dialect) plus the existing live hierarchy tests. |
| perf + 5 | `a800176` | Build was +22–28 % after step 4. Fixed: no walk for caller parameter names in transitional mode, one visitor per compile, no result-column description for the facades (`TextOnly`), lazy text of column items, lazy condition frames, lazy writer collections. Build now +4.6 % (ById), +5.6 % (JoinWhere), +5 % (Tree), +9.2 % (Update), +4.7 % (Linq). |
| 5 | `a800176` | Driver logic in the dialect generators: MSSQL paging (ORDER BY added on a copy, the builder is not changed), Oracle `rownum` wrap (until step 6), insert packaging per dialect (identity insert, OUTPUT INSERTED, RETURNING, `nextval` / `currval`, LAST_INSERT_ID / MAX, `last_value` / `setval`, `last_insert_rowid()`), MySQL empty insert, MySQL 8 SET-subquery wrap (a text hook in `MysqlSqlGenerator`, since a Phase 1 test pins the generator type of mysql8). `UnionQueryBuilder`, `InsertQueryBuilder`, `InsertSelectQueryBuilder` are facades. Every driver subclass of a DML builder is deleted. `BuilderLayout` (was `CompactAssignments`) also lays out INSERT as before (geo tests pin `INSERT INTO t ( a) VALUES (x ) `). `ReturnGeneratedKey` is set only where the dialect reads a key back (`ReturnsGeneratedKeys`; the standard one does not, a Phase 1 test pins that it throws). Oracle's sequence value is transitional text in `Gehtsoft.EF.Db.OracleDb` (count 1). Corpus of step 5 against the baseline: the same classes as step 4, nothing new (insert texts identical after whitespace). Edge left as is: on Oracle an `IncludeOnly` without the key now still gets `nextval` and RETURNING. |
| 6 | `1fe0e4c` | **Behaviour change:** Oracle pages with `OFFSET n ROWS FETCH NEXT m ROWS ONLY`. Every live test passes; the corpus against step 5 changes 304 commands in 41 groups, all on `oracle18@25`, every one from the `rownum` wrap to OFFSET / FETCH (checked group by group). |

Corpus classes seen so far, to be named at the gate:

- whitespace (`LIMIT 1 ;` → `LIMIT 1;`, spaces around `=`);
- a one-predicate group loses its parentheses (FTS queries; checked shape by shape: no AND/OR regrouping);
- the hierarchical query: SQLite and PostgreSQL now the standard recursive CTE; **MSSQL** too changed: `level + 1` is qualified by the CTE alias and the walk selects `id, parent, level` instead of `*` (not named in step 9; to NG at the gate). Oracle unchanged.

For the Phase 4 plan: the transitional node is now created only inside the facades (`ConditionBuilder.Text`, 15 call
sites in `Gehtsoft.EF.Db.SqlDb`), so `TransitionalNodeCountTest` reads 1 there until Phase 9 and cannot measure
Phase 4. Phase 4's acceptance ("count of `EntityQueries` is 0") needs a count of the callers' uses of the string API
(`Add(LogOp, string)`, `Raw`, `AddExpressionToResultset`, `AddOrderByExpr`, `PropertyName`, …) instead.

### 8.1 Gate (step 9), 2026-12-17

The full gate ran at `1fe0e4c`. After it came the gate fixes (`66369c3`): the writer's scopes as a list, S3241, the
scalar guard on parameter names, a group of one condition with caller text keeping its parentheses, a correlated
result column keeping its name. At `66369c3` the full tier ran again in Release with the corpus, and Sonar ran twice.

- **Full tier:** at `1fe0e4c` twice, at `66369c3` once in Release and twice under Sonar. Every run: `Gehtsoft.EF.Test` 0
  failed, 15 skipped (4712 passed, 4716 with the gate-fix tests); `Sql.Test` 213 passed.
- **Existing tests:** no existing test file changed. Two tests of this phase's own new files were corrected while
  they were written (an expected text with one space too few). Phase 1 tests are unchanged; where they pinned a
  behaviour the facades need differently (`SET column = value`, the standard generator throwing on a generated
  key, the generator type of mysql8, a hierarchy select as a derived table), the facades got an option or a
  separate entry instead (`BuilderLayout`, `ReturnsGeneratedKeys`, the MySQL 8 hook in `MysqlSqlGenerator`,
  `CompileHierarchy`).
- **Corpus against the baseline** (`Gehtsoft.EF.Test`, at `66369c3`): every changed command is in a named class,
  checked group by group:

  | Class | Commands |
  |---|---:|
  | whitespace | 2224 |
  | Oracle paging: `rownum` wrap → OFFSET / FETCH (step 6) | 304 |
  | hierarchical query, SQLite and PostgreSQL: the standard recursive CTE | 20 |
  | hierarchical query, MSSQL: `level + 1` qualified by the CTE alias, `id, parent, level` instead of `*` | 5 |

  The class "a one-predicate group loses its parentheses" (124 commands at `1fe0e4c`) is gone with the gate fixes.
  The rest of the difference is the known state noise of the sqlite-file catalogue and FTS tests in a first run
  (PRAGMA commands paired with selects, commands that a first run sends more or fewer times). `Sql.Test`: 37 changed,
  whitespace only; against the gate run, 0 changed.
- **Schema snapshot** (at `1fe0e4c`; DDL untouched since): identical on all 7 connections.
- **Benchmark:** within budget, see `BENCHMARK.md` (Build −0.5 % … +5.5 %, Execute +0.2 % … +3.9 %).
- **Sonar** (project `EF`, at `66369c3`): quality gate OK; new code coverage 89.4 %; 0 new issues.
- **Transitional node count:** `Gehtsoft.EF.Db.SqlDb` 1 (`ConditionBuilder.Text`), `Gehtsoft.EF.Db.OracleDb` 1 (the
  sequence value), 0 elsewhere.

### 8.2 Against the plan

- Done as planned: steps 0–6 and the gate; steps 7 and 8 moved to Phase 4 (decisions 3 and 4).
- Order changed within the phase: `UnionQueryBuilder`, `InsertQueryBuilder` and `InsertSelectQueryBuilder` became
  facades in step 5, together with their driver logic (their driver subclasses read and changed the select
  builder); `MssqlConditionBuilder` went in step 4. Steps 3 and 4 share one commit.
- Behaviour changes beyond §2.1: none found in the corpus. Known edge, not exercised by any test: on Oracle an
  insert with `IncludeOnly` that leaves out the key now still gets `nextval` and RETURNING.
- The builder's GROUP BY list is no longer changed by `PrepareQuery` on any dialect (the old base builder added the
  completed items to it; now the completion is on a copy).
- `CompiledCommand` still reports the generated-key style as `None`; the binders read it from the specifics, as before.
- Removed protected virtual members (no subclass left in the repository): select `BuildResultset`, `BuildFrom`,
  `BuildOrderBy`, `BuildGroupBy`; insert and insert-select `BuildQuery`, `EmptyInsertClause`,
  `HasExpressionForAutoincrement`, `ExpressionForAutoincrement`; update `TransformSubquery`. `HierarchicalSelectQueryBuilder`
  is no longer abstract; `SqlDbConnection.GetHierarchicalSelectQueryBuilder` is virtual with a default.

### 8.3 For NG at the gate

1. The MSSQL hierarchical query changed too (5 commands), not only SQLite and PostgreSQL as step 9 named: the
   recursive member's `level + 1` is now qualified by the CTE alias, and the walk selects `id, parent, level`
   instead of `*`. Same rows; the hierarchy tests pass on MSSQL.
2. Phase 4 needs a new measure of the transitional text (above, after the progress table).
