# Phase 7 — SQL parser, OData, FTS, instance lock, generic accessor (plan)

*Drafted 2026-12-19. Status: **approved by NG 2026-12-19** ("Окей, делаем фазу 7") with decisions 1–8 as
recommended. Part of `../PLAN.md` (approved, Gate 1).
Phase 6 gate approved by NG 2026-12-19. The rules of `../PLAN.md` §1 apply; in particular §1.2: existing tests are not
changed without NG's explicit permission; new tests go into new files.*

## 1. Goal

`../PLAN.md` Phase 7 and `../DESIGN.md` §13 (SQL parser, OData, FTS, `GenericEntityAccessor`, instance lock): the
remaining consumers of the builders build **nodes of the model**, not text:

- the runners of the SQL parser (`Gehtsoft.EF.Db.SqlDb.Sql`) translate the Code DOM into nodes; their own string
  renderer `GetStrExpression` goes; a field is the column of the source its correlation name names (the self-join and
  `KNOWN_BUGS.md` item 4); constants are values, not parameters the runner names and binds;
- OData (`ODataToQuery`, `ODataProcessor`) translates the URI into nodes; its `GetStrExpression` goes; literals pasted
  into the text (`LiteralText`, `id.ToString()`) become values; the count variant is a clone of the statement;
- FTS builds its conditions, its `HAVING` and its `ToInteger(column)` as nodes; its values are values, not the
  `ftsparam` parameters it names and binds; its select embeds as a statement;
- the instance lock writes `LinuxSeconds() + @lease`, `NULL`, `0` as nodes (a call, a null, a literal);
- the generic accessor no longer sets `WhereParamPrefix`.

After the phase none of these consumers calls the string API or `SqlDbLanguageSpecifics` for text. The string API itself
and its transitional node stay for Phase 9.

## 2. Scope

**In:**

- `Gehtsoft.EF.Db.SqlDb.Sql`: `StatementRunners.cs` (`GetStrExpression` and its helpers, `ApplyBindParams`, the
  shared `IBindParamsOwner`), `SelectRunner.cs` (FROM, the select list, the ON of the joins, WHERE, ORDER BY,
  GROUP BY, the double pass over FROM at `SelectRunner.cs:96-98`), `DeleteRunner.cs`, `UpdateRunner.cs`,
  `InsertRunner.cs` (the insert-select); `CodeDom/SqlField.cs` keeps which FROM item it was resolved against.
- `Gehtsoft.EF.Db.SqlDb.OData`: `ODataToQuery.cs` (`BuildQuery`, `ProcessFilter`, `BuildFunctionCall`,
  `ProcessLikeParam`, `GetStrExpression`, `GetArifOp`, `ParseToken`, the key segment, the primary key of the paging
  limit), `ODataProcessor.cs` (the count, `RemoveRecord`, the read of the record before an update, `BindParams`).
- `Gehtsoft.EF.FTS/FtsConnection.cs`: `FtsCleanupWordsCore` (`HAVING MAX(…) IS NULL`), `FtsAddWhereToQuery`,
  `FtsBuildQuery` (`ToInteger`), `FtsSelectQueryBuilder`, `FtsQueryExtension.AddFtsSearch`, the two deletes through
  the builder-level `EntityConditionBuilder`.
- `Gehtsoft.EF.Db.SqlDb/EntityQueries/EntityQueryBuilder/EntityConditionBuilder.cs`: its string API (FTS is its only
  caller).
- `Gehtsoft.EF.Db.SqlDb/InstanceLock/SqlDbConnection.InstanceLock.cs`;
  `Gehtsoft.EF.Db.SqlDb/EntityGenericAccessor/GenericEntityAccessorWithAggregates.cs`.

**Out:**

- The public string API of the builders and of the entity queries (Phase 9: `ConditionEntityQueryBase` 6,
  `EntityQueryWithWhereBuilder` 1 of `EntityStringApiCountTest`), `ConditionBuilder.Text` and the transitional node,
  `QueryNames` and the placeholder resolution (Phase 9).
- The Code DOM as a parse tree, the parser, the grammar, the calculation of expressions in memory
  (`CalculateExpression`, `IsCalculable`): no change except `SqlField` (above).
- `KNOWN_BUGS.md` items 1 and 2 (Code DOM, not SQL generation).
- `RawSqlQueryBuilder`: it stays a text builder; it remains the only builder embedded as text.

### 2.1 Behaviour in this phase

The text of the queries of these consumers changes: the generator names the values (`{__ef_qmpN}` instead of
`p_param_p_N`, `const_param_N`, `{__ef_ftsparam}_N`) and writes parentheses by precedence. The statement is the same,
which the equivalence check of Phase 6 proves command by command (step 0 teaches it the old names). What changes in
behaviour:

1. **A self-join in the SQL parser** (`FROM T a INNER JOIN T b ON a.x = b.y`, `a.f` and `b.f` in the select list):
   today a field is found by its table (`GetAlias(column)`), so `b.f` reads the column of `a`; with the correlation name
   the field is the column of its own FROM item. Rows change for such queries (they are wrong today).
2. **`KNOWN_BUGS.md` item 4** (a qualified JOIN as the left side of an AUTO JOIN): throws today on execution; works
   after the phase if the cause is in the runner (step 0 finds the cause, decision 6). Found at step 0: the cause is in
   the runner, not the Code DOM. The second pass over FROM (`SelectRunner.ReDiveTableSpecification`) recurses only into
   a `SqlQualifiedJoinedTable`. When the top FROM item is a `SqlAutoJoinedTable` whose left table is a qualified join,
   the ON of that join is never added. Since the joins became nodes (Phase 5) the builder throws
   `A join needs an ON condition` (before: `no such column: INNER`). The single FROM pass of step 4 fixes it.
3. **OData literals become values**: a collection in `in (…)` (`LiteralText` pasted as text) becomes a list of
   values; the key of `RemoveRecord` and of the read before an update (`id.ToString()` pasted) becomes a value. Rows are
   the same; a collection of dates, GUIDs or strings with quotes works where the pasted text does not. Confirmed at
   step 0: `in (2020-01-02,2021-03-04)` is pasted unquoted and fails on all six connections; a string key
   (`/Customer('ALFKI')`) fails on all of them with `Query should not consists of string scalars`, because the key
   segment calls the raw `Value(string)` overload. The key becomes a value and both work.
4. **A bare boolean where a condition is expected** (OData `$filter=Flag`, `not Flag`; a boolean field alone in a WHERE
   of the SQL parser, if the grammar takes it): today the column is pasted (works on SQLite, PostgreSQL, MySQL, fails on
   SQL Server and Oracle); after decision 2 it is `flag = @true` (rows the same where it works, works everywhere).
   Confirmed at step 0: the OData filter fails on SQL Server and Oracle today.
5. **A condition used as a value** in OData or in the SQL parser, if any expression makes one: `CASE` on the dialects
   without a boolean value, as LINQ since Phase 6 (decision 2).
6. **FTS**: the values of the words and types are bound by the generator; `FtsSelectQueryBuilder.Params` / `BindTo`
   (decision 4). The cleanup of the words (NG 2026-12-19, asked during step 2) is one
   `DELETE FROM fts_words WHERE NOT EXISTS (SELECT … FROM fts_words2objects WHERE word = fts_words.id)` on every
   dialect: the `IN (SELECT … GROUP BY … HAVING MAX(…) IS NULL)` that MySQL refuses (error 1093, the subquery reads the
   table being deleted from) and MySQL's read of the ids with a delete per word go. The same words are deleted.
7. **OData `$count=true`** (found at step 0; NG 2026-12-19: fix it in this phase, decision 9): today the count query runs
   while the reader of the page is still open, which only SQLite allows, and the count is cast to `long`, which fails
   for the `decimal` of Oracle. After step 3 the count runs after the page is read and is converted, so `$count=true`
   works on all six connections.

Found at step 0, not in the scope of the phase (reported to NG; NG 2026-12-19, decision 9: not changed in this phase):

- OData on Oracle names the properties of a record by the column as the server returns it (`NAME`, not `Name`) and
  leaves a null as `DBNull`. As on master: the OData project is unchanged on the branch
  (`git diff 091f3ad -- Gehtsoft.EF.Db.SqlDb.OData` is empty); not run on master.

Not a change: the error messages of the parser (`Not found global parameter …`, `Left operand missed`, …), which
`GetStrExpression` raises today from a null operand; the types the values are bound with (rule 3); the rows of every
query not named above.

## 3. Rules

1. **The consumer translates, the generator renders.** A runner, OData and FTS decide what an expression means (which
   column of which source, which function, a value decided now); they never write text and never call
   `SqlDbLanguageSpecifics` for text (`GetOp`, `GetLogOp`, `GetSqlFunction`, `GetAggFn`, `ParameterInQueryPrefix`).
2. **A field is a column of a source** (`../DESIGN.md` §13): the source is the FROM item the correlation name (or, without
   one, the only item of the table) names, kept by the runner as a map from the item of the Code DOM to its
   `QueryBuilderEntity`; never found again by table.
3. **One value, one node, typed as today**: every constant, global parameter, OData constant, FTS word or type is one
   `SqlValue`, with the value and `DbType` it is bound with today. Both binders: `int` → `Int32`, `double` →
   `Double`, `bool` → `Boolean`, `DateTime` → `DateTime`, `DateTimeOffset` → its `LocalDateTime` as `DateTime`,
   anything else its `ToString()` as `String`. The parser (`ApplyBindParams`) also: null → a null `String`. OData
   (`ODataProcessor.BindParams`) also: `DateOnly` → `DateTime` at midnight, unspecified kind; a null has no branch there
   (decision 7). FTS words and types: `String`. A parameter the caller binds by name (`@lease`, `@name` of the lock,
   `objID` of FTS) stays a parameter node.
4. **Subqueries are embedded statements** (`StatementToEmbed`): an `IN (SELECT …)` and a scalar subquery of the parser,
   the FTS subqueries, the FTS select in `AddFtsSearch`; never prepared and pasted. The shared `IBindParamsOwner` goes:
   each statement carries its own values.
5. **Equivalent, not identical**: every changed text is checked by the equivalence tool against today's (the golden of
   step 0, the corpus of the gate); a change it does not accept is a class of §2.1 or a bug.
6. **Errors stay**: where `GetStrExpression` returns null and the caller turns it into an exception, the translation
   throws the same exception with the same message.

## 4. Steps

Every step: build, the fast tier, the tests of the consumer of the step on all connections, `QueryModel/`; the full
tier at the end of steps 3 and 4. Ordered from the smallest consumer to the largest; steps 1–4 do not depend on each
other beyond step 0.

### Step 0 — Safety net and measures

New tests (new files), green on today's code:

- **Golden of the texts on all 7 dialects** (as the LINQ golden of Phase 6):
  - SQL parser: select with an alias, a correlation name, an inner / left / auto join, a self-join, a qualified join
    left of an auto join (the throw recorded); WHERE with every comparison, `AND` / `OR` / `NOT`, `IS [NOT] NULL`,
    arithmetic, unary minus and plus, `||`, every function (`TRIM` … `TOTIMESTAMP`), `LIKE` / `NOT LIKE` /
    `STARTSWITH` / `ENDSWITH` / `CONTAINS` with a constant and with a field, `IN` / `NOT IN` of a list and of a select, a
    scalar subquery, a global parameter, an alias of the select list used in WHERE / ORDER BY; aggregates, GROUP BY,
    ORDER BY, DISTINCT, LIMIT / OFFSET; update (a value, an expression, a subquery), delete, insert, insert-select;
  - OData: a key (int, string), navigation (single, collection), `$count`, a property, `$select` with the paging limit,
    `$filter` with each operator and function, `in (…)`, `not`, a bare bool, `$orderby` over a navigation, `$skip` /
    `$top`, `$skiptoken` (value and property forms), the count query of `$count=true`, `RemoveRecord`, the read before
    an update;
  - FTS: each `QueryType`, all / any words, one / several types, a mask, `AddFtsSearch` of each kind, the cleanup (both
    forms), the delete of the links of an object;
  - the three commands of the instance lock; the multi-delete of the generic accessor with aggregates.
- **Rows** on all six connections for what §2.1 changes: a self-join in the parser (red today, committed skipped until
  step 4), an OData `in (…)` of strings and of dates, `RemoveRecord`, an OData bare bool filter (SQL Server and Oracle
  red today, skipped until step 3), an OData `eq null` / `ne null` (decision 7), FTS search / count / `AddFtsSearch`
  of each kind, the aggregate multi-delete of the generic accessor with a filter value.
- **`KNOWN_BUGS.md` item 4**: reproduced by a new test (skipped), its cause found and written down here before step 4;
  decision 6 if the cause is in the Code DOM.
- **The equivalence tool** knows the library's old value names (`p_param_p_N`, `const_param_N`, `{__ef_ftsparam}_N`,
  `autoparamsqN`, `{__ef_auto}_N`) as generated names, mapped one to one as `{__ef_qmpN}` is; tests of it (new) for each.
- **The measure** of §6 (a new branch test) with its numbers at step 0.

### Step 1 — Instance lock and generic accessor

- Instance lock: the expiry is `SqlBinary(Add, SqlCall(LinuxSeconds), parameter "lease")`, the comparison
  `expires < LinuxSeconds()` a condition of nodes, the release `owner = NULL`, `expires = 0` assignments of a null and
  a literal (`AddUpdateColumn(column, node)`, `Where.AddCondition`).
- Generic accessor: the `WhereParamPrefix` assignment goes. The filter (`GenericEntityAccessorFilter.BindToQuery`)
  uses the fluent `.Value(...)` / `.Values(...)`, which make value nodes since Phase 4; `NextParam` (which the prefix
  feeds) is reached only by the public string `Value(object, DbType)` of `EntityQueryConditionBuilder` (Phase 9). To
  be confirmed at step 0 by the golden (the text is the same) and by rows: the aggregate multi-delete with a filter value
  of each kind, so a collision of names between the subquery and the outer query would show.

### Step 2 — FTS

- `FtsSelectQueryBuilder` embeds as the statement of its select (`EmbeddedStatement` forwards to `QueryBuilder`) and
  takes its `Compiled` after `PrepareQuery`, so `GetQuery` binds its values; `AddFtsSearch` adds
  `SqlIn(primary key column, statement)` through `EntityQueryConditionBuilder.AddCondition` (no `Raw`, no alias text).
- The words and types are `SqlValue`s; the type list is `SqlIn(column, values)` (the `ParameterGroupQueryBuilder`
  goes from FTS); `Params`, `BindTo`, `QueryParameter` per decision 4.
- `ToInteger(column)` is `SqlCall(ToInteger, column of the source)` (today the bare column name); the cleanup is
  `NOT EXISTS` of the links correlated to the deleted word, one statement on every dialect (§2.1 item 6; it replaces
  the planned `SqlIsNull(SqlAggregate(Max, column))` and MySQL's separate path).
- The two deletes of links use the model condition; the string API of `EntityConditionBuilder` goes (count 11 → 0).

### Step 3 — OData

- `GetStrExpression` becomes a translation to `SqlExpr`: a property is the column of its source, a constant a
  `SqlValue` (rule 3), a collection a list of values, an operator `SqlBinary` / `SqlLogical` / `SqlNot` /
  `SqlUnary(Negate)`, a function `SqlCall`, `in` `SqlIn`. `contains` / `startswith` / `endswith` are `LIKE` as today:
  with a constant the `%` goes into the value (`'%a%'`, one value); with an expression it is a left-nested
  `SqlBinary(Concat)` of the `'%'` string literal and the expression (`('%' || f) || '%'`), which is the shape
  `Query_Filter_Like_FieldParameter` asserts (a constant `'%'`, not a value). `ProcessFilter` adds it with
  `Where.AddCondition`; the dictionary of values the translation names (`const_param_N`), `ProcessLikeParam`'s rewrite
  of a bound value and `GetArifOp` go.
- The key segment, `RemoveRecord` and the read before an update compare with a value; the primary key of the paging
  limit is found in the resultset by node, not by alias text.
- The count of `$count=true` per decision 5, run after the reader of the page is closed and converted with
  `Convert.ToInt64` (§2.1 item 7, decision 9); its rows test runs on all six connections.
- Booleans per decision 2; OData's assembly sees the internals of `Gehtsoft.EF.Db.SqlDb` per decision 3.
- `ODataToQuery.BindParams`, read by two existing tests, per decision 8.

### Step 4 — SQL parser

- `GetStrExpression` becomes a translation to `SqlExpr` over the Code DOM: a field is the column of its source
  (rule 2; `SqlField` keeps the FROM item it was resolved against); an alias of the select list used elsewhere is the
  node of its select item; constants and global parameters are `SqlValue`s (rule 3); operators, functions, aggregates,
  `LIKE` and friends, `IN` lists, `IN (SELECT …)` and scalar subqueries (rule 4) as nodes.
- `SelectRunner`: FROM in one pass (the ON is translated when its join is added, both sides known by the map of
  rule 2); the select list, WHERE, ORDER BY, GROUP BY through the node API (`AddToResultset(node, alias)`,
  `AddOrderBy(node)`, `AddGroupBy(node)`, `Where.AddCondition`); `BindRecord` by the result columns as today.
- `UpdateRunner`, `DeleteRunner`: assignments (`AddUpdateColumn(column, node)`) and conditions of nodes.
  `InsertRunner`: the values and defaults it binds by name today become `SetColumnValue(column, value)` (the public
  node entry of `InsertQueryBuilder`); the insert-select embeds the select.
- `ApplyBindParams`, `BindParams`, `IBindParamsOwner` go. The tests of step 0 for the self-join and item 4 unskipped.

### Step 5 — Gate

- Full tier twice; corpus diff against the Phase 6 gate corpus (`phase6-gate`). Expected classes:
  - every command of these consumers: the value names and the parentheses only, **equivalent** by the tool;
  - the parser's self-join (new tests only, the old tests have none, verified at step 0);
  - OData `in (…)`, `RemoveRecord`, the read before an update: a value instead of the pasted literal;
  - FTS: `ToInteger` over the qualified column; the type list as `IN` of values;
  - the OData count per decision 5; booleans per decision 2;
  - the new tests.
  Any other difference blocks the gate.
- Schema snapshot compare (nothing expected). Benchmark: Build and Execute within 10 % of the baseline (none of these
  consumers is benchmarked; the five benchmarks must not move).
- Coverage and Sonar (quality gate on new code); the measure of §6.

## 5. Existing tests to change (needs NG's explicit approval, test by test)

None is expected. The tests most exposed:

- `Gehtsoft.EF.Db.SqlDb.Sql.Test` (213): they run statements and check rows; none asserts the text (checked: no
  assertion on `Query` / the command text). The characterization test of item 4
  (`NestedQualifiedJoin_AsLeftOfAutoJoin_Parses`) asserts only the Code DOM and keeps passing.
- OData (54: `Entity/OData`, `Legacy/ODataModelTests`, `Legacy/ODataProcessorTests`): `ModelBuilder.cs` parses the
  prepared text and asserts its tree: comparisons, `AND` / `OR`, `NOT`, `LIKE` with a parameter, `LIKE` with
  `('%' || f) || '%'` (the shapes of step 3 keep them); `Query_Filter_CmpOp` and `Query_Filter_Like_ConstantParameter`
  also read `ODataToQuery.BindParams` by the parameter name they find in the text (decision 8).
- FTS (`SqlDb/FtsTest.cs`, `Legacy/FtsTests.cs`), instance lock (12), generic accessor
  (`Entity/Query/QueryiesOnDb_GenericAccessor.cs`, `Legacy/AggregatesTests.cs`, `Legacy/EntityTests.cs`): public API and
  rows only.

One that turns red is reported to NG with the reason before anything is done about it (§1.2).

## 6. Measure of the phase

1. **Text built by the consumers** (new branch test `ConsumerTextCountTest`, as `LinqTextCountTest`): calls of the string
   API (`Where.Add(LogOp, string)`, `Raw`, `PropertyName`, `ParameterName`, `GetAlias`, `AddExpressionToResultset`,
   `AddOrderByExpr`, `AddGroupByExpr`, `AddUpdateColumnExpression`, `ResetResultset`, a pasted `.Query`) and of
   `SqlDbLanguageSpecifics` for text (`GetOp`, `GetLogOp`, `GetSqlFunction`, `GetAggFn`, `ParameterInQueryPrefix`) in
   `Gehtsoft.EF.Db.SqlDb.Sql`, `Gehtsoft.EF.Db.SqlDb.OData`, `Gehtsoft.EF.FTS`, `InstanceLock/`,
   `EntityGenericAccessor/`. Lines at drafting: Sql 27 (`StatementRunners` 19, `SelectRunner` 5, `UpdateRunner` 2,
   `DeleteRunner` 1), OData 21 (`ODataToQuery` 14, `ODataProcessor` 7), FTS 5, instance lock 5, accessor 1 (exact
   numbers at step 0) → 0 each. At step 0 (`ConsumerTextCountTest`): Sql 24 (`StatementRunners` 16, `SelectRunner` 5,
   `UpdateRunner` 2, `DeleteRunner` 1), OData 19 (`ODataToQuery` 12, `ODataProcessor` 7), FTS 5, instance lock 5,
   accessor 0. They are below the drafting numbers because the test counts a line once and the regular expression
   leaves out what is not text: the declaration of `GetAlias`; `BindParams.Add` and the counters, which item 2 counts
   (`StatementRunners`, `ODataToQuery` const values); the `WhereParamPrefix` assignment of the accessor (item 2);
   `.Query(builder)`, which embeds the statement since Phase 4 (the FTS select, which has none yet, is step 2; only `{builder.Query}` pasted into a string counts).
2. **Values named and bound by the library** in the same projects (`BindParams.Add`, `p_param_p_`, `const_param_`,
   `ftsparam`, `WhereParamPrefix =`, `BindTo`): → 0. At step 0: Sql 6, OData 12, FTS 4, accessor 1.
3. `EntityStringApiCountTest`: `EntityConditionBuilder` 11 → 0; total 19 → 8 (`ConditionEntityQueryBase` 6,
   `EntityQueryWithWhereBuilder` 1, `EntityOperationPlan` 1 left for Phase 9).
4. Commands of these consumers in the corpus whose text changed: 100 % equivalent by the tool, apart from the classes
   of step 5.
5. `TransitionalNodeCountTest` unchanged (`Gehtsoft.EF.Db.SqlDb` 1, `Gehtsoft.EF.Db.OracleDb` 1, the consumers 0):
   decision 1.

## 7. Acceptance

- All existing tests pass unchanged: `Sql.Test` (213), OData (54), FTS, instance lock (12), generic accessor.
- Corpus: only the classes of step 5. Schema snapshot identical.
- The numbers of §6; the new tests of §2.1 green on all connections (item 4 per decision 6).
- Benchmark, coverage and Sonar as in step 5. NG approves the gate.

## 8. Decisions for NG

1. **What "transitional-node count in the library is 0" means at this gate.** `../PLAN.md` Phase 7 asks for it, but
   `TransitionalNodeCountTest` counts the places that create the node: the consumers have 0 already; the 2 left are the
   facades of the string API in `Gehtsoft.EF.Db.SqlDb` (`ConditionBuilder.Text`) and the Oracle sequence value, both
   Phase 9. *Recommendation:* read it as "no consumer reaches the transitional node": the measure of §6 items 1–3 at 0;
   the count of `TransitionalNodeCountTest` stays as it is, 0 in Phase 9. *Alternative:* move the facades now, which
   is the removal of the string API (Phase 9).
2. **Booleans in OData and the parser.** The node API takes only a condition where a condition is expected; a bare
   boolean column is pasted today. *Recommendation:* the translation writes `column = @true` for a bare boolean where a
   condition is expected (as LINQ does, Phase 6 decision 3), and the statements of OData and of the parser carry the
   `NormalizesBooleans` mark, so a condition used as a value becomes `CASE` on the dialects without a boolean value
   (§2.1 items 4, 5). *Alternative:* throw for a bare boolean (a query that works on three dialects today fails).
3. **OData and the internals.** The translation needs the internal node API (`Where.AddCondition`, `SqlUnary`, the
   values of a prepared statement), and OData is not in the `InternalsVisibleTo` of `Gehtsoft.EF.Db.SqlDb`
   (`Attributes.cs`; FTS and the parser are). *Recommendation:* add it, as `../DESIGN.md` §13 foresees.
   *Alternative:* OData uses only the public `SqlExpressions`, which then needs a unary minus (a public addition).
4. **The public surface of FTS.** `FtsSelectQueryBuilder.Params`, `BindTo` and `QueryParameter` are public; with the
   values in the statement they have nothing to hold. No test and no other project uses them (checked).
   *Recommendation:* remove them now, without an `[Obsolete]` stage (as for the string API). *Alternative:* keep them as
   an empty array and a no-op until Phase 9.
5. **The OData count.** Today `$count=true` parses the URI again without `$skip`, `$top` and `$skiptoken`, builds the
   whole query again without sorting, then replaces the resultset by `COUNT(*)` (`ResetResultset`). A clone of the
   statement cannot be run today: `GetQuery` takes a builder, and no builder runs a given statement.
   *Recommendation:* keep the second build, translated as the first, and make the `COUNT(*)` resultset there instead
   of `ResetResultset` (a deviation from `../PLAN.md`'s "count as a clone"; the same rows are counted).
   *Alternative:* one build: the statement cloned as soon as the path, `$select` and `$filter` are in it (before the
   ORDER BY, the paging and the skip-token conditions), with `COUNT(*)` as its resultset, run through a new internal
   builder over a statement.
6. **`KNOWN_BUGS.md` item 4 if its cause is in the Code DOM.** `../PLAN.md` puts the fix in this phase on the
   assumption that the runner leaks the join keyword into the text. *Recommendation:* if step 0 shows the cause in the
   runner, the translation fixes it (step 4); if it is in the Code DOM, I report the cause and the fix to NG before
   making it.
7. **An OData null constant** (`$filter=Name eq null`): the translation adds it to the values with null, and
   `ODataProcessor.BindParams` calls `ToString()` on it (no null branch), so such a query seems to fail today (to be
   confirmed by a test at step 0; confirmed: `eq null` fails on all six connections with a `NullReferenceException`,
   so the recommendation applies). *Recommendation:* if it fails, `eq null` / `ne null` become `IS NULL` /
   `IS NOT NULL` (the OData meaning); a null elsewhere is a null value. *Alternative:* a null value (`= NULL`, no rows).
8. **`ODataToQuery.BindParams` in two existing tests.** `Query_Filter_CmpOp` and `Query_Filter_Like_ConstantParameter`
   find the name of a parameter in the prepared text and look its value up in `BindParams`; with values as nodes the
   translation names nothing. *Recommendation:* keep `BindParams` as an internal read-only view of the values of the
   builder's prepared command (read when asked, after the test's `PrepareQuery`), keyed by the name exactly as the text
   writes it; a member kept for the tests only, removed when the tests are rewritten. *Alternative:* allow changing
   those two tests to read the value from the prepared command (§5).

9. **Defects of OData found at step 0** (asked after step 0). *Decided (NG, 2026-12-19, "исправить"):* `$count=true`
   is fixed in step 3, where its count query is rewritten anyway (§2.1 item 7); the names of the properties on Oracle
   stay as they are (out of the phase).

## 9. Risks

- **The double pass over FROM** (`SelectRunner.cs:96-98`) may exist for a reason other than the alias text (an auto
  join that needs every entity of FROM); step 4 keeps the order of adding the entities if the golden shows a
  difference in join order.
- **The parser's subqueries share the values of the outer runner today** (`IBindParamsOwner`); a correlated subquery
  that refers to an outer field needs the outer source in the map of rule 2 (the outer reference of Phase 4).
- **`ODataToQuery.BindParams` read by existing tests**: the view of step 3 must give the name exactly as the text
  writes it (the placeholder `{__ef_qmpN}` the test grammar takes).
- **`FtsSelectQueryBuilder` as a wrapper**: anything reading `Compiled` from an `AQueryBuilder` must see the inner
  select's (the result columns, the values); covered by the FTS golden and rows of step 0.
- **Global parameters** are resolved once and cached in the Code DOM (`SetInnerExpression`); a value node made from
  them is made each time the runner builds, as today's binding.

## 10. Outcome

| Step | Commit | Result |
|---|---|---|
| 0 | `0db12a1`, `03bbaf8`, `392a822`, this commit (decision 9) | Golden of the texts: `consumer-text.golden.txt` (OData, FTS, the lock, the accessor) and `parser-text.golden.txt` (Sql.Test), each on the dialects. Rows on six connections: `ConsumerRowsDbTests` (OData: four theories skipped until step 3, red today as §2.1 says: dates in `in`, `eq null`, a string key on all six, a bare boolean on SQL Server and Oracle; `$count=true` skipped outside SQLite until step 3, §2.1 item 7); `ParserRowsDbTests` 12 skipped until step 4 (all red today). Item 4: the cause is in the runner (§2.1 item 2). The equivalence tool knows `p_param_p_N`, `const_param_N`, `autoparamsqN` (`{__ef_ftsparamN}_M` and `{__ef_autoN}_M` it knew). `ConsumerTextCountTest` at step 0: text sql 24, odata 19, fts 5, lock 5; values sql 6, odata 12, fts 4, accessor 1. |
| 1 | `acf2726` | Instance lock: the claim sets `expires_at` to `SqlExpressions.Add(Function(LinuxSeconds), Parameter("lease", Int64))` and compares `expires_at < LinuxSeconds()` by `.Expression(node)`; the release assigns `SqlExpressions.Null` and `Number(0L)`; `SuppressScalarProtection` and the early `GetSqlFunction` check go (a dialect without LinuxSeconds still throws `FeatureNotSupported`, now from the generator: new `InstanceLockNodeTests`). Accessor: the `WhereParamPrefix` assignment goes (the filter's values are nodes). The consumer golden is unchanged byte for byte on all dialects. `ConsumerTextCountTest`: lock text 5 → 0, accessor values 1 → 0. |
| 2 | `3740d24` | `FtsSelectQueryBuilder` takes the command of its select on `PrepareQuery` (`Compiled`, `CompiledPrefix`), so `GetQuery` binds the values, and embeds as the statement of its select (`EmbeddedStatement` → `QueryBuilder.StatementToEmbed()`, which freezes the select). The words are `SqlValue`s; one type is `= value`, several are `SqlIn` of values (no `ParameterGroupQueryBuilder`); `ToInteger` is `SqlCall` of the column of its source; the cleanup is `DELETE … WHERE NOT EXISTS (SELECT links WHERE word = fts_words.id)` on every dialect (the correlated column is a `SqlColumnRef` of the delete's source; MySQL's read-and-delete-each path gone; new rows test `FtsCleanup_DeletesTheWordsNoObjectRefersTo` on six connections); `AddFtsSearch` adds `SqlIn` / `NOT IN` of the key column (resolved by `TryResolveColumn`) and the statement by `AddCondition`. `Params`, `BindTo`, `QueryParameter` removed (decision 4). The two deletes of links use `ConditionBuilder.Property(column)`; `SingleEntityConditionBuilder` and the string API of `EntityConditionBuilder` removed, `EntityQueryConditionBuilder`'s public string members forward to `ConditionBuilder` / `IEntityInfoProvider` directly. Consumer golden: 1245 texts the same; changed on purpose, checked by hand: the cleanup (6, one per dialect), `ToInteger` names the column of its source (`CONVERT(int, entity3.object_id)` for `CONVERT(int, object_id)`, 24 texts) and `fts-query-types` now records the bound values (the test calls `GetQuery` without `BindTo`). Measures: `EntityStringApiCountTest` `EntityConditionBuilder` 11 → 0; `ConsumerTextCountTest` FTS text 5 → 0, values 4 → 0. |
| 3 | `4a3b05f`, `0fb02cc` (follow-up) | `$filter` is translated into nodes (`Translate`): a property is `ColumnExpression` of the column of its source, a constant `SqlValue` typed by rule 3 (`ODataToQuery.Value`, the rules of the binder of `ODataProcessor`, which goes), a list `SqlValueList`, `in` `SqlIn`, the operators `SqlBinary` / `SqlLogical` / `SqlNot` / `SqlUnary(Negate)`, a function `SqlCall`; `contains` / `startswith` / `endswith` are `LIKE` with the `%` in the value for a constant and `('%' \|\| f) \|\| '%'` of the library string `'%'` for an expression; `eq null` / `ne null` are `IS NULL` / `IS NOT NULL` (decision 7); a boolean where a condition is expected is `= true` (decision 2: on `AND` / `OR` / `NOT` operands and the whole filter). `ProcessFilter` adds it by `AddCondition`; `GetStrExpression`, `BuildFunctionCall`, `ProcessLikeParam`, `GetArifOp` / `ArifOp`, the `const_param_N` dictionary go. The key segment, the skip token, `RemoveRecord` and the read before an update compare with values (`Expression(SqlValue)` / `Value(id)`); the paging key is found in the resultset by node (`ColumnExpression` equals the item's `Node`). `$count=true` (decisions 5, 9): `BuildQuery(withoutSorting, forCount)` builds the same rows with no result columns and `COUNT(*)`, run after `CloseReader()` of the page, read by `Convert.ToInt64`. OData added to the IVT of `Gehtsoft.EF.Db.SqlDb` (decision 3). `BindParams` (decision 8) is an internal read-only `IDictionary` of the values of the command the last `BuildQuery` was prepared into, by the names of its text; the three existing tests that read it pass unchanged. Rows: the four skipped OData theories and the runtime skips of the bare boolean (SQL Server, Oracle) and `$count=true` (outside SQLite) removed: all pass on six connections (branch tests). The equivalence tool reads the lines of the bound values under a text as part of it and compares the texts with the values put in place of their parameters (new `GoldenEquivalenceTests`), so a constant that became a value of the same value is the same statement. Consumer golden against step 2: 390 the same, 159 equivalent (constants now bound values, parentheses), 39 changed on purpose, checked by hand: a bare boolean `= @p1` (12), dates in `in` now values (6, the bug of §2.1 item 3), `eq null` / `ne null` (12, an error before), the string key (6, an error before), `LIKE` with a field on SQL Server and MySQL / MariaDB `CONCAT(CONCAT('%', f), '%')` for `CONCAT('%', f, '%')` (3, the same value). `ConsumerTextCountTest` OData text 19 → 0, values 12 → 0. Follow-up (found at the start of step 4): `4a3b05f` wrote `= true` for a bare boolean but did not mark the OData statements `NormalizesBooleans` as decision 2 says; `CreateBuilder` now marks every select of OData, so a condition used as a value is a `CASE` on SQL Server and Oracle (new rows test `ODataConditionAsAValue_IsCompared`, red on those two without the mark, green on six; the golden is unchanged). The equivalence tool also checks that a value bound on both sides keeps its type (new `GoldenEquivalenceTests`); the comparison of step 3 is the same with it (no type changed). `BuildQuery(bool, bool)` is internal. |
| 4 | `29649f3`, `9d3eded` (follow-up) | The runners of the parser translate the Code DOM into nodes (`SqlStatementRunner.Translate`): a field is `ColumnExpression` of the column of the source it was resolved against (`SqlField.Entry`, the item of FROM; `SqlPrimaryTable.Entry`; the runner maps an item to the entity `AddTable` returned), an alias of the select list the node of its item; a constant or a global parameter a `SqlValue` typed by rule 3 (`Value`: null a null string, as `ApplyBindParams`); the comparisons, `AND` / `OR`, the arithmetic and `\|\|` `SqlBinary` / `SqlLogical`; `NOT`, the sign, `IS [NOT] NULL` `SqlNot` / `SqlUnary` / `SqlIsNull`; the functions `SqlCall`; `LIKE` / `NOT LIKE` / `STARTSWITH` / `ENDSWITH` / `CONTAINS` `SqlBinary(Like)`, the mask of the last three built as before as a concatenation of the Code DOM with the `'%'` a value and translated as any other (so its operands are checked as before); `COUNT(*)` and the aggregates of a field through `ColumnExpression` (`COUNT(field)` stays `COUNT(DISTINCT field)`); `IN` a list of nodes or the embedded select (`SqlExpressions.In` / `NotIn`), a scalar select `SqlExpressions.Subquery`. The errors are the same (`Left operand missed`, `Not found global parameter …`, `Unknown operand`, `Unknown expression`, `Unknown operation`; checked against `0fb02cc` for a declared parameter with no value and a parameter of the wrong type in `STARTSWITH`, `CONTAINS`, a function, `IN`, `ORDER BY` and an assignment: the same text and values or the same parse error); an expression nothing is made of adds no WHERE or ON condition, as before; where the old text pasted nothing (a function argument, an item of `IN`, `ORDER BY`, `GROUP BY`, an assignment) the translation reports `Unknown expression` (or `Not found global parameter …`) instead of sending broken SQL (no case found that reaches it: the parser rejects a wrong type, a declared parameter has a null value). `SelectRunner` translates FROM in one pass (the ON as soon as its join is added; `ReProcessFrom` / `ReDiveTableSpecification` and `SqlQualifiedJoinedTable.BuilderEntity` gone), the select list by `AddNodeToResultset` with the type of the expression as before, WHERE / ORDER BY / GROUP BY by `Where.AddCondition`, `AddOrderBy`, `AddGroupBy`. `UpdateRunner`: `AddUpdateColumn(column, node)`; `DeleteRunner` the condition; `InsertRunner` the values and the defaults by `SetColumnValue` (a column with no value and no default stays an unbound parameter, as before). The select, update and delete builders of a runner are marked `NormalizesBooleans` (decision 2; the select of an insert-select carries its own mark, which the generator honours: golden `insert-select-condition-as-value`); a bare boolean is `= true` at WHERE, ON, `AND`, `OR`, `NOT`. `IBindParamsOwner`, `BindParams`, `ApplyBindParams`, `GetParameter`, `GetAlias`, `GetArifOp` gone. Rows: the two `ParserRowsDbTests` theories unskipped (self-join, item 4: green on every connection), new `ABareBooleanField_IsACondition` and `AConditionAsAValue_IsCompared` (green on six; without the mark the second is red on SQL Server and Oracle only); new golden cases `where-bool-bare`, `where-bool-not`, `condition-as-value`, `insert-select-condition-as-value`; `KNOWN_BUGS.md` item 4 moved to Fixed. Parser golden against step 3: 54 the same, 180 equivalent (parentheses, names of values; the types checked), 12 changed on purpose: the self-join (6: each side its own source, §2.1 item 1) and the qualified join left of an AUTO JOIN (6: a statement instead of `A join needs an ON condition`, §2.1 item 2). `ConsumerTextCountTest` sql text 24 → 0, values 6 → 0: every area of §6 items 1–2 at 0. |
| 5 (gate) | `72d7a4e`, `d904ced` | **Measure (§6).** 1–2: `ConsumerTextCountTest` text and values 0 in every area (Sql 24 / 6, OData 19 / 12, FTS 5 / 4, instance lock 5 / 0, accessor 0 / 1 at step 0). 3: `EntityStringApiCountTest` `EntityConditionBuilder` 11 → 0, total 8 (`ConditionEntityQueryBase` 6, `EntityOperationPlan` 1, `EntityQueryWithWhereBuilder` 1, Phase 9). 4: below. 5: `TransitionalNodeCountTest` unchanged (`Gehtsoft.EF.Db.SqlDb` 1, `Gehtsoft.EF.Db.OracleDb` 1, the consumers 0; decision 1). **Full tier twice** (commit `9d3eded`): `Gehtsoft.EF.Test` 5404 passed, 15 skipped, 0 failed, both runs; `Sql.Test` 238 passed, both runs (the 213 existing and 25 new). **Corpus** against `phase6-gate/run2` (both runs give the same numbers). `Sql.Test`: same 653016, changed 134 in 87 groups, missing 0, extra 8880 (the new `ParserRowsDbTests` 8610 and `ParserTextGoldenTests` 270). The changed groups checked by `equivalent` with the names of the values mapped by their place in the text and their types and nulls compared: 86 of 87 the same or equivalent, among them the values of the parser's INSERT and UPDATE named by the column before (`@companyName`, `SET city = @city`) and generated now, of the same type and null; two points beyond the classes of the plan, both read: `SelectRun.AutoJoinedSelectWithOrdering` (`WHERE Q > 10`, `Q` the alias of `Quantity + 1`) binds the `1` once and refers to it twice, since an alias of the select list is the node of its item (step 4), where the old text translated the alias again into a second value (that test runs on SQLite only; the new rows test `ParserRowsDbTests.AnAliasOfAnExpressionWithAValue_IsUsedInWhere` runs it on six connections and the new golden case `alias-with-value-in-where` shows `:p1` twice on Oracle, this commit); `SqlDslExecutionTests.WhileWithDatabaseQuery` no longer binds the unused values the old runner kept in its shared dictionary from the earlier passes of the loop (`p_param_p_1`, `p_param_p_2`, not in the text). `Gehtsoft.EF.Test`: same 83252, changed 116 in 61 groups (11 equivalent, 105 different in 50 groups), missing 56 in 15 groups, extra 2709 in 483 groups. Extra: the new tests only (`ConsumerRowsDbTests` 1998, `ConsumerTextGoldenTests` 534, `InstanceLockNodeTests` 3, and `LinqRowsDbTests` 174 of the Phase 6 gate fix, added after its corpus). Different, all of the gate's classes and read one by one: FTS `ToInteger` over the qualified column (`CAST(entity1.object_id …)`, `CONVERT(INT, entity1.object_id)`; 22 groups of `FtsTests` and `FtsTest.ConnectToEntities`); the FTS cleanup as one `DELETE … WHERE NOT EXISTS` of the links (§2.1 item 6, step 2; 3 groups: SQLite, SQL Server and PostgreSQL; MySQL and MariaDB; Oracle); OData a value for the pasted literal: the key segment, `RemoveRecord` and the read before an update (`= 1` → `= @p`, `Int32`), `in (2, 3)` and `in ('Bread', 'Milk')` (`Int32`, `String`; 20 groups of `OdataExecutor` and `ODataProcessorTests`). On MySQL and MariaDB the cleanup was a read of the unused words and a delete of each (step 2: gone), so the commands of `FtsTests` and `FtsTest.Delete` / `DeleteAsync` after it moved: 5 different groups and the missing groups 1–5 (38 commands); with each read and its deletes taken as one cleanup, the sequences of every FTS test on these two connections are the same command by command and type by type. Missing groups 6–15: `TestNorthwind.TablesCreated` no longer lists the three FTS tables: in the new corpus the last command on the FTS tables before it is, on every connection, the drop of the new `ConsumerRowsDbTests.FtsSearch_FindsTheObjectsOfTheWords` at its end (at the Phase 6 gate the create of `FtsTests.FtsSync`): the state of the database, not the library. The OData count of decision 5 and the booleans of decision 2 occur in the new tests only. **Schema snapshot:** identical on all 7 connections. **Benchmark** against the Phase 0 baseline (two runs of Build): Build `SelectById` 19.18 / 19.09 µs (+4.4 … +4.9 %), `SelectJoinWhere` 32.11 / 31.46 (+3.5 … +5.7 %), `SelectTreeAggregate` 3.37 / 3.38 (−1.4 … −1.0 %), `UpdateByCondition` 1.87 / 1.89 (+10.1 … +10.8 %, over the 10 % of the plan; +17.5 / +13.5 % at the Phase 6 gate, which NG approved, and this phase does not touch its path: it did not move), `LinqProjection` 13.41 / 13.62 (−88 %); Execute `SelectById` 74.1 (+4.6 %), `SelectJoinWhere` 1347.5 (+1.6 %), `SelectTreeAggregate` 65.8 (−0.3 %), `UpdateByCondition` 17.0 (+0.8 %), `LinqProjection` 46.1 (−79 %). Every benchmark as at the Phase 6 gate or faster. **Coverage and Sonar** (project `EF`): the first analysis (commit `9d3eded`) had the quality gate failed on 3 new issues, all INFO in test files of this branch: an array argument of `Split` (CA1861, `ParserTextGoldenTests`) and `Substring` for `AsSpan` (CA1846, both `RecordingConnection`s); fixed in this commit. Second analysis, with its full tier (`Gehtsoft.EF.Test` 5404 passed, 15 skipped, 0 failed; `Sql.Test` 238 passed): quality gate **OK**, 0 new issues, new code coverage 90.5 %. Left uncovered in the code of this phase: the errors of the parser's translation (`MissedOperand`, `Right operand missed`, an unknown expression, an alias found by the translation only), a calculated expression translated, the check of a unary operator on a global parameter, a `DateTimeOffset` value, the default branch of a unary operator; OData keys of `double`, `uint`, `long`, `ulong`, `Guid`, `eq null` with the null on the left, the default branch of a unary operator, an unknown operator; the default value of a column the parser inserts; the FTS column-not-found throw. **Acceptance (§7):** all existing tests pass unchanged (no file of the branch point changed in this phase: the test files changed since the Phase 6 gate are all of this branch); the corpus only in the gate's classes and four points for NG: the two points of the parser above, the missing commands of `TestNorthwind.TablesCreated`, and the cleanup of MySQL / MariaDB (one statement, approved at step 2, not in the list of step 5) with the commands it moved; schema identical; the measure reached; the tests of §2.1 green on all connections (item 4 per decision 6). **Gate approved by NG 2026-12-19** ("утверждаю"), with the four points outside the classes of step 5 and `Build_UpdateByCondition` over 10 % against Phase 0 accepted. |
