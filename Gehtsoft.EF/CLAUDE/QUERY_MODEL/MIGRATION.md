# Migrating code to the query-model release of Gehtsoft.EF

The source for a future migration skill. It lists what a consumer project must change when it moves from
1.10.x (the branch point `091f3ad`) to the release of the `query-model` branch, and how.

The release removes every way to give SQL as a text: the builders take expressions built with the static
methods of `SqlExpr` (namespace `Gehtsoft.EF.Db.SqlDb.QueryModel`). The rest of the builder interface is the same.

Each section has a search pattern, the replacements, and the cases where the change is not mechanical.
Add `using Gehtsoft.EF.Db.SqlDb.QueryModel;` to every file that uses `SqlExpr`.

## 0. Find the places

Search the `.cs` files of the project (skip `bin`, `obj`):

| What | Pattern (regex) |
|---|---|
| Old filter helpers | `\.(AddWhereFilter\|AddWhereGroup\|AddWhereExpression\|AddHaving\|AddHavingGroup)\s*\(` |
| Text conditions | `\.Add\s*\(\s*LogOp\.\w+\s*,\s*[^,()]+,\s*CmpOp\.` and `\.Add\s*\(\s*LogOp\.\w+\s*,\s*\$?@?"` |
| Raw | `\.Raw\s*\(` |
| Text of names | `\.(PropertyName\|PropertyOfName\|ParameterName\|ParameterNames\|ParameterList\|ReferenceName\|GetAlias)\b` and `\.Alias\b` |
| Expressions as text | `AddExpressionToResultset\|AddOrderByExpr\|AddGroupByExpr\|AddUpdateColumnByExpression\|AddUpdateColumnExpression\|SetColumnValueExpressions\|SetJoin\s*\(` |
| Language specifics as text | `\.(GetSqlFunction\|GetAggFn\|GetOp\|GetLogOp\|FormatValue\|JsonExtract\|GeometryFunction\|GeometryPredicate\|ParameterInQueryPrefix\|GetParameterGroupBuilder)\b` |
| Placeholders, protection | `QueryNames\.\|ResolveNames\|SuppressScalarProtection\|WhereParamPrefix\|GetRawSqlQueryBuilder\|RawSqlQueryBuilder` |
| Kind of a query | `BindAndExecute(Async)?\s*\(` with two arguments, `\.IsInsert\b` on an `SqlDbQuery` or `IDbQuery` |
| Old factory name (branch builds only) | `\bSqlExpressions\.` becomes `SqlExpr.` |

A hit inside a comment or a string is not a use. `builder.Add(LogOp.Or, "f1", CmpOp.Eq, 1)` on a MongoDB
query is not EF SqlDb and stays.

## 1. Entity queries (`ConditionEntityQueryBase`: select, count, delete, multi-update)

### 1.1 `AddWhereFilter` (obsolete since 2021, removed)

`p` is a property path (`nameof(Entity.Prop)` or `"Ref.Prop"`), `t` a type, `n` an occurrence, `op` a `CmpOp`,
`v` a value, `vs` an `object[]`, `sub` a subquery (`AQueryBuilder` or `SelectEntitiesQueryBase`).

| Was | Becomes |
|---|---|
| `q.AddWhereFilter(p, op, v)` | `q.Where.Property(p).Is(op).Value(v)` |
| `q.AddWhereFilter(lop, p, op, v)` | `q.Where.Add(lop).Property(p).Is(op).Value(v)` |
| `q.AddWhereFilter(t, p, op, v)` | `q.Where.PropertyOf(p, t).Is(op).Value(v)` |
| `q.AddWhereFilter(t, n, p, op, v)` | `q.Where.PropertyOf(p, t, n).Is(op).Value(v)` |
| `q.AddWhereFilter(lop, t, p, op, v)` | `q.Where.Add(lop).PropertyOf(p, t).Is(op).Value(v)` |
| `q.AddWhereFilter(lop, t, n, p, op, v)` | `q.Where.Add(lop).PropertyOf(p, t, n).Is(op).Value(v)` |
| any of the above with `object[] vs` | the same chain with `.Values(vs)` |
| `q.AddWhereFilter(p, CmpOp.IsNull)` (no value) | `q.Where.Property(p).Is(CmpOp.IsNull)` |
| `q.AddWhereFilter(lop, p, op)` | `q.Where.Add(lop).Property(p).Is(op)` |
| `q.AddWhereFilter(p, op, sub)` | `q.Where.Property(p).Is(op).Query(sub)` |
| `q.AddWhereFilter(lop, p, op, sub)` | `q.Where.Add(lop).Property(p).Is(op).Query(sub)` |
| `q.AddWhereFilter(CmpOp.Exists, sub)` | `q.Where.Exists(sub)` (`CmpOp.NotExists`: `q.Where.NotExists(sub)`) |
| `q.AddWhereFilter(LogOp.Or, CmpOp.Exists, sub)` | `q.Where.Or().Exists(sub)` (`AndNot`, `OrNot` likewise) |

When the value comes from an `InQueryName` (`q.GetReference(...)`), use `.Reference(name)` in place of `.Value(v)`.

The old methods returned the name of the parameter they made. That name is gone; code that bound something
to it binds its own parameter: `.Parameter("name")` and `q.BindParam("name", value)`.

**Trap: a parameter name as the value (1.2.x code).** In 1.2.x the third argument of `AddWhereFilter` was a
parameter *name*, bound later:

```csharp
builder.AddWhereFilter(nameof(Rec.Book), CmpOp.Eq, "df_book");
query.BindParam("df_book", book.ID);
```

In 1.10.x a string there is bound as a *value* (the text `df_book`), so such code is already wrong on 1.10.x.
It becomes `.Parameter("df_book")` with the `BindParam` kept, or simply `.Value(book.ID)` with the `BindParam`
removed. Look for a `BindParam` with the same string after the call to tell the two cases apart; a call whose
third argument is `nameof(...)` of a property needs the same check.

### 1.2 Groups and text conditions

| Was | Becomes |
|---|---|
| `using (q.AddWhereGroup(lop)) { ... }` | `using (q.Where.AddGroup(lop)) { ... }` (an `OpBracket`), or `q.Where.AddGroup(lop, g => { ... })` |
| `q.AddWhereExpression(lop, "sql")` | `q.Where.Add(lop, SqlExpr...)`, or the typed chain (see 1.4) |
| `q.Where.Add(lop, "sql")` | the same |
| `q.Where.Add(lop, "Prop", op, "text")` | `q.Where.Add(lop).Property("Prop").Is(op).Value(...)`, see below |
| `q.Where....Raw("x")` | `.Expression(SqlExpr...)` or `.Reference(name)`, see 1.4 |
| `q.Where.PropertyName(p)`, `ReferenceName(name)`, `Query(sub)` returning text | not needed: use `.Property(p)`, `.Reference(name)`, `.Query(sub)` on the chain, or `q.GetReference(p).Expression` as an `SqlExpr` |
| `cond.ParameterName`, `cond.ParameterNames` | see the note at the end of 1.1 |
| `q.WhereParamPrefix = ...` | delete |
| `name.Alias` (`InQueryName`) | `name.Expression` (an `SqlExpr`) or `.Reference(name)` |

`Where.Add(lop, "Prop", op, "text")` took both sides as SQL text. The right side is usually a value glued in
with quotes (`"'" + x + "'"`), a list (`$"({string.Join(",", ids)})"`) or `x.ToString()`; all three become a
bound value and lose the injection:

| Right side was | Becomes |
|---|---|
| `"'" + s + "'"` | `.Value(s)` |
| `$"({string.Join(",", ids)})"` with `CmpOp.In` | `.Values(ids.Cast<object>().ToArray())` |
| `n.ToString()` | `.Value(n)` |
| `"'%" + s.ToUpper() + "%'"` with `CmpOp.Like` | `.Value("%" + s.ToUpper() + "%")` |
| another property, `"Prop2"` | `.Reference(q.GetReference("Prop2"))` |

### 1.3 Resultset, order, update

| Was | Becomes |
|---|---|
| `q.AddExpressionToResultset("sql", DbType.X, "alias")` | `q.AddToResultset(SqlExpr..., typeof(T), "alias")` |
| `q.AddOrderByExpr("sql", dir)` | `q.AddOrderBy(SqlExpr..., dir)` |
| `multiUpdate.AddUpdateColumnByExpression("Prop", "sql")` | `multiUpdate.AddUpdateColumn("Prop", SqlExpr...)` |

### 1.4 Writing the expression

The SQL text in the old call becomes a tree of `SqlExpr` calls. A column of the query is
`q.GetReference("Prop").Expression`; a value is `SqlExpr.Value(v, DbType)`, `SqlExpr.Number(n)` or
`SqlExpr.Text(s)` (all bound as parameters); a named parameter is `SqlExpr.Parameter("name")`.

| SQL text | Expression |
|---|---|
| `stock - 1` | `SqlExpr.Subtract(stock, SqlExpr.Number(1))` |
| `a = b` | `SqlExpr.Eq(a, b)` (`Neq`, `Ls`, `Le`, `Gt`, `Ge`, `Like`, `Compare(a, op, b)`) |
| `x IS NULL` | `SqlExpr.IsNull(x)` / `SqlExpr.NotNull(x)` |
| `x IN (1, 2)` / `x IN (select ...)` | `SqlExpr.In(x, SqlExpr.Number(1), SqlExpr.Number(2))` / `SqlExpr.In(x, sub)` |
| `EXISTS (select ...)` | `SqlExpr.Exists(sub)` / `SqlExpr.NotExists(sub)` |
| `(select ...)` as a value | `SqlExpr.Subquery(sub)` |
| `a AND b`, `NOT a` | `SqlExpr.And(a, b)`, `SqlExpr.Or(a, b)`, `SqlExpr.Not(a)` |
| `a + b`, `a * b`, `a / b`, `a \|\| b` | `SqlExpr.Add`, `Multiply`, `Divide`, `Concat` |
| `UPPER(x)` and other functions | `SqlExpr.Function(SqlFunctionId.Upper, x)` |
| `SUM(x)`, `COUNT(*)` | `SqlExpr.Aggregate(AggFn.Sum, x)`, `SqlExpr.Count()` |
| `CASE WHEN c THEN a ELSE b END` | `SqlExpr.Case(c, a, b)` |
| `'text'` | `SqlExpr.Text("text")` |
| `NULL` | `SqlExpr.Null` |
| geometry functions and predicates | `SqlExpr.Geometry(...)`, `SqlExpr.GeometryPredicate(...)` |

In the `SqlExpr` methods `sub` is a builder (`AQueryBuilder`): for an entity query pass its `SelectBuilder`
(`SqlExpr.Exists(entitySub.SelectBuilder)`). The condition chain (`.Query(sub)`, `Where.Exists(sub)`) takes either.

## 2. Low-level builders (`SelectQueryBuilder`, `UpdateQueryBuilder`, `DeleteQueryBuilder`, ...)

### 2.1 `AddWhereFilter` and `AddHaving` (obsolete, removed)

Here the string argument was always a parameter **name**, never a value. `c` is a `ColumnInfo`,
`e` a `QueryBuilderEntity`, `b` the builder.

| Was | Becomes |
|---|---|
| `b.AddWhereFilter(c, op, "name")` | `b.Where.Property(c).Is(op).Parameter("name")` |
| `b.AddWhereFilter(c, e, op, "name")` | `b.Where.Property(c, e).Is(op).Parameter("name")` |
| `b.AddWhereFilter(lop, c, ...)` | `b.Where.Add(lop).Property(c, ...)...` |
| `b.AddWhereFilter(c, op)` (name omitted, `IsNull`) | `b.Where.Property(c).Is(op)` |
| `... string[] names` | `.Parameters(names)` |
| `... AQueryBuilder sub` | `.Query(sub)` |
| `b.AddWhereFilter(CmpOp.Exists, sub)` / `(lop, CmpOp.Exists, sub)` | `b.Where.Exists().Query(sub)` / `b.Where.Add(lop).Exists().Query(sub)` (`NotExists` likewise) |
| `b.AddWhereFilter(c, op, "table.col")` (a name with a dot meant a column) | `b.Where.Property(c).Is(op).Expression(b.Column(otherColumn, otherEntity))` |
| `b.AddWhereGroup(lop)` / `b.AddHavingGroup(lop)` | `b.Where.AddGroup(lop)` / `b.Having.AddGroup(lop)` |
| `b.AddWhereExpression(lop, "sql")` | `b.Where.Add(lop, SqlExpr...)` |
| `b.AddHaving(c, e, op, "name")` | `b.Having.Property(c, e).Is(op).Parameter("name")` |
| `b.AddHaving(aggFn, c, e, op, "name")` | `b.Having.Property(aggFn, e, c).Is(op).Parameter("name")` (the entity first: `ConditionBuilder.Property(AggFn, QueryBuilderEntity, ColumnInfo)`) |
| `b.AddHaving(rsItem, op, "name")` | `b.Having.Expression(<the expression of the item>).Is(op).Parameter("name")` |

### 2.2 Text and names

| Was | Becomes |
|---|---|
| `b.Where.Add(lop, "left", op, "right")`, `b.Where.Add("left", op, "right")` | the typed chain or `b.Where.Add(lop, SqlExpr.Compare(...))` |
| `b.Where.Add(lop, "sql")` | `b.Where.Add(lop, SqlExpr...)` |
| `.Raw("sql")` | `.Expression(SqlExpr...)` |
| `.Raw(reference.Alias)` | `.Reference(reference)` |
| `.Value("text")` (wrote `"text"` in double quotes, a quoted *name* in most SQL) | a column: `.Expression(b.Column(c, e))`; a text: `.Value("text", DbType.String)` or `.Expression(SqlExpr.Text("text"))` |
| `b.GetAlias(c, e)`, `b.Where.PropertyName(e, c)` | `b.Column(c, e)` (an `SqlExpr`) |
| `b.Where.ParameterName("n")`, `ParameterList(ns)` | `SqlExpr.Parameter("n")`, or `.Parameter("n")` / `.Parameters(ns)` on the chain |
| `b.Where.Query(sub)` as text | `SqlExpr.Subquery(sub)` or `.Query(sub)` |
| `entity.Alias`, `entity.Expression = "..."`, `entity.SetJoin(type, "sql")` | `entity.JoinType = type` and `entity.On.Property(...).Eq().Property(...)` |
| `b.AddExpressionToResultset("sql", type, isAggregate, "alias")` | `b.AddToResultset(SqlExpr..., "alias")` |
| `item.Expression` of a resultset or order item | keep the `SqlExpr` you passed in |
| `update.AddUpdateColumnExpression(c, "sql", delim)` | `update.AddUpdateColumn(c, SqlExpr...)` |
| `insert.SetColumnValueExpressions(("col", "sql"), ...)` | `insert.SetColumnValue("col", SqlExpr...)` for each column |
| `connection.GetRawSqlQueryBuilder("sql")` | a builder (subquery) or `connection.GetQuery("sql")` for a whole statement |

### 2.3 Language specifics as text

The SQL dialect is now the generator's business; the methods that gave pieces of SQL as text are gone.

| Was | Becomes |
|---|---|
| `specifics.GetSqlFunction(SqlFunctionId.X, args)` | `SqlExpr.Function(SqlFunctionId.X, ...)` |
| `specifics.GetAggFn(fn, "arg")` | `SqlExpr.Aggregate(fn, ...)` |
| `specifics.GetOp(op, "l", "r")`, `GetLogOp`, `CloseLogOp` | `SqlExpr.Compare(...)`, `SqlExpr.And/Or/Not` |
| `specifics.FormatValue(v)` | a bound value: `SqlExpr.Value/Number/Text` |
| `specifics.JsonExtract(...)` | `.JsonValue(...)` / `.JsonProperty(...)` on the condition |
| `specifics.GeometryFunction/GeometryPredicate(ref request)` | `SqlExpr.Geometry/GeometryPredicate`, `.GeoScalar/.GeoPredicate` on the condition |
| `specifics.ParameterInQueryPrefix + "name"` | `"name"`: `BindParam` and `SqlExpr.Parameter` take the plain name |
| `GetParameterGroupBuilder()`, `TableAliasInSelect`, `StatementTerminator`, `PreBlock`, ... | delete; the generator writes them |

### 2.4 Query text

| Was | Becomes |
|---|---|
| `QueryNames.Resolve(text)`, `query.ResolveNames(text)`, `QueryNames.HasPlaceholders` | delete: `builder.Query` and `CommandText` are the text sent, without placeholders |
| `builder.SuppressScalarProtection = true` | delete: a text the generator writes is never taken for an injection |
| FTS: `ftsBuilder.BindTo(query)`, `ftsBuilder.Params` | delete: `connection.GetQuery(ftsBuilder)` binds the values |
| `binder.BindAndExecute(query, value)` (the binder guessed an insert from the text) | `binder.BindAndExecute(query, value, true)` for an insert that hands back the generated key, `false` otherwise (the same for `BindAndExecuteAsync`) |
| `sqlQuery.IsInsert`, `IDbQuery.IsInsert` | delete: the caller knows the kind of its command (`EntityQuery.IsInsert` stays) |

## 3. Not mechanical

* **Names are checked.** An alias of a resultset column and the name of a parameter must be an identifier: a
  letter or `_` first, then letters, digits, `_`, `$`; a parameter name may start with `@` or `:`. Anything else
  throws `ArgumentException` when the builder is built. Search the string literals passed as an alias to
  `AddToResultset` and as a name to `BindParam`, `Parameter`, `GetParamValue`.
* **A query as a source.** `QueryTableDescriptor` is only the list of the result columns now, not a table named by
  the text of the query. As the main source, `connection.GetSelectQueryBuilder(query.QueryTableDescriptor)` (or
  `new SelectQueryBuilder(specifics, ...QueryTableDescriptor)`) becomes `connection.GetSelectQueryBuilder(query)`;
  its columns are `select.Entities[0].Table["name"]`. Joined, `select.AddTable(query.QueryTableDescriptor, ...)`
  becomes `select.AddTable(query, joinType)`; its columns are `entity.Table["name"]` of the entity returned, not of
  `QueryTableDescriptor`. A named parameter of the inner query is bound on the outer query, as before.
* **The last condition of an entity query used through its `SelectBuilder`.** In 1.10 the condition being written
  last was lost when `entityQuery.SelectBuilder` was used as a source or a subquery before the entity query was
  prepared; now it is there. A query that worked by that loss returns fewer rows.
* **ORDER BY of an inner query without a page** is not sent on SQL Server (any inner query) and Oracle (the query
  of `IN`, `EXISTS`, a scalar subquery), where it was an error. MySQL and MariaDB still refuse `LIMIT` in the query
  of `IN`.
* **Classes that derive from the builders or the language specifics.** The protected members that wrote SQL
  (`BuildFrom`, `BuildResultset`, `HandleColumnDDL`, `TableDdlBuilder`, `PrepareQuery` of the DDL builders, ...)
  are gone; such a class must be rewritten. A class that only overrides `TypeName`, `TypeToDb`, `MinDate`,
  `MaxDate`, `MinTimestamp`, `MaxTimestamp` keeps working.
* **Code that reads the SQL text** (`builder.Query`, `query.CommandText`) and looks for `{{...}}` placeholders
  or expects a fixed text: the text is equivalent, not identical, to the text of 1.10.x.

## 4. Seen in the consumer projects (survey of 2026-12-21)

| Project | EF | What it needs |
|---|---|---|
| homeapps.media | 1.9.4.1 | nothing |
| Gehtsoft.EF.Toolbox | 1.10.0 | nothing |
| Questionnaire | 1.5 to 1.8 | 3 lines: `.Raw(x.Alias)` to `.Expression(x.Expression)` or `.Reference(x)` |
| FFL (archive) | 1.2.10 | about 110 `AddWhereFilter`/`AddWhereGroup` (1.1, 1.2), 22 of them with the 1.2.x parameter-name trap; 23 text conditions with glued values (1.2); one `GetSqlFunction` (2.3); `CountInventoryRows`: `connection.GetSelectQueryBuilder(query.SelectBuilder)` (section 3); `new SelectEntityQueryBuilderBase(...)` in 12 places, a class that is not public in 1.10 |

The survey was a text search, not a build; a project on a version older than 1.10 has the changes between its
version and 1.10 on top of these.
