# Phase 8 — Tests moved to the expression API (by permission) (plan)

*Drafted 2026-12-19. Status: **approved by NG 2026-12-20** (the list of §5 and decisions 1–8 as recommended, the D list of decision 4 included). Part of `../PLAN.md` (approved, Gate 1).
Phase 7 gate approved by NG 2026-12-19. The rules of `../PLAN.md` §1 apply; in particular §1.2: existing tests are not
changed without NG's explicit permission; new tests go into new files. This phase is mostly that permission: §5 is the
list, test by test, and nothing in it is edited before NG approves it.*

## 1. Goal

`../PLAN.md` Phase 8: **no test uses the API that Phase 9 removes, while that API still works.** After the phase:

- every existing test that uses a member of `../DESIGN.md` §11.3 only as a means (to build an operand, to read an
  alias for an assertion, to render a function) uses the expression API or the generator instead, and passes on the
  branch with the string API still present;
- every test whose subject *is* a removed member (`QueryNamesTest`, `RawSqlQueryBuilderTest`, the injection checks of
  `AddExpressionToResultset` …) is listed and approved for deletion; it stays and stays green until Phase 9 deletes it
  together with its member, so the member is tested as long as it exists;
- the tests that cannot move before Phase 9 are listed and approved to move in the step that removes what they
  depend on: the placeholder text of `QueryNames` (Phase 9 step 1, decision 6) and the leaf renderers of the dialect,
  which go into the generators (Phase 9 step 3, decision 3).

The acceptance of `../PLAN.md`: a search of the test projects for the removed members finds only the tests approved for
deletion (and, per decisions 6 and 3, those approved to move with Phase 9 steps 1 and 3).

## 2. Scope

### 2.1 The inventory

Made by compiling the test projects against a scratch copy of the library in which every member of §11.3 carried
`[Obsolete("P9:<member>")]` (CS0618 / CS0612 / CS0672, `#pragma` suppressions removed), then cross-checked by a text
search per member. The compiler reports a use inside a chain written over several lines at the first line of the
chain, so two uses of one chain counted as one line; the search found the continuation lines (14 `Raw`, in both
`ConditionBuilder.cs` files). It also found the `Moq` set-ups of `IConditionBuilderInfoProvider.GetAlias`, an interface
member the scratch tags did not mark, and the `Add(string, CmpOp, …)` of `MongoQueryTests`, a different class that is
not removed. The numbers below are the union of both, a use being a member on a line. The tags were never committed;
the committed measure is the count test of §6, which counts occurrences, not lines.

| Group | Existing files | Uses | Branch files | Uses |
|---|---:|---:|---:|---:|
| A table alias read for an assertion or a text (`QueryBuilderEntity.Alias`, `InQueryName.Alias`, `GetAlias`) | 12 | 114 | 4 | 17 |
| Text operands of a condition (`Raw`, `Add(LogOp, string…)`, `Value(string)`, `Query(string)`) | 5 | 123 | 5 | 18 |
| Text in the resultset, order, group, update, insert (`AddExpressionToResultset`, `AddOrderByExpr`, `AddGroupByExpr`, `AddUpdateColumnExpression`, `AddUpdateColumnByExpression`, `SetColumnValueExpressions`) | 14 | 45 | 3 | 3 |
| The string renderers of the dialect (`GetSqlFunction`, `ParameterInQueryPrefix`, `GeometryFunction`, `GeometryPredicate`, `GeometryColumnDDL`, `JsonExtract`, `FormatValue`, `TableAliasInSelect`) | 14 | 99 | 9 | 11 |
| `QueryTableDescriptor` | 3 | 9 | 1 | 1 |
| The text of a resultset item (`SelectQueryBuilderResultsetItem.Expression`) | 1 | 3 | 3 | 5 |
| `QueryNames` / `QueryNameResolver` | 2 | 9 | 6 | 11 |
| Subject of the test is the removed member (`RawSqlQueryBuilder`, `CopyParametersFrom`, `SuppressScalarProtection`, `MssqlTableDdlBuilder`) | 4 | 5 | 2 | 2 |

**30 existing files** (present at the branch point `091f3ad`; NG's approval per test) and **24 branch files** (written
in this branch; adjusted and reported, §5.9). `../PLAN.md` counted "24 files" with a text search at Gate 1, before the
branch tests existed and without the renderers of the dialect (design §9.5).

Not used by any test: `PropertyName`, `PropertyOfName`, `ReferenceName`, `ParameterName`, `ParameterList`,
`IInQueryFieldReference.Alias`, `SingleEntityQueryConditionBuilder.ParameterName(s)`, `WhereParamPrefix`,
`ParameterGroupQueryBuilder` / `GetParameterGroupBuilder`. Out of scope: the `[Obsolete]` members not about text
(`CreateEntityController`, `SelectQueryTypeBinder`, `MD5HashCreator`, `MongoQuery.Reset`) and
`ODataToQuery.BindParams`, already an internal read-only view (Phase 7 decision 8), which is not removed.

### 2.2 What the library may need

The tests move onto the public API of §11.1–11.2 where it exists. Where it does not, the phase adds it, with its own
new tests (decision 5):

| Removed use | Replacement | Exists |
|---|---|---|
| `GetSqlFunction(id, new[]{ alias.column, … })` | `SqlExpressions.Function(id, …)` over `GetReference(…).Expression` / `builder.Column(column, entity)` | yes |
| `AddExpressionToResultset(text, …)` | `AddToResultset(SqlExpr, alias)` (select), `AddToResultset(SqlExpr, Type, alias)` (entity) | yes |
| `AddOrderByExpr` / `AddGroupByExpr` | `AddOrderBy(SqlExpr)` / `AddGroupBy(SqlExpr)` | yes |
| `AddUpdateColumnExpression` / `AddUpdateColumnByExpression` | `AddUpdateColumn(column, SqlExpr)` / `AddUpdateColumn(property, SqlExpr)` | yes |
| `SetColumnValueExpressions((column, text))` | `SetColumnValue(column, SqlExpr)` | yes |
| `Raw(text)`, `Add(LogOp, text)` | `.Expression(SqlExpr)`, the typed verbs, `SqlExpressions.Number/Value/Parameter` | yes |
| `Value(string)` | `Value(object, DbType)` | yes |
| `ParameterInQueryPrefix + "n"` | `SqlExpressions.Parameter("n", type)` | yes |
| `GeometryFunction(request)` as an expression to insert / update | `SqlExpressions.Geometry…` (the node `SqlGeoFunction` is internal) | **no** |
| `QueryTableDescriptor` as a source (`AddTable(select.QueryTableDescriptor)`) | `AddTable(AQueryBuilder, joinType)` (design §11.2) | **no** |
| `QueryTableDescriptor[name]` to order a union | an order by a result column of the union | **no** |
| `ResultColumn(i).Expression` (text) | the node of the item (internal `Node`, visible to the tests) + the generator | internal |
| `Entities[n].Alias` inside an assertion on a parsed statement | the alias of the n-th table of the parsed statement (`select.Table(n).TableAlias()`, as `Select.cs` already does) | yes (test side) |
| `Entities[n].Alias` inside an assertion on a condition parsed alone, `@n` of `StringAssertionsExtension` | the name the generator gives the n-th source (internal) | **no** (decision 2) |
| `GeometryFunction` / `GeometryPredicate` / `GeometryColumnDDL` / `JsonExtract` / `FormatValue` as renderers under test | the same leaf renderers, internal members of the generators after Phase 9 step 3 | Phase 9 (decision 3) |

## 3. Rules

1. §1.2 of `../PLAN.md`: an existing test changes only as §5 says and only after NG approves that line. A line that
   cannot be done as approved (the replacement does not exist, the test turns red for a reason not in the plan) stops
   and goes to NG with the reason.
2. **A moved test keeps its assertions.** Only the means change: how an operand is built, where an alias is read,
   which entry point renders. The expected text, rows and exceptions stay. Where the expected text itself depends on
   the removed member (a test whose subject it is), the test is not moved but listed for deletion.
3. **Equivalence of what a moved test sends.** For the tests that run on a database (`QueryiesOnDb_*`, `AdvancedSelectTest`,
   `BasicQueryTests`, `Legacy/*`, `SqlFunctionNowTest`, `Catalog`, `Geo`), the corpus of the test before and after
   the move is compared by the tool (`equivalent`): the same commands, equivalent text, the same values by type.
   Passing is not enough: a moved test that sends a different statement and still passes is reported.
4. **Partial moves.** A test that mixes a removed member with kept ones (`SqlInjectionPrevention`) loses only the lines
   about the removed member (listed in §5 per test); the lines about kept members stay.
5. New tests for the library additions of decision 5 go into new files, as before.
6. Branch tests (§5.9) may be adjusted; each is reported in the outcome.

## 4. Steps

### Step 0 — Measure and baseline

- `RemovedApiTestUseCountTest` (branch, `QueryModel/RemovedApi/`): counts by regular expression, per member of §11.3, the
  occurrences in the test projects (`Gehtsoft.EF.Test`, `Gehtsoft.EF.Db.SqlDb.Sql.Test`, `Gehtsoft.EF.Benchmark`),
  per member of a test, and holds them to a table (`RemovedApiUses.txt`: file, member, member of §11.3, occurrences,
  status `move` / `D` / `D9` / `R9` / `kept`), both ways, so each step removes its rows. Calibrated per test against the
  inventory of §2.1 (the numbers it shows at step 0 are recorded). Step 7 adds the assertion that no row is `move`.
- Corpus baseline: one run of the database tests of rule 3 recorded with `EF_SQL_CORPUS` (as at the gates), kept in
  `TestResults/query-model/phase8/` for the comparison at the gate.

### Step 1 — Library additions (decision 5)

The public replacements of §2.2 marked **no**, as NG decides them, each with new tests (text on the dummy dialects,
rows on the six connections where it runs a statement).

### Step 2 — Shared helpers

`StringAssertionsExtension` (`@n`, 77 callers in `LinqUnit` and `LinqExtension`) and the internal accessor of
decision 2 it reads; the `GetAlias` set-up of the mock in `SqlDb/SqlQueryBuilder/ConditionBuilder.cs`. One change of a
helper moves every caller; the callers are listed in §5 and not edited.

### Step 3 — SQL builder tests

`SqlDb/SqlQueryBuilder/Select.cs`, `SqlDb/SqlQueryBuilder/ConditionBuilder.cs`, `UpdateQueries.cs`, `CreateIndex.cs`,
`SqlDb/AdvancedSelectTest.cs`, `SqlDb/BasicQueryTests.cs`, `SqlDb/Query/SqlInjectPolicy.cs`, `Legacy/SqlInjectionTests.cs`
(§5.1–5.3).

### Step 4 — Entity, LINQ, OData tests

`Entity/Query/ConditionBuilder.cs`, `SelectQueries.cs`, `QueryiesOnDb_*`, `Entity/OData/ModelBuilder.cs`,
`Entity/Linq/LinqUnit.cs`, `LinqExtension.cs` (§5.4–5.6).

### Step 5 — The rest

`Geo/DataManagement/GeometryValueWrapTest`, `Geo/GeoPlaygroundSpatialiteTest`, `InstanceLock/SqlFunctionNowTest`,
`Catalog/Controller/CatalogEntityControllerTest`, `Legacy/CreateAndDropTests` (§5.8). The renderer tests of §5.7 do
not change in this phase (decision 3).

### Step 6 — Branch tests

§5.9.

### Step 7 — Gate

Full tier twice (EF.Test, Sql.Test), the measure of §6, the corpus comparison of rule 3, Sonar of the branch, the
benchmark (no library change expected outside step 1). NG approves the gate and, with it, what Phase 9 removes
(`../PLAN.md`: "if NG keeps some tests on the removed API, Phase 9 keeps that API or reduces its scope").

## 5. Existing tests to change (needs NG's explicit approval, test by test)

Patterns, referred to below:

- **P1 — an alias read for an assertion on the parsed text.** `var alias = builder.Entities[0].Alias; …
  .HaveFieldAlias(alias)` → `var alias = select.Table(0).TableAlias().Value; … .HaveFieldAlias(alias)` (or
  `Identifier()` for a table without an alias), the form `Select.cs:32` already uses. The assertion is the same: the
  field belongs to the first table of the statement. For a table used twice the index of the occurrence in `FROM`.
  Applies where the test parses a whole statement (`Select.cs`, `SelectQueries.cs`, `ModelBuilder.cs`).
- **P1b — an alias read for an assertion on a condition parsed alone** (`"DEBUG " + query.Where.ToString()`: no
  `FROM`, so no table to read an alias from) → the name the generator gives the n-th source, through the internal
  accessor of decision 2 (`var alias1 = AliasOf(query, 0)`, a helper in a new test file).
- **P2 — an alias pasted into a text operand.** `Raw($"{alias}.a = {alias}.b")` →
  `.Expression(SqlExpressions.Eq(builder.Column(t["a"]), builder.Column(t["b"])))` (low level) or
  `.Property("A").Eq().Property("B")` (entity). The assertion on the parsed tree stays (P1 for the alias it expects).
- **P3 — a filler operand.** `Raw("TRUE")`, `Raw("1")`, `Add(LogOp.And, "a = b")` used only to have *some* condition
  in a test of the logical operators → `.Expression(SqlExpressions.Eq(SqlExpressions.Number(1), SqlExpressions.Number(1)))`
  or a property comparison of the test's table; the expected `AND_OP` / `OR_OP` / `NOT` shape stays. Where the test
  parses `TRUE` / `FALSE` as such, the filler is a comparison and the assertion reads the comparison's operator instead
  of the literal (listed per test).
- **P4 — a text function or expression in the resultset / update.** `ls.GetSqlFunction(id, new[]{ r.Alias, "2" })`
  with `AddExpressionToResultset(text, type, alias)` →
  `AddToResultset(SqlExpressions.Function(id, r.Expression, SqlExpressions.Number(2)), type, alias)`; the rows read
  back stay.
- **P5 — `QueryTableDescriptor`** → `AddTable(subquery, joinType)` and its columns; a union ordered by a result column
  (decision 5 b).
- **R9 — a renderer under test** → unchanged in this phase; in Phase 9 step 3 the call moves from the dialect to the
  same leaf renderer inside the generator (a change of receiver, the expected text the same) — decision 3.
- **D — the test's subject is the removed member** → approved for deletion; stays green until Phase 9 deletes the
  member (decision 4).
- **D9 — depends on the placeholder text** → moves in Phase 9 step 1 (decision 6).

### 5.1 `SqlDb/SqlQueryBuilder/Select.cs` (20 tests, 40 uses)

| Test | Uses | Proposal |
|---|---|---|
| `Resultset_RawExpression` | `Entities[0].Alias` in the text of `AddExpressionToResultset` | P4: `AddToResultset(query.Column(category[1]), "ma")`; P1 for the assertion. Its subject (a raw expression with an alias) becomes "an expression with an alias" |
| `Resultset_AggFn` (helper of `Resultset_AggFn_Count`, `Resultset_AggFn`) | `Entities[0].Alias` | P1 |
| `Resultset_AddAll_OneTable`, `_TwoTables`, `_TwoSameTables`, `Resultset_PlainColumn_TwoTables`, `_TableUsedTwice` | `Entities[n].Alias` | P1 |
| `From_TwoTables_NoJoin`, `_Autojoin_AttachDictionary`, `_Autojoin_AttachDataToDictionary`, `_Join_Manually` | `Entities[n].Alias` | P1 |
| `Where_Subquery`, `OrderBy`, `GroupBy_Simple`, `GroupBy_AllNonAggregatesMode` | `Entities[n].Alias` | P1 |
| `Where_Simple`, `Having_Simple` | `Raw` | P2 / P3 (listed lines) |
| `TableDescription` | `AddExpressionToResultset("a+b")`, `QueryTableDescriptor` (names and types of the result) | `AddToResultset(SqlExpressions.Add(…), "custom")` and the result columns `ResultColumn(i).Alias / DbType` instead of the descriptor; same expected names and types |
| `HierachicalSelectCore_IdOnly`, `_Complete` | `QueryTableDescriptor` (names and types of the result of the hierarchical select) | `ResultColumn(i)` as above; or P5 if decision 5 b keeps a columns-only descriptor |

### 5.2 `SqlDb/SqlQueryBuilder/ConditionBuilder.cs` (31 tests and theories through 30 helpers, 63 uses)

- The class set-up: the `Moq` set-up of `IConditionBuilderInfoProvider.GetAlias` and `Entities[0].Alias` → removed if
  no test of the file needs them once the operands are nodes; otherwise kept until Phase 9 removes the member (step 2).
- `BinaryOp`, `BinaryOp_ByExtension`, `Unart`, `Unart_ByExension`, `QueryOp_ByExtension`, `Terminate_SingleBuilder_*`
  (4): `Raw` operands → P3 (`SqlExpressions.Number`, a column of the mock table).
- `QueryOp`: `Add(LogOp, string)` with `Query(string)` → `.Query(builder)` (the subquery verb), P3 for the left side.
- `WrapRight`, `CountRight`: `Value(string)` → `Value(object, DbType)` / `Parameter`.
- The 30 helpers of the theories `LogOp_And_IsDefault` (7 rows), `First_ShouldBeIgnored` (9), `SecondAnd_ShouldBeAdded`
  (9), `SecondOr_ShouldBeAdded` (11), `Not_FirstArg1` (9), `LogOp_Not_FirstArg3` (8), `Not_SecondArg1` (6): the
  `*_Direct` helpers use `Add(LogOp, "a")`, the `*_Extension*` / `*_ViaGroup` helpers `Raw("a")` → P3 with
  `.Expression(…)` in the same positions; the expected trees stay.

### 5.3 Injection tests

| Test | Lines on removed members | Proposal |
|---|---|---|
| `Legacy/SqlInjectionTests.SqlInjectionPrevention` | `Value("a")`, `Value("'")`, `Value("\"")` ×8; `AddExpressionToResultset` ×5; `Raw` ×2; `AddOrderByExpr` ×1 | **D (lines)**: the 16 lines go in Phase 9 with the members; the lines on `GetQuery(string)`, `AddUpdateColumn(column, string)`, `AddToResultset(…, alias)` and the bound `Value(1)` stay |
| `SqlDb/Query/SqlInjectPolicy.InSelectBuilder_Resultset` | `AddExpressionToResultset` ×6 | **D (lines)**; the `AddToResultset` alias checks stay |
| `SqlInjectPolicy.InSelectBuilder_OrderAndGroup` | `AddOrderByExpr` ×2, `AddGroupByExpr` ×3 | **D (whole test)** |
| `SqlInjectPolicy.ConditionalQuery_Where` | `Value(string)` ×2, `Raw` ×3 | **D (lines)**; `Value(123)` stays |
| `SqlDb/BasicQueryTests.T2_2_SqlInjectionProtectionInUpdate` | `AddUpdateColumnExpression(…, "'expr")` | **D (line)**; the `AddUpdateColumn` line stays |
| `Entity/Query/ConditionBuilder.Argument_Error_InjectionProtection` | `Raw("… 'quoted'")` | **D (whole test)** |

### 5.4 `Entity/Query/ConditionBuilder.cs` (68 uses)

| Test | Proposal |
|---|---|
| `Argument_Raw_CompleteExpression`, `Argument_Raw_Arguments` | Subject is `Raw` → **D**. (The same shapes over properties are covered by `Argument_Property_*`.) |
| `Argument_Error_TryToSetTwoLeftArgs`, `_TryToSetTwoOps`, `_TryToSetTwoRightArgs`, `_ValueAtLeft`, `_ValuesAtLeft` | The operands are `Raw($"{alias1}.b")` → `Property("B")` / `Value(…)`; the expected `InvalidOperationException` stays (the state machine of the verbs is the subject) |
| `Argument_Property_ByPath`, `_ByReference`, `_ByType`, `_ByTypeAndOccurrence`, `Argument_Parameter`, `Argument_ParameterGroup`, `Argument_Value`, `Argument_ValueNull`, `Argument_Values`, `Function_Count_At_Left`, `Function_Count_At_Right` | P1b (they parse the condition alone) |
| Theories `LogOp_First_Ignored` (13 rows) and `LogOp_Second_Handled` (13 rows) through 26 helpers `LogOp_First_Ignored_*`, `LogOp_Second_Ignored_*` | `Raw("TRUE")` / `Raw("FALSE")` → P3; the expected operators and `NOT` stay |

### 5.5 Other entity query tests

| Test | Proposal |
|---|---|
| `SelectQueries.Resultset_AggregateFunction_Expression` (theory) | `AddExpressionToResultset($"{fn}({e.Alias}.{col})")` → `AddToResultset(SqlExpressions.Aggregate(fn, column of e), typeof(double), "my")`; the theory's `expectedFunction` string becomes an `AggFn` argument; P1 for the assertion |
| `SelectQueries.Resultset_Auto`, `_Auto_Filter_Ordinary`, `_Auto_Filter_FK` | P1 |
| `SelectQueries.Execute_ReadManually` | **D9** (`QueryNameResolver`) |
| `QueryiesOnDb_AdvancedSelect.Resultset_Function` | P4 |
| `QueryiesOnDb_Infrastructure.TestFunctionRead` (two private overloads, called 21 times by the 20 `Functions_*` tests: `Abs`, `AbsReal`, `Round1–3`, `Trim`, `Left`, `TrimLeft/Right`, `Upper`, `Lower`, `ToString`, `ToInt`, `ToDouble`, `Year`, `Hour`, `Minute`, `Second`, `Month`, `Day`) | P4 inside the helper: `AddToResultset(SqlExpressions.Function(functionId, query.GetReference(propertyName).Expression[, SqlExpressions.Number((int)arg2)]), typeof(T), "fn")`; the extra argument is an `int` (1, 2, 3) in every call and stays a literal as in the text; the signature and the 21 calls unchanged |
| `QueryiesOnDb_Infrastructure.Functions_Concat`, `Functions_Length` | P4 |
| `QueryiesOnDb_Infrastructure.SqliteDate_StoreDateMode` | `GetReference(...).Alias` in `AddExpressionToResultset` → `AddToResultset(r.Expression, …)` |
| `QueryiesOnDb_UpdateAndBasicSelect.InsertSelect_Autoincrement`, `_NoAutoincrement` | P4 |
| `QueryiesOnDb_UpdateAndBasicSelect.Update_Multiple_ByExpression` | `AddUpdateColumnByExpression(name, GetSqlFunction(Concat, alias, prefix+"n"))` → `AddUpdateColumn(name, SqlExpressions.Function(Concat, r.Expression, SqlExpressions.Parameter("n", DbType.String)))`; the bind and the rows stay |
| `Entity/OData/ModelBuilder.Query_Filter_CmpOp`, `_LogOp`, `_Not`, `_Like_ConstantParameter`, `_Like_FieldParameter`, `_SingleArgumentFunction`, `_MathOp` | P1 (`(builder as QueryWithWhereBuilder).Entities[0].Alias` → the alias of the first table of the parsed statement) |

### 5.6 LINQ tests

| Test | Proposal |
|---|---|
| `LinqUnit.Field_OneEntityQuery`, `Field_DictionaryOfMainEntity`, `Field_ConnectedEntity`, `Field_SecondOccurrenceOfEntity`, `_2` | `Text(connection, r).Should().Be(query.GetReference(…).Alias)` → `r.Should().Be(query.GetReference(…).Expression)` (equality of nodes; `r` is already the node). `LinqUnit` has read nodes since Phase 6 step 2 (`4ed11b4`, the alternative of Phase 6 decision 2); these five lines are what is left of it |
| `LinqUnit` (66 `MatchPattern(query, "@1…")`), `LinqExtension` (11) | Unchanged: the helper of decision 2 |
| `LinqExtension.Resultset1`, `Resultset2`, `Resultset3` | `ResultColumn(0).Expression` (text) → the generator's text of the item's node (`Generator.ExpressionText(item.Node)`, internal); the same `MatchPattern` |

### 5.7 Renderer tests (decision 3)

| Test | Uses | Proposal |
|---|---|---|
| `Geo/DataSelecting/GeometryRenderTest` (10 tests: `SupportsGeometryQuery_FalseOnUnsupportedDialect_AndRenderersThrow`, `Postgres_Functions`, `Postgres_Predicates`, `MysqlFamily_Functions_And_PortableDWithin`, `Mssql_Functions`, `Mssql_Predicates_NormalizedToBit`, `Oracle_Functions_WithDefaultAndExplicitTolerance`, `Oracle_IsEmpty_IsUnsupported`, `Oracle_Predicates_RelateMasks`, `Oracle_Crosses_IsUnsupported`) | `GeometryFunction` 38, `GeometryPredicate` 30 | R9. The expected text has operands written as text (`t.shape`, `@g`, and `@g` for Oracle too); through nodes the generator would write its own alias and `:g`, so the leaf renderer (operands already rendered) is the right unit, and stays the unit under test |
| `Geo/TableManagement/GeometryDdlGenerationTest`: 7 column tests | `GeometryColumnDDL` | R9: the DDL generator's column renderer |
| `GeometryDdlGenerationTest.Mssql_SpatialIndex_UsesGeometryGridAndBoundingBox`, `_WithoutBoundingBox_Throws` | `MssqlTableDdlBuilder` (the shim of Phase 3 decision 1) | R9: the MSSQL DDL generator's output, when the shim goes (Phase 3 decision 1) |
| `SqlDb/LanguageSpecificsTypeTests.Sqlite_JsonExtract_ValidPath`, `_UnsafePath_Throws` | `JsonExtract` | R9 (operand `col` written as text, as above) |
| `SqlDb/SqlDbConnectionTest.LanguageSpecific_FormatValue` | `FormatValue` | R9 |
| `Utils/DummyDb/DummyDbSpecifics` (overrides of `GeometryFunction` / `GeometryPredicate`) | override | R9: the override moves with the renderers to the dummy dialect's generator |

### 5.8 The rest

| Test | Proposal |
|---|---|
| `Geo/DataManagement/GeometryValueWrapTest.Insert_ExplicitExpressionOverridesAutoWrap`, `Update_ExplicitExpressionOverridesAutoWrap` | `SetColumnValueExpressions(("shape", GeometryFunction(...ParameterToken...)))` → `SetColumnValue("shape", SqlExpressions.Geometry(FromWkb, Parameter("shape"), srid: 9999))`; same expected text. Needs decision 5 a |
| `Geo/GeoPlaygroundSpatialiteTest` (helper `WrapGeo`) | the same, needs decision 5 a |
| `InstanceLock/SqlFunctionNowTest.Now_And_LinuxSeconds_AreCurrent` | `AddExpressionToResultset(GetSqlFunction(Now))` with `SuppressScalarProtection` → `AddToResultset(SqlExpressions.Function(Now), …)`; the flag is not needed |
| `Legacy/CreateAndDropTests.CreateDropAndCrud` | `AddUpdateColumnExpression(col, GetSqlFunction(Concat, …))` → `AddUpdateColumn(col, SqlExpressions.Function(Concat, …))` |
| `SqlDb/AdvancedSelectTest.LeftJoin_And_Aggregates` | `GetAlias` + `GetSqlFunction` in `AddExpressionToResultset` → P4 |
| `SqlDb/AdvancedSelectTest.Union`, `SqlDb/SqlQueryBuilder/CreateIndex.UnionDistinctWithOrder` | `union.AddOrderBy(union.QueryTableDescriptor[name])` → P5 (decision 5 b) |
| `SqlDb/AdvancedSelectTest.Pivot` | `AddTable(sourceSelect.QueryTableDescriptor)` + its columns → P5 `AddTable(sourceSelect, joinType)` (decision 5 b) |
| `SqlDb/BasicQueryTests.T2_3_UpdateMultipleRecords` | `AddUpdateColumnExpression` with `GetAlias` → `AddUpdateColumn(column, SqlExpr)` |
| `SqlDb/SqlQueryBuilder/UpdateQueries.Update_UsingExpression` | `AddUpdateColumnExpression(column, text)` → `AddUpdateColumn(column, SqlExpr)`; the expected text unchanged |
| `Catalog/Controller/CatalogEntityControllerTest.Update_HoldsTheLockForTheDefaultLease` | a `GetQuery($"SELECT expires_at - {GetSqlFunction(LinuxSeconds)} … {ParameterInQueryPrefix}name")` → the same select built: a `TableDescriptor` of `ef_catalog_lock` in the test, `AddToResultset(Subtract(Column(expires_at), Function(LinuxSeconds)))`, `Where.Property(name).Eq().Parameter("name")` |
| `SqlDb/QueryNamesTest` (3; `QueryNames` came from master before the branch, `17ec3a5`), `SqlDb/QueryBuilder/RawSqlQueryBuilderTest` (1), `SqlDb/Query/Parameters.CopyParams` (1) | **D** |

### 5.9 Branch tests (adjusted, reported)

- Tests of the string facades themselves (their subject is the removed member): `ConditionFacadeTests` (`In_OverText_*`,
  `IsNull_AndExists`, `Text_IsSplicedAsIs_InAChain`, `AGroup_OfOneText_*`, `AnUnknownLogicalOperation_*`,
  `IsEmpty_AndAnOpenGroup`, `TheScalarGuard_StillAppliesToText`), `GateFixesTests.AGroupOfOneCondition_WithCallerText_*`,
  `_WithANameOnly_*`, `SelectFacadeTests.AColumnOfAnotherQuery_StaysText`, `TextExpressions_KeepTheirAggregateFlag`,
  `UpdateDeleteFacadeTests.Update_TextAndSubquery_AreSplicedAsIs`, `InsertFacadeTests.ParameterNames_AndValueExpressions`,
  `EntityConditionEdgeTests.ABuilderOfText_IsEmbeddedAsItsText`, `EntityConditionShapeTests.TheRawText_OfTheCaller_StaysText`,
  `DynamicPropertyPlanTests.ATextLeaf_*`, `ADeleteByATextLeaf_*`, `OutOfScopeReferenceTests.ACorrelatedSubquery_AsTheTextOfTheStringHelper_DoesNotThrow`
  → deleted in Phase 9 with their members (D).
- `QueryNames` (`DynamicPropertyLoweringTests` 2, `EntityTextGoldenTests.Normalize*`, `WriterTests`,
  `LinqDynamicPropertyLoweringTests`, the two benchmarks) → Phase 9 step 1 (D9).
- `ParameterInQueryPrefix` / `TableAliasInSelect` in the golden recorders and `DialectGeneratorTests`,
  `HierarchyFacadeTests` → the generator's own prefix (internal).
- Aliases, `ResultsetItem.Expression`, `GetAlias`, `QueryTableDescriptor` in `SelectFacadeTests`, `GateFixesTests`,
  `PagingAndUnionFacadeTests`, `LiveSubqueryTests` → P1 / the item's node / P5.
- `InstanceLockNodeTests.ADialectWithoutLinuxSeconds_RefusesTheClaim` → the generator refuses the function.

## 6. Measure of the phase

1. `RemovedApiTestUseCountTest` (step 0): uses of the members of §11.3 in the test projects with status `move` in its
   table → **0** (the rows left are D, D9 and R9, as NG approved, and `kept`, a member that stays and shares the form). At drafting: existing 407 uses in 30 files, branch 68 in 24 files (a
   use being a member on a line; the test's own count, by occurrence, is recorded at step 0).
2. The allow-list itself: only tests approved as D, D9 or R9; its size reported at the gate.
3. Corpus of the database tests moved (rule 3): 100 % same or equivalent by the tool.
4. A scratch build with the `[Obsolete("P9:…")]` tags at the gate: warnings only in the allow-listed tests (the
   cross-check of item 1; not committed).

## 7. Acceptance

- `../PLAN.md` Phase 8: a search of the test projects for the removed members finds only the tests NG approved for
  deletion (D) and, by decisions 6 and 3, to move with Phase 9 step 1 (D9) or step 3 (R9).
- Every moved test passes on the branch with the string API present; the full tier twice: EF.Test, Sql.Test, schema
  snapshot.
- The numbers of §6. The additions of step 1 with their new tests green on the six connections.
- NG approves the gate and the list of what Phase 9 removes.

## 8. Decisions for NG

1. **Table aliases in assertions on a parsed statement (P1: 63 existing uses in `Select.cs` 33, `SelectQueries.cs`
   23, `ModelBuilder.cs` 7).** *Recommendation:* read the alias from the parsed statement (`select.Table(n).TableAlias()`),
   the form `Select.cs` already uses; the assertion keeps its meaning (the field belongs to the n-th table) and stops
   depending on how the library names sources. *Alternative:* fix the generator's aliases (`t0`, `t1` …) and assert them
   literally — simpler tests, but every test then pins the naming of Phase 9.
2. **Aliases where there is no statement to read them from:** the `@n` of `StringAssertionsExtension` (77 callers in
   `LinqUnit`, `LinqExtension`; the fragments are expressions, not statements) and the 11 tests of
   `Entity/Query/ConditionBuilder.cs` that parse the condition alone (P1b, 17 uses). *Recommendation:* one internal
   accessor, visible to the tests, giving the name the generator writes for the n-th source of a query; it returns
   today's alias now, and Phase 9 step 1 keeps it equal to what the generator writes. The helper reads it (no caller
   changes); the 11 tests call it instead of `Entities[n].Alias` (one line each). *Alternative:* rewrite those
   assertions to equality of nodes (`r.Should().Be(SqlExpressions.Concat(ref1.Expression, ref2.Expression))`) —
   stronger, but 77 + 11 rewritten assertions.
3. **Renderer tests (§5.7, 82 uses).** The renderers of design §9.5 move into the generators in Phase 9 step 3. A look at
   the expected strings shows that the first idea (the same strings through `Generator.ExpressionText` over the nodes)
   does not hold: the requests carry their operands as text (`t.shape`, `@g`, `col`), the expected strings keep them (`@g` even
   for Oracle), and a node would be written with the generator's alias and the dialect's prefix (`:g`).
   *Recommendation:* R9 — no change now; in Phase 9 step 3 the same calls move to the leaf renderers inside the
   generators (internal, operands already rendered), the expected text unchanged; approval of that change now.
   *Alternative:* rewrite them now as text of whole nodes, with new expected strings for every dialect (68 + 14
   assertions rewritten, the renderer no longer tested apart from the writer).
4. **Deletion (D).** `QueryNamesTest` (3), `RawSqlQueryBuilderTest` (1), `Parameters.CopyParams` (1),
   `Entity/Query/ConditionBuilder.Argument_Raw_CompleteExpression`, `Argument_Raw_Arguments`,
   `Argument_Error_InjectionProtection`, `SqlInjectPolicy.InSelectBuilder_OrderAndGroup`, and the lines of §5.3 in
   `SqlInjectionPrevention`, `InSelectBuilder_Resultset`, `ConditionalQuery_Where`, `T2_2_SqlInjectionProtectionInUpdate`.
   *Recommendation:* approve; they stay green until Phase 9 deletes them together with their members, so a member is
   tested as long as it exists. The protection of `GetQuery(string)` and of the aliases (`AddToResultset(…, alias)`)
   keeps its tests.
5. **Public additions the moved tests need.**
   a. **A geometry expression** (`SqlExpressions.Geometry(SqlGeoFunctionId, …)` / `GeometryPredicate(…)` over the
      internal nodes) — for `GeometryValueWrapTest` (2) and `GeoPlaygroundSpatialiteTest`. *Recommendation:* add; a
      caller that sets a geometry column by an expression has no other way once `SetColumnValueExpressions` goes.
      *Alternative:* D for the two `ExplicitExpressionOverridesAutoWrap` tests and the auto-wrap only in the playground.
   b. **A select as a source and a union ordered by a result column** (`QueryTableDescriptor`, 6 existing tests:
      `AdvancedSelectTest.Union`, `Pivot`, `CreateIndex.UnionDistinctWithOrder`, `Select.TableDescription`,
      `Select.HierachicalSelectCore_IdOnly`, `_Complete`).
      *Recommendation:* add `AddTable(AQueryBuilder, TableJoinType)` (design §11.2) returning an entity whose `Table`
      lists the result columns (names and types, no text), and keep `QueryTableDescriptor` as that columns-only
      descriptor (no `({Query})` name) so `union.AddOrderBy(union.QueryTableDescriptor["b"])` keeps compiling; Phase 9
      then removes only its text. `QueryTableDescriptor` then leaves the list of design §11.3 (amended at the gate) and
      the measure of §6 does not count it. *Alternative:* remove it as §11.3 says, add
      `UnionQueryBuilder.AddOrderBy(string resultColumn)`, and move the 6 tests to `AddTable(AQueryBuilder, …)` /
      `ResultColumn(i)` / the new order.
6. **Tests tied to the placeholder text (D9).** `SelectQueries.Execute_ReadManually` (it resolves the placeholders
   with `QueryNameResolver`, as it does since `17ec3a5` on master, before the branch) and six branch tests cannot move while
   `QueryNames` exists. *Recommendation:* they move in Phase 9 step 1, with the generator's aliases: the resolver line
   goes and the test reads `ResultColumn(i).Alias` directly. Approval of that change now.
7. **`[Obsolete]` compat classes that take or produce text** (`AddWhereFilter`, `AddHaving(…, string parameterName)` …).
   No existing test uses them (the branch `ExpressionApiTests` uses `AddHaving` twice). *Recommendation:* delete in
   Phase 9 with the string API; the two branch uses move to `Having`.
8. **A public expression for a dynamic property** (deferred here by Phase 5 decision 5 and `../PLAN.md` at Phase 5).
   No test of this list needs it: the dynamic-property tests use the fluent members, and `IsNull` / `NotNull` of
   design §11.2 exist (`DynamicPropertyConditionBuilder`). *Recommendation:* not in Phase 8; it stays out unless a user
   asks for it. *Alternative:* add it in step 1.

## 9. Risks

- **A moved test that passes for the wrong reason.** A filler operand replaced by a comparison may change what the
  parser of the tests sees (`TRUE` vs `1 = 1`); rule 2 keeps the assertions and §5 lists where an assertion reads the
  comparison instead of the literal.
- **P1 on a table used twice**: the n-th table of `FROM` must be the same occurrence the old alias named; the tests of
  §5.1 with `TableUsedTwice` / `TwoSameTables` are checked against the old alias while both exist.
- **The helper of decision 2** must give exactly the name the generator writes for a fragment rendered alone; a test
  of the helper (new file) pins it for the sources of `LinqUnit`.
- **`SqlExpressions.Parameter("shape")` in `GeometryValueWrapTest`** (decision 5 a) must write the name the insert
  binds (`@shape`); the expected text `ST_GeomFromWKB(@shape, 9999)` is checked against it before the test moves.
- **Library additions late in the branch** (decision 5) are public API: they follow design §11.2 and get docs in
  Phase 9 step 5.

## 10. Outcome

| Step | Commit | Result |
|---|---|---|
| 0 | `d9c8084` | **Counter.** `QueryModel/RemovedApi/RemovedApiTestUseCountTest` with `RemovedApiScanner` (patterns over the text with comments and the text of literals blanked, the code of interpolations kept; each occurrence given to the member of the test it is in) holds the uses to `RemovedApiUses.txt`, both ways (a new use fails, a row the source no longer has fails), so each step removes its rows; at the gate no row is `move`. Calibrated file by file against the inventory of §2.1 (the obsolete-tagged build): the same uses, plus the continuation lines of chains and the `Moq` set-ups of `GetAlias`, minus `QueryTableDescriptor` outside `AddTable(x.QueryTableDescriptor, …)` (decision 5 b); the patterns are also checked not to find the replacements of §2.2 / §5. The MongoDB tests are not scanned (their builders share `Add(string, CmpOp, …)` and `Value(…)`; the tagged build found no use there). Status `kept`: the entity `Value(object)` with a string literal, which binds and stays (16, read one by one). **At step 0:** 497 occurrences in 285 rows. `move` 307: existing 275 in 139 members of 19 files, branch 32 in 19 members of 13 files; `D` 77: existing 51 in 13 members of 7 files (decision 4), branch 26 in 18 members of 9 files (§5.9); `D9` 13 (existing 1, `Execute_ReadManually`; branch 12); `R9` 84, existing, 24 members of 5 files; `kept` 16. Not counted: the `[Obsolete]` compat classes (decision 7; the two `AddHaving` of the branch `ExpressionApiTests` move in step 6). Under decision 5 b `Union`, `CreateIndex.UnionDistinctWithOrder`, `HierachicalSelectCore_IdOnly` / `_Complete` and the branch `PagingAndUnionFacadeTests` keep `QueryTableDescriptor` unchanged; `Pivot` moves (counted); `TableDescription` changes only for its `AddExpressionToResultset`. **Corpus baseline** at `a9eb657` (before any test edit): `TestResults/query-model/phase8/base1`, `base2`; both runs `Gehtsoft.EF.Test` 5404 passed, 15 skipped, `Sql.Test` 244 passed. Noise between the two runs: `Sql.Test` identical (664184); `Gehtsoft.EF.Test` same 85432, changed 0, missing 0, extra 645 in 18 groups, all `CatalogParityTest`: in the second run it reads the schema of more tables that exist when it runs (the FTS tables on the server connections, the Northwind tables of the SQLite file; 485 reads more, none fewer): the state of the database. The second run has the 86077 commands of the Phase 7 gate run: **`base2` is the reference of the gate**. The rows of the mock set-ups (`Condition` and `ConditionFacadeTests` constructors, `GateFixesTests.NewCondition`: `GetAlias`, `Alias`) are `move`; if a D test of their class still needs the mock, they stay until Phase 9 with it (§5.2) and become D, reported at that step. |
| 1 | `74aed8b` | **5 a.** `SqlExpressions.Geometry(SqlGeoFunctionId function, SqlExpr geometry, SqlExpr other = null, int srid = 0, double tolerance = 0)` (FromWkb: the WKB value, an SRID, no other, no tolerance; Distance: two geometries; the rest: one; the operands are checked) and `SqlExpressions.GeometryPredicate(SqlGeoPredicateId predicate, SqlExpr a, SqlExpr b, double distance = 0, double tolerance = 0)` (distance only for DWithin), over the internal `SqlGeoFunction` / `SqlGeoPredicate`. A geometry set by `SetColumnValue` / `AddUpdateColumn(column, SqlExpr)` is not wrapped again (the rewrite wraps a value or a parameter only): `INSERT INTO geo_rt ( shape) VALUES (ST_GeomFromWKB(@shape, 9999) ) ` and `UPDATE geo_rt SET shape=ST_GeomFromWKB(@shape, 9999)` pinned on the dummy dialect. Tests: `QueryModel/Facades/GeometryExpressionTests` (22: the two texts, the predicate and the functions of one and two geometries equivalent to the old `GeoPredicate` / `GeoScalar` on the six dialects, the operand checks), `GeometryExpressionRowsDbTests` (insert, update, predicate, distance; the five server engines, SQLite has no geometry without SpatiaLite, as in the other geometry acceptance tests). **5 b.** `SelectQueryBuilder.AddTable(AQueryBuilder query, TableJoinType joinType)`: the statement is taken as it is (the builder is frozen, as a subquery), the entity's `Table` lists the result columns by the names the generator writes (`column1`… for an unnamed one) and their types, no text; a column of the entity is a reference to the output of the derived table. Refused: null, the query itself, a builder with no statement (a delete…), a column that is not a result column. `QueryTableDescriptor` is not changed: it keeps its `({Query})` name until Phase 9 removes the text. Library: `QueryBuilderEntity.Source` is any `SqlSource` (internal), `Reference(column)`; `SqlGenerator.ResultName` names the columns of a hierarchy by themselves (it cast every non-union to a select). Tests: `QueryAsSourceTests` (36: select, the same select twice, union, hierarchy, paging of the outer query, equivalent to the old text on the six dialects where the old text is right; the facts), `QueryAsSourceRowsDbTests` (the same shapes on the six connections). **Found:** (1) the old text of a **union** as a source is its first part only (`UnionQueryBuilder.QueryTableDescriptor` is the descriptor of its first query): the union is lost silently; the new source is the whole union, the test compares with the old text where the union is put in place of its first part. (2) On **SQL Server** the old text of a **hierarchy** as a source put the CTE inside the derived table, `JOIN (WITH …)`, which the server does not accept; the new statement takes the CTE to the top (rows checked). (3) On **MySQL / MariaDB** a hierarchy as a source throws, as the hierarchy does: the old way when the descriptor is taken, the new one when the outer query is compiled. (4) On **Oracle** the level of a hierarchy was the pseudo-column `LEVEL`, which a query around it cannot name (ORA-01747), with the old text as with the new. **NG 2026-12-20: give the column a name.** The walk writes `LEVEL AS "LEVEL"` (quoted, upper case as Oracle names a column and as `OracleQuery` reads a name, so `GetValue("level")` keeps working) and a reference from the query around it writes `."LEVEL"`: the generator asks the dialect for the name of a column of a hierarchy (`HierarchyColumnName`, used by `OutputName` for a hierarchy source and a query source over a hierarchy). The rows test reads the level on Oracle; the branch `HierarchyFacadeTests.Oracle_ConnectBy` expects the new text (a branch test, adjusted). The corpus shows it: 5 Oracle commands of `HierarchicalSelectTest` and `Legacy.HierarchicalTests` changed `LEVEL` to `LEVEL AS "LEVEL"`, the tests unchanged and green. **Counter:** 3 new "does not find" cases (`AddTable(query, …)` with `Table[…]`, the two geometry factories); 5 new rows `D`, the old forms of `QueryAsSourceTests` (`AddTable(x.QueryTableDescriptor, …)`), so 502 occurrences in 290 rows, `D` 82 (branch 31). **Full tier** (Release, `TestResults/query-model/phase8/step1`): `Gehtsoft.EF.Test` 5532 passed, 15 skipped; `Sql.Test` 244 passed. Corpus against `base2` (`step1b`, after the Oracle name): `Gehtsoft.EF.Test` same 86072, changed 5 (the Oracle walks above), missing 0, extra 640, all from the two new rows tests; `Sql.Test` same 664184, nothing else. |
| 2 | `50953a7` | **Accessor of decision 2:** internal `QueryWithWhereBuilder.SourceName(int index)`, the name of the n-th source in the model (`Source.TransitionalName`, which the generator writes as it is today; the entity alias follows it everywhere, the dynamic-property planner included); Phase 9 step 1 keeps the two equal. **Helper:** the `@n` of `Entity/Tools/StringAssertionsExtension` reads `SourceName(n - 1)` instead of `Entities[n - 1].Alias` (one line; its 80 callers in `LinqUnit` / `LinqExtension` unchanged and green). New test `QueryModel/Facades/SourceNameTests` (2): the name of each source (a table, a joined table, a query source) is the one the statement writes, and the one a fragment of an entity query rendered alone writes (the `LinqUnit` shape), through `@1` / `@2`. **Mock of `SqlDb/SqlQueryBuilder/ConditionBuilder.cs`:** the `GetAlias` set-up is still needed: without it the tests that are not moved fail (`Property`, `PropertyWithEntity`, the theories `WrapLeft`, `WrapViaExension` …: a `ConditionBuilder` over the mock provider writes a column through `GetAlias`). By §5.2 it stays until Phase 9 removes the member: its two rows (`Condition | GetAlias`, `Condition | Alias`) are `D`. In Phase 9 those tests need a provider that gives a column as a node; noted for the Phase 9 plan. **Counter:** 501 occurrences in 289 rows; `move` 304, `D` 84. **Full tier** (`step2`): `Gehtsoft.EF.Test` 5534 passed, 15 skipped; `Sql.Test` 244 passed; corpus against `step1b` identical (86717 / 664184). |
| 3 | `c2b0935` | **`SqlDb/SqlQueryBuilder/Select.cs`** (§5.1): P1 (`select.Table(n).TableAlias().Value`) in `Resultset_AggFn`, `Resultset_AddAll_*`, `Resultset_PlainColumn_TwoTables` / `_TableUsedTwice`, `From_TwoTables_Autojoin_*`, `From_TwoTables_Join_Manually` (`obe` / `qbe.Alias` → tables 0 / 1), `OrderBy`, `GroupBy_*`, the field operands of `Where_Subquery` (the subquery's from its parsed subselect). Where the assertion is about the alias of the table itself (`From_TwoTables_NoJoin`: the statement's alias equals the builder's; `Where_Subquery`: `HaveTableAlias`) P1 would compare the statement with itself: those 4 lines read the accessor of decision 2 (`SourceName(n)`), which keeps their meaning. `Resultset_RawExpression` → `AddToResultset(query.Column(category[1]), "ma")`; `TableDescription` → `AddToResultset(SqlExpressions.Add(Value("a", String), Value("b", String)), "custom")` (same name and type), `QueryTableDescriptor` kept (decision 5 b); `Where_Simple`, `Having_Simple`: `Raw("TRUE")` → `Expression(Eq(1, 1))`, the assertion reads `EQ_OP` (P3). **`SqlDb/SqlQueryBuilder/ConditionBuilder.cs`** (§5.2): `Raw("1")` / `Raw("2")` → `Expression(Number(1 / 2))` (`BeConstant` unchanged); `QueryOp` → `Expression(Number(1))` or `And()`, `.Is(op).Query(select)`; `And_IsDefault_*` and `LogOp_And_IsDefault` → comparisons of the columns `a`…`d` of a table `t` in the test (`Letter(name)`, the field names asserted unchanged); the text `TRUE` / `FALSE` of the 30 helpers and the 4 `Terminate_*` → `True` = `1 = 1`, `False` = `1 <> 1`, the `*_Direct` helpers through `Add(LogOp, SqlExpr)`, the extension ones through `.Expression(…)` in the same positions; the trees stay, the leaves are read as `EQ_OP` / `NEQ_OP` instead of the constants TRUE / FALSE (P3; no boolean literal in `SqlExpressions`). **Stopped, to NG:** `WrapRight` (17 rows), `CountRight`: `Value("a")` → `Value("a", DbType.String)` binds a parameter, so `BeConstant("a")` cannot hold (no string literal in the model, design §12). **NG 2026-12-20: a number.** The left operand is `Expression(Number(1))`, the assertion `BeConstant(1)`; the two lines that switched the scalar guard off for the text `"a"` go with it (follow-up commit); `move` 198. **`UpdateQueries.Update_UsingExpression`** → `AddUpdateColumn(f2, Multiply(Column(f2), Number(1.5)))`, the expected tree unchanged. **`AdvancedSelectTest.LeftJoin_And_Aggregates`** → `AddToResultset(Aggregate(Sum, Multiply(Column(quantity, e1), Column(unitPrice, e1))), "total")` (an aggregate, as the text was marked, so it stays out of the GROUP BY of the dialects that group every column); **`Pivot`** → `AddTable(sourceSelect, TableJoinType.Left)` and `j.Table[…]` (P5); **`BasicQueryTests.T2_3_UpdateMultipleRecords`** → `AddUpdateColumn(longv, Multiply(Column(longv), Number(2)))`. The D tests and lines of §5.3 stay as they are (green until Phase 9). **Counter:** 65 rows gone; 397 occurrences in 224 rows, `move` 200. **Full tier** (`step3`): `Gehtsoft.EF.Test` 5534 passed, 15 skipped; `Sql.Test` 244 passed. **Rule 3**, corpus against `step2`: same 86711, changed 6, all equivalent (`LeftJoin_And_Aggregates` on the six connections: `SUM(a*b)` → `SUM(a * b)`), missing 0, extra 0; `Pivot` and `T2_3` send the same commands as before; `Sql.Test` identical. |
| 4 | `1763d42` | **`Entity/Query/ConditionBuilder.cs`** (§5.4): P1b through `AliasOf(query, n)` (new `Entity/Query/QueryAliases.cs`, reads `SourceName(n)`) in the 11 tests that parse the condition alone (15 lines); `Argument_Error_*` (5): the text operands `Raw($"{alias1}.a")` / `.b` → `Property("A")` / `Property("B")` in the same positions, the alias line gone, `InvalidOperationException` expected as before; the 26 helpers of `LogOp_First_Ignored` / `LogOp_Second_Handled`: `Raw("TRUE")` / `Raw("FALSE")` → `Expression(True)` / `Expression(False)` (`1 = 1`, `1 <> 1`), the operators and `NOT` asserted as before, the leaves read as `EQ_OP` / `NEQ_OP` (P3, as in step 3). The D tests (`Argument_Raw_*`, `Argument_Error_InjectionProtection`) unchanged. **`SelectQueries.cs`** (§5.5): `Resultset_AggregateFunction_Expression` → `AddToResultset(SqlExpressions.Aggregate(function, GetReference(type, occurrence, property).Expression), typeof(double), "my")`; the theory gets an `AggFn function` argument in front of `expectedFunction` (the string stays for the assertion); `Resultset_Auto`, `_Auto_Filter_Ordinary`, `_Auto_Filter_FK` and the aggregate test: P1 through a private `AliasIn(select, query, entity)` = the alias of the FROM table at the entity's place (21 + 1 lines). `Execute_ReadManually` D9, unchanged. **`QueryiesOnDb_*`**: `Resultset_Function`, `Functions_Concat`, `Functions_Length`, the two `TestFunctionRead` (signatures and the 21 calls unchanged, `arg2` → `Number((int)arg2)`, the result type `typeof(T)`), `SqliteDate_StoreDateMode` (`Function(Year … Second, r.Expression)`), `InsertSelect_Autoincrement` / `_NoAutoincrement` (`Multiply` / `Add` with `Number`), `Update_Multiple_ByExpression` → `AddUpdateColumn(name, Function(Concat, r.Expression, Parameter("n", String)))` (P4). **`OData/ModelBuilder.cs`**: the 7 `Query_Filter_*` read the alias from `select.Table(0)` (P1). **`LinqUnit`**: 5 lines `Text(r) == GetReference(…).Alias` → `r.Should().Be(GetReference(…).Expression)` (node equality); **`LinqExtension.Resultset1–3`**: `ResultColumn(0).Expression` → `Generator.ExpressionText(ResultColumn(0).Node)`, the same `MatchPattern`. **Counter:** 88 rows gone, none new; 244 occurrences, `move` 47 (step 5). **Full tier** (`step4`): `Gehtsoft.EF.Test` 5534 passed, 15 skipped; `Sql.Test` 244 passed. **Rule 3**, corpus against `step3`: identical (86717 / 664184; changed, missing, extra 0) — the moved DB tests send the same commands as before. |
| 5 | `be2902d` | **`Geo/DataManagement/GeometryValueWrapTest`**: `Insert_ExplicitExpressionOverridesAutoWrap` → `SetColumnValue("shape", SqlExpressions.Geometry(FromWkb, Parameter("shape"), srid: 9999))`, `Update_…` → `AddUpdateColumn(table["shape"], the same)`; the expected texts unchanged, the unused `specifics` lines gone. **`Geo/GeoPlaygroundSpatialiteTest.WrapGeo`**: the same through `SetColumnValue` per column; its `connection` argument, now unused, removed with the three calls. **`InstanceLock/SqlFunctionNowTest.Now_And_LinuxSeconds_AreCurrent`**: `AddToResultset(SqlExpressions.Function(Now / LinuxSeconds), alias)`, no `SuppressScalarProtection`; the two `NotBeNullOrEmpty` assertions read the generator's text of the same nodes (`Generator.ExpressionText`). **`Legacy/CreateAndDropTests.CreateDropAndCrud`**: `AddUpdateColumn(vstring, Function(Concat, Column(vstring), Parameter("p", String)))`. **`Catalog/Controller/CatalogEntityControllerTest.Update_HoldsTheLockForTheDefaultLease`**: the text select → the same select built: a `TableDescriptor` of `ef_catalog_lock` (`name`, `expires_at`) in the test, `AddToResultset(Subtract(Column(expires_at), Function(LinuxSeconds)), "remaining")`, `Where.Property(name).Eq().Parameter("name")`. **Counter:** 12 rows gone, none new; 229 occurrences, `move` 32 (all branch tests, step 6). **Full tier** (`step5`): `Gehtsoft.EF.Test` 5534 passed, 15 skipped; `Sql.Test` 244 passed. **Rule 3**, corpus against `step4`: same 86705, changed 12, **all `different` for the tool, all equivalent in meaning; NG 2026-12-20: accepted as allowed under rule 3**: `CreateDropAndCrud` on the 6 server and file connections (`SET VSTRING = CONCAT(VSTRING, @P)` → `CONCAT(CREATEDROPTEST1.VSTRING, @P)`, `||` alike: the column node is written qualified by the table, the text had it bare); `Update_HoldsTheLockForTheDefaultLease` on the same 6 (the built select names its table and its result column: `SELECT T.EXPIRES_AT - <now> AS REMAINING FROM EF_CATALOG_LOCK T WHERE T.NAME = @NAME` for `SELECT EXPIRES_AT - <now> FROM EF_CATALOG_LOCK WHERE NAME = @NAME`; the builder always aliases its source, and a result column without a name would get one). Missing 0, extra 0; the geometry and `Now` tests send the same commands; `Sql.Test` identical. |
| 6 | `4acd506` | Branch tests (§5.9), adjusted. **Library:** `SqlGenerator.ParameterPrefix` and `TableAliasKeyword` (the generator is internal; today they read the specifics, Phase 9 step 3 keeps them where the renderers go). **Prefix and alias keyword:** the five golden recorders (`ConsumerText`, `DynamicPropertyText`, `EntityText`, `LinqText`, `Sql.Test` `ParserText`), `HierarchyFacadeTests.SqliteAndPostgres_ARecursiveCte_AsAQueryOfItsOwn`, `DialectGeneratorTests.EveryDialect_RendersWithItsParameterPrefixAndAliasKeyword` read `Generator.ParameterPrefix` / `TableAliasKeyword`; the golden files unchanged. **`InstanceLockNodeTests.ADialectWithoutLinuxSeconds_RefusesTheClaim`:** `GetSqlFunction(LinuxSeconds) == null` → the generator refuses `Function(LinuxSeconds)` with `FeatureNotSupported`. **`ConditionFacadeTests.Functions_WrapTheSide`:** the expected text from the renderer → the literal `UPPER(t.a) = LOWER(@p)`. **Aliases:** `PagingAndUnionFacadeTests` (3), `SelectFacadeTests.GroupBy_IsCompletedOnce_*`, `TheStatement_SharesTheSources_*` (its WHERE text), `GateFixesTests.ACorrelatedColumnWithoutAlias_*` read `SourceName(0)` in their expected texts; `TheStatement_SharesTheSources_*`: the first source `BeSameAs(Entities[0].Source)` (as the second already was). **Result items:** `TheStatement_SharesTheSources_*` → `ResultColumn(n).Node == Column(…)`; `Aggregates_AndTheirGeneratedAliases` → `ResultColumn(2).Node == SqlAggregate(Count, Column(ProductName), distinct)`; `GateFixesTests.ACorrelatedColumnWithoutAlias_*` → `inner.ResultColumn(0).Node == outer.Column(CategoryName)`; `LiveSubqueryTests.ASelectInTheResultset_IsASubqueryColumn` → the generator's text of the item's node. **`D`:** the `GetAlias` set-ups of the mocks in `ConditionFacadeTests` and `GateFixesTests.NewCondition` (4 rows): without them 13 tests that this phase does not move fail (checked, files restored); they go with the provider in Phase 9, as the set-up of step 2. The D tests of the string facades unchanged. **Counter:** `move` 0; 201 occurrences: `D` 88, `D9` 13, `R9` 84, `kept` 16. **Full tier** (`step6`): `Gehtsoft.EF.Test` 5534 passed, 15 skipped; `Sql.Test` 244 passed. **Corpus** against `step5`: same 86402, changed 0, extra 0, **missing 315**, all in `Catalog/Controller/CatalogParityTest` and all reads of the schema of the FTS tables (`SELECT * FROM FTS_* WHERE FALSE`, `USER_TAB_COLS … 'FTS_*'`, `INFORMATION_SCHEMA.COLUMNS`): the catalog reads the tables the server has, and the FTS tests that create and drop them run in parallel. Not this step (it changed no command): `CatalogParityTest` alone on the same build sends them again (probe `phase8/probe6`, e.g. the Oracle `FTS_WORDS` read of `Create_JsonModel_Parity`, present in `step5` and the probe, absent in `step6`). |
| 7 (gate) | `8d2f616` (tier, schema, benchmark), `9a9197e` (Sonar fix) | **Measure (§6).** 1: `RemovedApiTestUseCountTest`, rows `move` **0** (304 at step 0). 2: the allow-list, 201 occurrences in 101 rows: `D` 88 in 56 (the string-API tests of the existing suite and the branch, the injection tests of §5.3, the `GetAlias` set-ups of the condition mocks of steps 2 and 6, the old forms of `QueryAsSourceTests`), `D9` 13 in 9 (`QueryNames`, decision 6), `R9` 84 in 26 (the renderer tests, decision 3), `kept` 16 in 10 (the entity `Value(object)` with a string, a member that stays). 3: not met by the tool alone: 17 commands are `different`, all by NG's decisions (the Oracle `LEVEL AS "LEVEL"` of step 1, 5; step 5, 12, accepted 2026-12-20); otherwise steps 2, 4, 6 identical, step 3 six commands equivalent. 4: a scratch build (worktree of `8d2f616`, not committed) with `[Obsolete("P9:…")]` on every member of §11.3 (the tagging of the inventory; `QueryTableDescriptor` untagged by decision 5 b; the 13 `#pragma` suppressions of the test projects removed): 171 `P9` warnings in the test projects, 29 files, **all in rows of the allow-list** (`D` 77, `D9` 12, `R9` 82); none in a test that moved. **Full tier twice** (`phase8-gate/run1`, `run2`): `Gehtsoft.EF.Test` 5534 passed, 15 skipped, 0 failed, both runs; `Sql.Test` 244 passed, both runs. **Corpus** against `phase7-gate/run2` (both runs the same numbers): `Gehtsoft.EF.Test` same 86054, changed 23 (equivalent 6, different 17), missing 0, extra 640; the changed are exactly those of the steps: `AdvancedSelectTest.LeftJoin_And_Aggregates` 6 (equivalent, step 3), `HierarchicalSelectTest` 3 and `Legacy.HierarchicalTests` 2 (Oracle `LEVEL`, step 1), `CreateAndDropTests` 6 and `CatalogEntityControllerTest` 6 (step 5, accepted); extra only the new `QueryAsSourceRowsDbTests` and `GeometryExpressionRowsDbTests`. The 315 FTS schema reads missing at step 6 are back (the state of the database, as said there). `Sql.Test`: same 662030, changed 0, missing 0, extra 2154 (`ParserRowsDbTests` and `ParserTextGoldenTests` cases added by the Phase 7 gate commit after its corpus). **Schema snapshot:** identical on all 7 connections. **Benchmark** (two runs of Build, two of Execute) against the Phase 0 baseline: Build `SelectById` 19.90 / 19.99 µs (+8.8 / +9.3 %), `SelectJoinWhere` 31.87 / 32.85 (+4.9 / +8.1 %), `SelectTreeAggregate` 3.36 / 3.55 (−1.7 / +3.8 %), `UpdateByCondition` 1.91 / 1.94 (+12.5 / +14.2 %, over the 10 % as at the Phase 6 and 7 gates, both approved), `LinqProjection` 13.97 / 14.19 (−88 %); Execute `SelectById` 76.1 / 74.8 (+7.5 / +5.6 %), `SelectJoinWhere` 1372.2 / 1372.9 (+3.5 %), `SelectTreeAggregate` 72.5 / 70.4 (+9.9 / +6.7 %), `UpdateByCondition` 17.7 / 17.9 (+5.2 / +6.0 %), `LinqProjection` 51.2 / 48.3 (−77 / −78 %). Against the Phase 7 gate 18 of the 20 numbers are higher (Build −0.7 … +5.8 %, Execute +1.0 … +10.9 %), with the same allocations in every benchmark (`Build_SelectById` 132.1 KB, one run 141.0 KB, as the spread between runs). To separate the code from the machine, the Phase 7 gate commit `777b0db` (a worktree) and this commit were run back to back, all benchmarks: HEAD against Phase 7 Build −3.1, −0.7, +2.3, +2.4, −0.8 %, Execute −0.1, −0.5, −0.9, −3.6, −3.1 % (`phase8-gate/ab-phase7.log`, `ab-head.log`); the Phase 7 code itself now measures `Build_UpdateByCondition` 1.915 µs against its 1.874 at its gate. So no cost of this phase; the shift is of the machine. **Coverage and Sonar** (project `EF`): the first analysis (`8d2f616`) failed the quality gate on one new INFO issue, SYSLIB1045 in `QueryAsSourceTests` (a branch test of step 1): a generated regex now (`9a9197e`). Second analysis, with its full tier (`Gehtsoft.EF.Test` 5534 passed, 15 skipped; `Sql.Test` 244 passed): quality gate **OK**, 0 new issues, new code coverage 90.7 %. Of the library lines changed in this phase one is not covered: the fallback of `QueryBuilderEntity.Reference` that finds a result column of a query source by name when the column object is not the one of its `Table` (`QueryWithWhereBuilder.cs:53`). **Design §11.3 amended** (decision 5 b): the text of `QueryTableDescriptor` goes, the descriptor stays as the list of the result columns. **For NG — what Phase 9 removes:** the members of design §11.3 as amended; the tests of the allow-list go with them (`D`) or move in Phase 9 step 1 (`D9`) and step 3 (`R9`); the `kept` rows stay. Two points in existing tests that are not a deletion: (a) the rows `D` of step 2, the `GetAlias` set-up of the mock in the constructor of `SqlDb/SqlQueryBuilder/ConditionBuilder.cs` (class `Condition`): its tests (`Property`, `PropertyWithEntity`, `WrapLeft`, …) stay, so in Phase 9 the set-up is rewritten (a provider that gives a column as a node), a change of an existing test file; (b) `QueryTableDescriptor` is outside the counter and the tagged build (decision 5 b): the existing tests read only names and types of its columns, which stay, except `Select.HierachicalSelectCore_IdOnly` / `_Complete`, which also assert `PrepareQueryCalled` (taking the descriptor prepares the query, which the text needed): Phase 9 either keeps that preparation or changes those two assertions. The `D` rows of the branch (the mocks of step 6, the old forms of `QueryAsSourceTests`, its MySQL / MariaDB throw on taking the descriptor) go with Phase 9 without permission. **Gate approved by NG 2026-12-20** ("я утверждаю gate фаза 8 и пошли к фазе 9"), with the list of what Phase 9 removes; points (a) and (b) go to the Phase 9 plan as decisions for NG. |
