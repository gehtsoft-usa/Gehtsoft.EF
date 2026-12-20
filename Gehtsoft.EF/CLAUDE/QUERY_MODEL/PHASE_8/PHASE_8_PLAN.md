# Phase 8 — Tests moved to the expression API (by permission) (plan)

*Drafted 2026-12-19. Status: **draft, for NG's approval**. Part of `../PLAN.md` (approved, Gate 1).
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
- the tests that cannot move before Phase 9 (they depend on the placeholder text of `QueryNames`, which Phase 9 step 1
  removes) are listed and approved to move in that step.

The acceptance of `../PLAN.md`: a search of the test projects for the removed members finds only the tests approved for
deletion (and, per decision 6, those approved to move with Phase 9 step 1).

## 2. Scope

### 2.1 The inventory

Made by compiling the test projects against a scratch copy of the library in which every member of §11.3 carried
`[Obsolete("P9:<member>")]` (CS0618 / CS0612 / CS0672, `#pragma` suppressions removed), then cross-checked by a text
search per member. The search found what the compiler cannot see: the `Raw` extension
(`EntityQueryConditionBuilder.cs:692`, not tagged), the `GetAlias` set-ups of `Moq` (an expression tree, no warning)
and the `Raw` of `Mongo` (`MongoQueryTests`, a different class, not removed). The tags were never committed; the
committed measure is the count test of §6.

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
branch tests existed and without the renderers of the dialect, which design §9.5 added to the removed list later.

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
| `Entities[n].Alias` inside an assertion on the parsed text | the alias of the n-th table of the parsed statement (`select.Table(n).TableAlias()`, as `Select.cs` already does) | yes (test side) |
| `@n` of `StringAssertionsExtension` | the generator's name of the n-th source (internal) | **no** (decision 2) |
| `GeometryFunction` / `GeometryPredicate` / `GeometryColumnDDL` / `JsonExtract` / `FormatValue` as renderers under test | the generator (internal; `Generator.ExpressionText(node)`, the DDL generator) | yes (internal) |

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

- `RemovedApiTestUseCountTest` (branch, `QueryModel/`): counts by regular expression, per member of §11.3, the lines
  of the test projects (`Gehtsoft.EF.Test`, `Gehtsoft.EF.Db.SqlDb.Sql.Test`, `Gehtsoft.EF.Benchmark`) that use it,
  outside the count tests themselves and the approved-deletion / Phase-9-step-1 lists, which it reads from an
  allow-list in the test. Calibrated against the inventory of §2.1 (the numbers it shows at step 0 are recorded).
- Corpus baseline: one recorded run of the database tests of rule 3 (the tool's `EF_RECORD_*` set-up of Phase 0), kept
  in `TestResults/query-model/phase8/` for the comparison at the gate.

### Step 1 — Library additions (decision 5)

The public replacements of §2.2 marked **no**, as NG decides them, each with new tests (text on the dummy dialects,
rows on the six connections where it runs a statement).

### Step 2 — Shared helpers

`StringAssertionsExtension` (`@n`, 77 callers in `LinqUnit` and `LinqExtension`), the `GetAlias` set-up of the mock
in `SqlDb/SqlQueryBuilder/ConditionBuilder.cs`, `DummyDbSpecifics` (overrides of `GeometryFunction` /
`GeometryPredicate`). One change of a helper moves every caller; the callers are listed in §5 and not edited.

### Step 3 — SQL builder tests

`SqlDb/SqlQueryBuilder/Select.cs`, `SqlDb/SqlQueryBuilder/ConditionBuilder.cs`, `UpdateQueries.cs`, `CreateIndex.cs`,
`SqlDb/AdvancedSelectTest.cs`, `SqlDb/BasicQueryTests.cs`, `SqlDb/Query/SqlInjectPolicy.cs`, `Legacy/SqlInjectionTests.cs`
(§5.1–5.3).

### Step 4 — Entity, LINQ, OData tests

`Entity/Query/ConditionBuilder.cs`, `SelectQueries.cs`, `QueryiesOnDb_*`, `Entity/OData/ModelBuilder.cs`,
`Entity/Linq/LinqUnit.cs`, `LinqExtension.cs` (§5.4–5.6).

### Step 5 — Renderer tests and the rest

`Geo/*`, `LanguageSpecificsTypeTests`, `SqlDbConnectionTest`, `InstanceLock/SqlFunctionNowTest`,
`Catalog/Controller/CatalogEntityControllerTest`, `Legacy/CreateAndDropTests` (§5.7–5.8).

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
- **P6 — a renderer under test** → the same expected text through the generator (`Generator.ExpressionText(node)`
  over the internal node, the DDL generator) — decision 3.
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
| `Argument_Property_ByPath`, `_ByReference`, `_ByType`, `_ByTypeAndOccurrence`, `Argument_Parameter`, `Argument_ParameterGroup`, `Argument_Value`, `Argument_ValueNull`, `Argument_Values`, `Function_Count_At_Left`, `Function_Count_At_Right` | P1 (the alias of the table in the parsed `DEBUG` statement) |
| `UnaryPrefixOperator_Extension1`, `_Extension3`, `BinaryGroupOperator_Extension1`, `_Extension2` | `Raw("TRUE"/"FALSE")` filler → P3 |
| Theories `LogOp_First_Ignored` (13 rows) and `LogOp_Second_Handled` (13 rows) through 26 helpers `LogOp_First_Ignored_*`, `LogOp_Second_Ignored_*` | `Raw("TRUE")` / `Raw("FALSE")` → P3; the expected operators and `NOT` stay |

### 5.5 Other entity query tests

| Test | Proposal |
|---|---|
| `SelectQueries.Resultset_AggregateFunction_Expression` (theory) | `AddExpressionToResultset($"{fn}({e.Alias}.{col})")` → `AddToResultset(SqlExpressions.Aggregate(fn, column of e), typeof(double), "my")`; the theory's `expectedFunction` string becomes an `AggFn` argument; P1 for the assertion |
| `SelectQueries.Resultset_Auto`, `_Auto_Filter_Ordinary`, `_Auto_Filter_FK` | P1 |
| `SelectQueries.Execute_ReadManually` | **D9** (`QueryNameResolver`) |
| `QueryiesOnDb_AdvancedSelect.Resultset_Function` | P4 |
| `QueryiesOnDb_Infrastructure.TestFunctionInsert` (helper of the 20 `Functions_*` theories: `Abs`, `AbsReal`, `Round1–3`, `Trim`, `Left`, `TrimLeft/Right`, `Upper`, `Lower`, `ToString`, `ToInt`, `ToDouble`, `Year`, `Hour`, `Minute`, `Second`, `Month`, `Day`), `Functions_Concat`, `Functions_Length` | P4: the helper takes `SqlFunctionId` and the extra arguments as nodes; the theories are unchanged (the helper's signature is internal to the file) |
| `QueryiesOnDb_Infrastructure.SqliteDate_StoreDateMode` | `GetReference(...).Alias` in `AddExpressionToResultset` → `AddToResultset(r.Expression, …)` |
| `QueryiesOnDb_UpdateAndBasicSelect.InsertSelect_Autoincrement`, `_NoAutoincrement` | P4 |
| `QueryiesOnDb_UpdateAndBasicSelect.Update_Multiple_ByExpression` | `AddUpdateColumnByExpression(name, GetSqlFunction(Concat, alias, prefix+"n"))` → `AddUpdateColumn(name, SqlExpressions.Function(Concat, r.Expression, SqlExpressions.Parameter("n", DbType.String)))`; the bind and the rows stay |
| `Entity/OData/ModelBuilder.Query_Filter_CmpOp`, `_LogOp`, `_Not`, `_Like_ConstantParameter`, `_Like_FieldParameter`, `_SingleArgumentFunction`, `_MathOp` | P1 (`(builder as QueryWithWhereBuilder).Entities[0].Alias` → the alias of the first table of the parsed statement) |

### 5.6 LINQ tests

| Test | Proposal |
|---|---|
| `LinqUnit.Field_OneEntityQuery`, `Field_DictionaryOfMainEntity`, `Field_ConnectedEntity`, `Field_SecondOccurrenceOfEntity`, `_2` | `Text(r).Should().Be(query.GetReference(…).Alias)` → `r.Node.Should().Be(query.GetReference(…).Expression)` (equality of nodes; Phase 6 decision 2 put the rewrite of `LinqUnit` onto nodes on this list) |
| `LinqUnit` (66 `MatchPattern(query, "@1…")`), `LinqExtension` (11) | Unchanged: the helper of decision 2 |
| `LinqExtension.Resultset1`, `Resultset2`, `Resultset3` | `ResultColumn(0).Expression` (text) → the generator's text of the item's node (`Generator.ExpressionText(item.Node)`, internal); the same `MatchPattern` |

### 5.7 Renderer tests (decision 3)

| Test | Uses | Proposal |
|---|---|---|
| `Geo/DataSelecting/GeometryRenderTest` (10 tests: `SupportsGeometryQuery_FalseOnUnsupportedDialect_AndRenderersThrow`, `Postgres_Functions`, `Postgres_Predicates`, `MysqlFamily_Functions_And_PortableDWithin`, `Mssql_Functions`, `Mssql_Predicates_NormalizedToBit`, `Oracle_Functions_WithDefaultAndExplicitTolerance`, `Oracle_IsEmpty_IsUnsupported`, `Oracle_Predicates_RelateMasks`, `Oracle_Crosses_IsUnsupported`) | `GeometryFunction` 38, `GeometryPredicate` 30 | P6: `specifics.GeometryFunction(new GeoFunctionRequest(…))` → `Generator.ExpressionText(new SqlGeoFunction(…))` (internal); the expected strings unchanged (`"ST_Intersects(t.shape, @g)"` …) |
| `Geo/TableManagement/GeometryDdlGenerationTest`: 7 column tests | `GeometryColumnDDL` | P6: the DDL generator's column text |
| `GeometryDdlGenerationTest.Mssql_SpatialIndex_UsesGeometryGridAndBoundingBox`, `_WithoutBoundingBox_Throws` | `MssqlTableDdlBuilder` (the shim of Phase 3 decision 1) | P6: the MSSQL DDL generator's output (the alternative of Phase 3 decision 1); the shim goes in Phase 9 |
| `SqlDb/LanguageSpecificsTypeTests.Sqlite_JsonExtract_ValidPath`, `_UnsafePath_Throws` | `JsonExtract` | P6: the generator over a JSON path node; the unsafe path still throws |
| `SqlDb/SqlDbConnectionTest.LanguageSpecific_FormatValue` | `FormatValue` | P6 if the formatting moves into the generator (Phase 9 step 3); otherwise unchanged (internal) |
| `Utils/DummyDb/DummyDbSpecifics` (overrides of `GeometryFunction` / `GeometryPredicate`) | override | Step 2: the dummy dialect's generator renders the OGC grammar (the override moves from the specifics to the dummy's generator) |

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
| `SqlDb/QueryNamesTest` (3), `SqlDb/QueryBuilder/RawSqlQueryBuilderTest` (1), `SqlDb/Query/Parameters.CopyParams` (1) | **D** |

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

1. `RemovedApiTestUseCountTest` (step 0): uses of the members of §11.3 in the test projects outside the allow-list
   (the D and D9 tests NG approves) → **0**. At drafting: existing 407 uses in 30 files (`Raw` including the untagged
   extension, found by the search), branch 68 in 24 files; a use is a member on a line.
2. The allow-list itself: only tests approved as D or D9; its size reported at the gate.
3. Corpus of the database tests moved (rule 3): 100 % same or equivalent by the tool.
4. A scratch build with the `[Obsolete("P9:…")]` tags at the gate: warnings only in the allow-listed tests (the
   cross-check of item 1; not committed).

## 7. Acceptance

- `../PLAN.md` Phase 8: a search of the test projects for the removed members finds only the tests NG approved for
  deletion (D) and, by decision 6, to move with Phase 9 step 1 (D9).
- Every moved test passes on the branch with the string API present; the full tier twice: EF.Test, Sql.Test, schema
  snapshot.
- The numbers of §6. The additions of step 1 with their new tests green on the six connections.
- NG approves the gate and the list of what Phase 9 removes.

## 8. Decisions for NG

1. **Table aliases in assertions (P1: most of the 88 existing uses of `QueryBuilderEntity.Alias`).** *Recommendation:* read the alias from the parsed statement
   (`select.Table(n).TableAlias()`), the form `Select.cs` already uses; the assertion keeps its meaning (the field
   belongs to the n-th table) and stops depending on how the library names sources. *Alternative:* fix the generator's
   aliases (`t0`, `t1` …) and assert them literally — simpler tests, but every test then pins the naming of Phase 9.
2. **The `@n` of `StringAssertionsExtension` (77 callers in `LinqUnit`, `LinqExtension`).** The fragments are not
   whole statements, so P1 does not apply. *Recommendation:* change the helper only: `@n` → the generator's name of the
   n-th source of the query (an internal accessor, visible to the tests; it returns today's alias now, and Phase 9
   keeps it equal to what the generator writes). No caller changes. *Alternative:* rewrite the 77 assertions to
   equality of nodes (`r.Node.Should().Be(SqlExpressions.Concat(ref1.Expression, ref2.Expression))`) — stronger, but
   77 rewritten assertions.
3. **Renderer tests (§5.7, 82 uses).** The renderers of §9.5 are absorbed into the generators in Phase 9 step 3.
   *Recommendation:* P6 now — the same expected strings through `Generator.ExpressionText` over the internal nodes and
   the DDL generator; the tests then survive step 3 unchanged. *Alternative:* keep them on the renderers, which Phase 9
   keeps as internal members of the generators — less work now, a second move in Phase 9.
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
      then removes only its text. *Alternative:* remove `QueryTableDescriptor` and add `UnionQueryBuilder.AddOrderBy(string resultColumn)`.
6. **Tests tied to the placeholder text (D9).** `SelectQueries.Execute_ReadManually` (it resolves the placeholders
   with `QueryNameResolver`, a change approved earlier in this branch) and six branch tests cannot move while
   `QueryNames` exists. *Recommendation:* they move in Phase 9 step 1, with the generator's aliases: the resolver line
   goes and the test reads `ResultColumn(i).Alias` directly. Approval of that change now.
7. **`[Obsolete]` compat classes that take or produce text** (`AddWhereFilter`, `AddHaving(…, string parameterName)` …).
   No existing test uses them (the branch `ExpressionApiTests` uses `AddHaving` twice). *Recommendation:* delete in
   Phase 9 with the string API; the two branch uses move to `Having`.

## 9. Risks

- **A moved test that passes for the wrong reason.** A filler operand replaced by a comparison may change what the
  parser of the tests sees (`TRUE` vs `1 = 1`); rule 2 keeps the assertions and §5 lists where an assertion reads the
  comparison instead of the literal.
- **P1 on a table used twice**: the n-th table of `FROM` must be the same occurrence the old alias named; the tests of
  §5.1 with `TableUsedTwice` / `TwoSameTables` are checked against the old alias while both exist.
- **The helper of decision 2** must give exactly the name the generator writes for a fragment rendered alone; a test
  of the helper (new file) pins it for the sources of `LinqUnit`.
- **The renderer tests through the generator** (decision 3) need nodes for every request the renderer tests use
  (tolerance, SRID, masks); a request with no node shape stays on the renderer and is reported.
- **Library additions late in the branch** (decision 5) are public API: they follow design §11.2 and get docs in
  Phase 9 step 5.

## 10. Outcome

| Step | Commit | Result |
|---|---|---|
| 0 | | |
| 1 | | |
| 2 | | |
| 3 | | |
| 4 | | |
| 5 | | |
| 6 | | |
| 7 (gate) | | |
