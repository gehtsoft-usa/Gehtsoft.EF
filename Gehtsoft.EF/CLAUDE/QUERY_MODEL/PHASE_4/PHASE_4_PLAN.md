# Phase 4 — Entity layer: references, values, result binding (plan)

*Drafted 2026-12-18. Status: **approved by NG 2026-12-18, with the recommendations of §8; the five tests of §5
approved for change. Gate accepted by NG 2026-12-19.** Part of `../PLAN.md` (approved, Gate 1). Phase 3 gate
accepted by NG 2026-12-18 ("Понятно, продолжай"); the two hand-doubled quotes of `OracleDbLanguageSpecifics` stay as they
are (no permission to change `SqlDbConnectionTest` was given). Values without a name before compile (decision 1):
chosen by NG 2026-12-18. The rules of `../PLAN.md` §1 apply;
in particular §1.2: existing tests are not changed without NG's explicit permission; new tests go into new files.*

## 1. Goal

Entity queries build **expressions and statements** of the model directly, instead of text for the low-level builders:

- a property path becomes a column reference of the entity's source;
- a compared value becomes a `SqlValue` node that carries its value; the generator names it at compile;
- a subquery (entity or builder) is embedded as a statement and compiled together with the outer query;
- an entity query executes the `CompiledCommand` (text, bound values, result columns), not only its text;
- rows are read through the result-column objects, not through registries keyed by position.

Then, from Phase 2: the public expression API (`SqlExpr` opaque, factory `SqlExpressions`), and the two behaviour
changes of `../PLAN.md` §1.3 that were waiting for live subqueries: an out-of-scope reference throws, and a query
changed after it was compiled throws.

Text stays transitional (placeholders `{__ef_entityN}`, resolved by `SqlDbQuery`) until Phase 9.

## 2. Scope

**In:**

- `EntityQueryConditionBuilder` / `SingleEntityQueryConditionBuilder`, `EntityConditionBuilder`,
  `EntityQueryWithWhereBuilder` (path index), `ConditionEntityQueryBase` (`GetReference`, `InQueryName`),
  `JsonPropertyConditionBuilder`, `GeoPropertyConditionBuilder`;
- `SelectEntityQueryBuilderBase`, `SelectEntityQueryBuilder` (`CreateBinder`), `SelectEntityTreeQueryBuilder`,
  `SelectEntityCountQueryBuilder`, the modify builders of `EntityQueryBuilder/ModifyEntityQuery.cs`;
- `EntityQuery`, `SelectEntitiesQueryBase`, `SelectEntitiesQuery`, `SelectEntitiesCountQuery`,
  `SelectEntitiesTreeQuery`, `InsertEntityQuery` / `InsertSelectEntityQuery`, `UpdateEntityQuery`,
  `DeleteEntityQuery`;
- `SelectQueryResultBinder` (binding by result-column object), `SqlDbQuery` (executing a compiled command);
- live subqueries also at the low level: `ConditionBuilder.Query(builder)`, `SelectQueryBuilder.AddToResultset(builder)`,
  `UpdateQueryBuilder.AddUpdateColumnSubquery`, the view body of `CreateViewBuilder` (Phase 3 decision 2), the select of
  `InsertSelectQueryBuilder`; with them the MSSQL `WITH` hoisting and the MySQL 8 wrap become structural (Phase 2
  step 5 left both as text operations);
- the public expression API (Phase 2 step 8; the factory name `SqlExpressions` was approved with Phase 2 decision 1);
- the behaviour changes of §2.1.

**Out:**

- **Dynamic properties** (Phase 5): `DynamicPropertyConditionBuilder`, `DynamicPropertyProjection`,
  `DynamicPropertiesSaver`, `MultiDeleteEntityQuery`, `MultiUpdateEntityQuery`. They keep working on the string API and
  `CopyParametersFrom`; they are excluded from this phase's count (§6). Exception: the owner condition of multi-delete
  and multi-update is referenced, not copied as text, from step 4 on (see step 4).
- **LINQ** (Phase 6): `Linq/` keeps its text path (`Where.Add(string)`, `Raw`, `AddExpressionToResultset`,
  `CopyParametersFrom`, `{__ef_leqN}` names, `TryGetJsonColumn` / `TryGetDynamicPropertyColumn`). Whatever it calls
  keeps working. Boolean normalisation stays off (`NormalizeBooleans = false`) until LINQ stops doing it itself.
- **OData, SQL parser, FTS, instance lock, generic accessor** (Phase 7). They reach entity queries and builders through
  the public API, which keeps working.
- **The public string API** (`Raw`, `Add(LogOp, string…)`, `AddExpressionToResultset(string…)`, `AddOrderByExpr`,
  `AddGroupByExpr`, `PropertyName`, `GetAlias`, `InQueryName.Alias`, the string-returning `Parameter` / `Query`
  helpers, `WhereParamPrefix`, …) stays public and working until Phase 9; only the library's own uses go (§6).
- **The schema controllers** stay on the DDL builders (Phase 3 decision 4 put them "in Phase 4 or 9"). The DDL text is
  already the generator's and DDL has no values, so moving them gives nothing here: *proposed for Phase 9*
  (decision 4).
- **`GeneratedKey` and statement kind from `CompiledCommand`** (`IsInsert` text sniffing, the generated-key style read
  from the specifics by `UpdateQueryToTypeBinder`): *proposed for Phase 9*, together with the removal of the
  placeholder resolution in `SqlDbQuery` (decision 4).

### 2.1 Behaviour changes in this phase

Each is its own step (§4), with new tests committed first:

1. **An out-of-scope reference throws** (`../PLAN.md` §1.3; step 7). Today it reaches the server as an unknown alias.
   The check sees model references only; a reference pasted as text (`InQueryName.Alias` inside `Raw`) is invisible to
   it until Phase 9.
2. **A query changed after it was compiled throws** (`../PLAN.md` §1.3; step 8). Today the change is silently lost.
   Where exactly it throws: decision 3.
3. **INSERT … SELECT of entities gets the select's condition and its values** (steps 3–4). Today
   `GetInsertSelectEntityQuery` takes `selectQuery.SelectBuilder` without preparing the select: the select's last
   (pending) condition never reaches the builder, so every row is copied; the values of earlier conditions are bound
   on the select's own `SqlDbQuery`, not on the insert query, so the command fails (MSSQL, PostgreSQL, Oracle, SQLite)
   or copies nothing (MySQL, MariaDB). Confirmed in step 0 by `InsertSelectValuesTest` on all six connections. With
   the select embedded as a statement (the pending condition flushed) and values in the nodes it works (decision 5).

4. **`ReadOneDynamic` reads each column as its own type** (step 5; accepted by NG 2026-12-18 as a fix). Before, the
   types were looked up by ordinal in a list that the columns of the entity of `SelectEntitiesQuery` and the columns
   added without a type did not enter; such a select read its extra columns with the types of other columns, or raw.
   `ResultColumnBindingDbTests` shows it on all six connections.

**Not changed:** the rows of any query (except item 4); the names visible in `ReadOneDynamic` and `Field(name)` (`../PLAN.md` §4,
item 2); the parameter names the caller gives (`Parameter("p1")`, the property-named parameters of the modify
queries); the transitional aliases (`QueryBuilderEntity.Alias`, `InQueryName.Alias`, `Where.ToString()`), which tests
compare.

**Constraints from existing tests** (they may not change, §1.2):

- `Entity/Query/ConditionBuilder.cs` (35 tests) parses `"DEBUG " + query.Where.ToString()` **before** the query is
  compiled and compares field aliases with `Entities[0].Alias`: `Where.ToString()` keeps rendering the whole condition,
  subqueries included, with transitional aliases.
- `Entity/Query/SelectQueries.cs`, `UpdateQueries.cs`, `DynamicPropertiesProjectionSqlTest` parse
  `query.Builder.Query`; `SelectQueries` feeds `"{e.Alias}.col"` text and reads `ResultColumn(i).Alias`.
- `Entity/Linq/LinqExtension.cs` and `SelectCompiler.cs` pin parentheses literally through entity `Where` and `On`:
  `WHERE (@2.name = @1.stringvalue)`, `ON (@2.reference = @1.id)`, and an auto-join **without** them,
  `ON @2.id = @1.reference`. Step 0 adds text tests for these shapes before the condition stops being one `GetOp` text.
- The geo SQL tests check fragments of entity text (`.shape, ST_GeomFromWKB(`, `<= 100)`, `.shape) > @`,
  `.shape) AS area`, `shape=ST_GeomFromWKB(@shape, 4326)`); `GeometryEntityColumnResolutionTest` casts to the internal
  `EntityQueryWithWhereBuilder`.
- `UpdateQueries.cs` pins the parameter names `@id`, `@f1`, … of the modify queries and `p1` of a caller parameter.
- `PagingAndUnionFacadeTests` reads a builder's `Limit` after `PrepareQuery` (a read, not a change; decision 3).

## 3. Rules

1. **One home for a value.** A value given to an entity condition (`Value`, `Values`, `Eq(object)`, the JSON and geo
   operands) is a `SqlValue` in the expression and nowhere else: no `NextParam`, no `BindParam` when the condition is
   built. At `PrepareQuery` the compiled command's value parameters are bound on the executing `SqlDbQuery`; a name the
   caller bound himself (`Parameter("p")` + `BindParam`) is the caller's.
2. **Embedding is by statement.** A subquery is the inner query's statement, built when it is embedded, so it means
   what today's text snapshot means (a later change of the inner builder is not seen; step 8 makes such a change throw).
   Its values travel inside it; `CopyParametersFrom` is not needed.
3. **Transitional names stay stable** (Phase 2 rule 1): an embedded statement keeps its sources, so caller text that
   names them (`InQueryName.Alias`, `GetAlias`) still matches.
4. **No new text.** Library code of this phase builds nodes; the transitional node is reached only from the public
   string API that forwards caller text (counted, §6).
5. **Same text for the same model**, and the facade compile options otherwise unchanged (transitional naming,
   `BuilderLayout`, `NormalizeBooleans = false`). Entity compiles turn `TextOnly` off, so result columns are
   described; that cost is measured at the step that does it (step 1), not only at the gate.

## 4. Steps

Each step is a commit (or a few), green on the full tier.

### Step 0 — Safety net and measures

- New text tests (standard and per dialect) for the shapes listed in §2 "constraints": parentheses of entity WHERE and
  ON, the auto-join ON without them, function wraps, `IN` lists, `EXISTS` / `IN` subqueries, JSON and geo condition
  sides, correlated subqueries through `GetReference`.
- A new test of INSERT … SELECT of entities with a `Value(…)` condition on the select, run on every connection
  (expected to show §2.1 item 3; skipped with the reason until step 3).
- The new count test (§6) with today's numbers.
- Benchmark reference: the Phase 3 gate run.

### Step 1 — Entity queries execute the compiled command

- `EntityQuery.PrepareQuery` compiles the builder with the entity compile options (`TextOnly` off), sets the text and
  `SqlDbQuery.Compiled`, and binds the value parameters (rule 1). Nothing produces values yet, so the text and the
  bindings are today's.
- The internal `SqlDbConnection.GetQuery(CompiledCommand)` path and `SqlDbQuery.Compiled` become the entity path.
- Benchmark after this step (rule 5).

### Step 2 — References and conditions as expressions

- The path index (`EntityQueryWithWhereBuilder`) resolves a path to `(column, QueryBuilderEntity)`; the condition sides
  become `SqlColumnRef`; `InQueryName` carries the reference node (its `Alias` stays, rendered from it).
- `SingleEntityQueryConditionBuilder` holds expressions: comparisons, `IN`, `IS [NOT] NULL`, `[NOT] EXISTS`, `LIKE`
  become `SqlBinary` / `SqlIn` / `SqlIsNull` / `SqlExists`; function wraps (`Upper`, `Round`, `Left`, aggregates, …)
  become `SqlCall` / `SqlAggregate`; JSON sides `SqlJsonValue`; geo predicates and scalars `SqlGeoPredicate` /
  `SqlGeoFunction` (`../PLAN.md` Phase 4 step 4 is folded in here).
- ON clauses of `AddEntity` from references; `CreateBinder`, `AddOrderBy`, `AddGroupBy`, the aggregate and count
  resultset items by path from column references.
- The caller's own text (`Raw`, `Add(LogOp, string)`, `AddExpressionToResultset(string…)`, …) stays transitional text.

### Step 3 — Values

- Compared values become `SqlValue` (rule 1); the JSON encoding of a compared value is a tag on the `SqlValue`
  (`../DESIGN.md` §7.2), applied when the parameter is emitted. Geo WKB operands too.
- `NextParam` and `WhereParamPrefix` are no longer used by the entity layer outside Phase 5 code; `ParameterName` /
  `ParameterNames` return `null` for an auto value (they stay public until Phase 9; nothing in the library reads them).
- INSERT … SELECT gets the select's values (§2.1 item 3); the step 0 test loses its skip.
- The tests of §5 are changed in this step, as approved.

### Step 4 — Live subqueries

- Entity: `.Query(SelectEntitiesQueryBase)`, `.Query(builder)`, `In` / `Exists` / `NotExists` extensions,
  `AddToResultset(SelectEntitiesQueryBase, …)`, `GeoPredicateOf(subquery)` embed the statement (rule 2).
  Exception until Phase 5: an inner entity query with a dynamic-property condition still has parameters bound on its
  own `SqlDbQuery` by name (Phase 5 code binds them eagerly), so embedding it still copies those bound parameters,
  and only those; the copy moves from the call sites into the one embedding routine. A new test covers an entity
  subquery with a dynamic-property condition.
- Low level: `ConditionBuilder.Query(builder)`, `AddToResultset(builder)`, `AddUpdateColumnSubquery`, the view body
  and the insert-select source embed the statement. MSSQL: the hierarchy's `WITH` is hoisted by the generator from the
  nested statement (the prefix / body text split of `CompiledCommand` and `ITransitionalPrefixTarget` go). MySQL 8:
  the SET-subquery wrap becomes a rewrite on the statement.
- The string-returning helpers (`Query(builder)` returning text) keep returning text.
- Multi-delete and multi-update reference the owner condition instead of copying its text (moved here from Phase 5
  step 4, agreed with NG 2026-12-18). `UPDATE` and `DELETE` builders give a condition a column reference to their
  target (rendered qualified by the table name, as before); the select of matched ids takes the target's source as its
  own `FROM` and the owner condition as its `WHERE`, the same nodes: no copy, so a value is one node and each command
  names and binds it when it compiles. Only text leaves (a caller's `Raw`) still get the owner qualifier realigned, by
  a walk over the leaves. `ConditionReferencesProps` becomes a walk of the tree. `SqlValue.TransitionalName`,
  `ConditionBuilder.Values` and the `BindValues` calls of step 3 go. The plans themselves (`EntityOperationPlan`)
  stay in Phase 5.

### Step 5 — Result binding by result-column objects

- `SelectQueryResultBinder` rules hold the `SqlResultColumn`; the ordinal comes from the compiled command.
  `IgnoreOnDynamic` hides by column object.
- The registries of `SelectEntitiesQueryBase` (`RegisterJsonColumn`, the dynamic-property column list,
  `mResultsetTypes`) become decoders and types on the result columns (`../DESIGN.md` §7.2). `TryGetJsonColumn` /
  `TryGetDynamicPropertyColumn` stay as internal adapters over the result columns for LINQ (Phase 6).
- `ReadOneDynamic` names from the compiled result columns, by the same rule as today (§2).

### Step 6 — Public expression API

As Phase 2 step 8 describes: public opaque `SqlExpr` (`private protected` constructor, internal members), the static
factory `SqlExpressions` (values, parameters, numbers, comparisons, AND / OR / NOT, functions, aggregates, CASE),
column references from the builders that own the sources (`builder.Column(column[, entity])`,
`query.GetReference(…)` returning an `SqlExpr`), and the overloads of `../DESIGN.md` §11.2 next to the string ones,
`.Query(statement)` and `.Value(object, DbType)` on the low-level condition builder included. XML documentation by the
docgen rules (the docgen skill is loaded first). New tests only.

### Step 7 — Behaviour change: an out-of-scope reference throws

First a full-tier run with the diagnostic recorded (every `CompiledCommand.Diagnostics` entry logged with the test
name), the census written into §9. Then the throw, and negative tests (a reference to a source of another query; a
correlated reference used outside its subquery).

### Step 8 — Behaviour change: a query changed after compile throws

First a full-tier run with the would-be throws recorded (the scan in the census reached no such test or library call,
but it is heuristic: fluent chains split over lines escape it). Not a change: `BindParam`, the `Root` setter of the tree
query, the flush of the pending condition in `PrepareQuery`, a compile of the same builder again without a change
(`MultiDeleteEntityQuery`, `MultiUpdateEntityQuery`). Then the throw where decision 3 puts it, and new tests.

### Step 9 — Gate

- Full tier twice; corpus diff against the Phase 3 gate corpus. Expected classes: parameter names of entity values
  (`{__ef_autoN}_k` → generator names), parentheses that the generator now owns inside entity conditions (any
  difference listed shape by shape), MSSQL `WITH` hoisting text, MySQL 8 wrap text, the matched-ids select of
  multi-delete / multi-update (the owner table aliased by its own name instead of `entityN`; in the props delete a
  nested statement). Any other difference blocks the gate.
- Schema snapshot compare.
- Benchmark: Build and Execute within 10 % of the baseline.
- Coverage and Sonar (quality gate on new code).
- The count of §6.

## 5. Existing tests to change (needs NG's explicit approval, test by test)

They read the value of an auto parameter by the name it had before compile; after step 3 an auto value has no name
before compile (decision 1, chosen by NG).

| Test | Today | Proposed | Still covered by |
|---|---|---|---|
| `Entity/Query/ConditionBuilder.cs` `Argument_Value` | parses `Where.ToString()`, reads the parameter name, `GetParamValue(name)` | the structure check on `Where.ToString()` unchanged; then `PrepareQuery()`, the parameter name from the parsed `query.Builder.Query`, `GetParamValue(name)` | — (the same test) |
| `… Argument_ValueNull` | the same, value `null` | the same change | — |
| `… Argument_Values` | the same, three values of `IN` | the same change | — |
| `… BinaryOperator_Extension2` (theory) | the same, one value per operator | the same change | — |
| `Legacy/EntityTests.cs` `TestEntitiesNoHierarchical`, lines 480–490 | `…Neq(good2.ID).ParameterName`, read, `BindParam(param, good3)`, read again | `…Neq().Parameter("good")`, `BindParam("good", good2.ID)`, read, `BindParam("good", good3)`, read again | the rest of the test unchanged |

No other existing test is expected to change. An existing test that turns red is reported to NG with the reason before
anything is done about it (§1.2).

## 6. Measure of the phase

`TransitionalNodeCountTest` counts constructor calls of the transitional node and reads 1 in `Gehtsoft.EF.Db.SqlDb`
until Phase 9 (Phase 2 outcome), so it cannot measure this phase. A new test (new file) counts, per file, the calls of
the low-level string API (`GetAlias`, `Raw`, `Add(LogOp, …string…)`, `AddExpressionToResultset`, `AddOrderByExpr`,
`AddGroupByExpr`, `PropertyName`, `ParameterName`, `ParameterList`, `Parameter(`, `Parameters(`,
`AddUpdateColumnExpression`, `AddUpdateColumnByExpression`, `CopyParametersFrom`, `NextParam`, `WhereParamPrefix`) and
of `Replace` / `Substring` / `IndexOf` / `StartsWith` on SQL text in `EntityQueries/`, excluding:

- `Linq/` (Phase 6);
- the Phase 5 files: `DynamicPropertyConditionBuilder.cs`, `DynamicPropertyProjection.cs`, `DynamicPropertiesSaver.cs`,
  `MultiDeleteEntityQuery.cs`, `MultiUpdateEntityQuery.cs`;
- the public members that forward the caller's text, listed by name in the test (entity `Raw`, `Add(LogOp, string…)`,
  `AddExpressionToResultset(string…)`, `AddOrderByExpr`, `AddGroupByExpr`, `AddUpdateColumnByExpression`, the
  string-returning helpers, `ConditionEntityQueryBaseBackwardCompatibility.cs`).

Step 0 records today's number; the gate requires 0. This replaces `../PLAN.md`'s "transitional-node count of
`EntityQueries` outside `Linq/` is 0" (decision 2).

## 7. Acceptance

- All existing tests pass; no existing test file changed except the tests of §5 that NG approved.
- Corpus: only the classes of step 9. Schema snapshot identical.
- The count of §6 is 0. No `CopyParametersFrom`, `NextParam` or `WhereParamPrefix` in the entity layer outside the
  exclusions of §6; no index-keyed registry in `SelectEntitiesQueryBase` (adapters for LINQ excepted).
- Benchmark, coverage and Sonar as in step 9. NG approves the gate.

## 8. Decisions for NG

1. **Values have no name before compile** — *chosen by NG, 2026-12-18*. The tests of §5 change in step 3; the list
   needs approval test by test. (The other way was to keep `NextParam` names and eager binding until Phase 9, with no
   test change, at the cost of a value living in two places.)
2. **The measure of the phase** (§6) instead of `../PLAN.md`'s transitional-node count. *Recommendation:* yes; the
   literal count cannot reach 0 while the public string API forwards caller text, and the dynamic-property files belong
   to Phase 5.
3. **Where the freeze throws** (step 8). Today a low-level builder recompiles at every `PrepareQuery`, so a change after
   `PrepareQuery` is **honoured**; only at the entity level (`EntityQuery` sets its text once) and for an embedded
   builder (text snapshot) is it **silently lost**. *Recommendation:* throw where a change is lost today — an entity
   query (and its builders) after its first `PrepareQuery` / `Execute`; a builder after it was embedded in another one
   (subquery, view body, insert-select source). A low-level builder used alone keeps recompiling after a change, as
   today. *Alternative:* freeze every builder at its first compile, as `../DESIGN.md` §5.1 says; that breaks code that
   works today and is outside `../PLAN.md` §1.3.
4. **Deferred to Phase 9:** the schema controllers on DDL operations (Phase 3 decision 4 said "Phase 4 or 9"), and
   `GeneratedKey` / statement kind read from `CompiledCommand` instead of `IsInsert` text sniffing and the specifics.
   *Recommendation:* yes; both belong with the removal of the placeholder resolution, and neither changes what is sent.
5. **INSERT … SELECT of entities with values in the select's condition** (§2.1 item 3) starts working. *Recommendation:*
   accept as a fix, with the step 0 test as proof (if step 0 shows it already works, the item is dropped).
6. **Deviations from `../PLAN.md` Phase 4**, to record there once approved: step 4 of `../PLAN.md` (JSON and geometry
   onto nodes) is folded into step 2; live subqueries include the low-level builders, the view body and the
   insert-select source, and make the MSSQL `WITH` hoisting and the MySQL 8 wrap structural; `NextParam`,
   `WhereParamPrefix` and `CopyParametersFrom` stay in `Linq/`, in `GenericEntityAccessorWithAggregates` (Phase 7) and
   in the Phase 5 files.
7. **References by alias go in Phase 9, together with the string API** — *decided by NG, 2026-12-18* (after step 6).
   `GetReference` changes its return type from the alias reference (`IInQueryFieldReference`, `.Alias`) to an object
   resolved when the query is prepared (what `InQueryName.Expression` is now); `GetAlias(…)` of the builders goes. The
   alias of a result column (the name of a column of the output) stays. Existing tests that use `.Alias`,
   `IInQueryFieldReference` or `GetAlias` change then, with NG's approval test by test (at step 6: 14 uses in 3 files and
   8 uses of `GetAlias` in 6 files, some of them in this branch's own `QueryModel/Facades` tests).

## 9. Risks

| Risk | Mitigation |
|---|---|
| The generator's parentheses differ from today's `GetOp` text in entity conditions, and AST or pattern tests see it | step 0 text tests for every shape pinned by existing tests; a red test stops the step |
| A value bound twice or not at all (own value, caller parameter, value of an embedded query) | rule 1; tests per path: own condition, entity subquery, builder subquery, insert-select, re-execute with rebinding |
| Result columns described for every entity compile make Build slower (a cause of +22–28 % in Phase 2) | benchmark at step 1 and step 5, not only at the gate; lazy description as in Phase 2 |
| `ReadOneDynamic` names change | names from the same rule; existing dynamic-row tests run on every connection |
| LINQ (Phase 6) reads by position and through the registries | adapters over the result columns (step 5); LINQ tests unchanged |
| The out-of-scope or freeze throw fires on a legal pattern | census with the diagnostic recorded before each throw (steps 7, 8) |
| MSSQL CTE hoisting or the MySQL 8 wrap differ when structural | hierarchy-as-subquery tests on MSSQL, the MySQL 8 text test and `mysql8@25` in the full tier; corpus class |
| Phase 5 code (dynamic properties, `Multi*`) still relies on bound values by name and `CopyParametersFrom` | it keeps its own path; embedding copies the eagerly bound parameters of an inner query (step 4); the dynamic-property suite (209) runs at every step |

**Census before the out-of-scope throw (step 7, at `6f5754a`).** A temporary probe logged every scope diagnostic of
the writer with the test that caused it, over the full tier of EF.Test (4921 passed / 15 skipped / 0 failed):
15 diagnostics, no legal pattern of the existing suite among them. 12 came from
`ExpressionApiDbTests.AnEntitySubquery_CorrelatedByTheReferenceOfTheOuterQuery` (step 6): `Embed` prepared the
correlated inner query alone for the scalar guard, once per connection and side; 2 from the generator tests that assert
the diagnostic itself (`TransitionRulesTests.ACompiledStatement_ReportsNoDiagnostics_ForItsOwnSources`,
`WriterTests.AReferenceOutOfScope_IsReported`); 1 from `GateFixesTests.ACorrelatedColumnWithoutAlias_GetsNoGeneratedName`,
which prepares a correlated inner select alone. All three test files were written in this branch (Phases 1–2).

**Census before the freeze throw (step 8).** The check ran in a logging mode over the full tier of EF.Test and Sql.Test:
no change of a frozen builder in the existing suite or in the library (the first run, before a new condition counted as
a change, logged nothing at all; the second logged only the new `FreezeTests`, which assert the throw).

## 10. Outcome

| Step | Commit | Notes |
|---|---|---|
| 0 | `99f2d78` | `EntityTextGoldenTests` (23 cases × 7 dialects, texts in `entity-text.golden.txt`, aliases and parameters normalised; JSON throws on standard, MSSQL, MySQL, MariaDB and geometry on standard, as the dialects declare). `InsertSelectValuesTest` confirms §2.1 item 3 on all six connections, skipped until steps 3–4 (the golden shows the lost WHERE). `EntityStringApiCountTest`: 64 calls in 8 files (ConditionEntityQueryBase 5, EntityQueryConditionBuilder 23, SelectEntitiesQueryBase 11, EntityConditionBuilder 16, EntityQueryWithWhereBuilder 3, ModifyEntityQuery 1, SelectEntityQueryBuilder 2, SelectEntityQueryBuilderBase 3). |
| 1 | `9d99fc7` | The facades keep the command of their last compile (`AQueryBuilder.Compiled`, compiled with `CompileOptions`); an entity query sets `SqlCompileOptions.Entity` (result columns described) and `SqlDbQuery.UseCompiled` binds the values the command carries. Full tier: EF.Test 4807 passed / 17 skipped / 0 failed, Sql.Test 213 passed. Benchmark against the Phase 3 gate: Build −1.7 % … +4.0 % (+0.3–0.4 KB allocated), Execute −2.7 % … +0.2 % — within noise. |
| 2 | `a50474a` | The sides of `SingleEntityQueryConditionBuilder` are expressions: a path resolves to `(column, QueryBuilderEntity)` and becomes the column reference of the query; comparisons, `IN`, `IS [NOT] NULL`, `LIKE` through `ConditionBuilder.Comparison`; function wraps `SqlCall` (aggregates included, as at the low level); JSON sides `SqlJsonValue`; geometry predicates and scalars `SqlGeoPredicate` / `SqlGeoFunction`; `Parameter` / `Parameters` `SqlParam` / `SqlValueList`. The dialect is still asked for the text first where it used to reject (JSON, geometry, unknown function), so the same exceptions are thrown at the same call. ON of `AddEntity` by references; `CreateBinder` adds columns, not text. Values (`NextParam`, eager binding), subqueries and `InQueryName.Alias` (still rendered by `GetAlias` for the public string) are steps 3–4. Only a select describes its sources, so the sides of a multi-row update or delete stay the text of the column until Phase 5; `EntityConditionShapeTests` (new) pins both. The builder-level `EntityConditionBuilder` (used by FTS on a delete builder) is unchanged. String-API count 64 → 55 (EntityQueryConditionBuilder 23 → 16, SelectEntityQueryBuilder 2 → 0). Golden unchanged on all 7 dialects. Full tier: EF.Test 4814 passed / 17 skipped / 0 failed, Sql.Test 213 passed. |
| 3 | `5d14ec4` | `Value` / `Values` and the WKB operands of geometry are `SqlValue`; the JSON encoding is a tag on the value (`SqlValue.JsonEncoding`), applied by `SqlWriter.ValueParameter`; `ParameterName` / `ParameterNames` are null. The values reach the command through `CompiledCommand` (step 1); an embedded entity subquery still goes as text until step 4, and its values still reach the outer query as before (`PrepareQuery` of the inner query binds them, `CopyParametersFrom` copies them). The string-returning helper `Value(object, DbType)` keeps `NextParam` (it returns the parameter's text); dynamic-property code (Phase 5) too. INSERT … SELECT: the insert pushes the select's pending conditions and compiles the select with its values; `InsertSelectValuesTest` loses its skip and passes on all six connections; the golden of `insert-select` is recorded again (WHERE now present, all 7 dialects; nothing else changed). The five tests of §5 changed as approved. **Not in the plan, reported to NG:** the first full run turned 13 existing tests red (`DynamicPropertiesMultiDeleteTest` ×12, `DynamicPropertiesApplicationScenarioTest.S14`): the multi-row delete and update of an owner of dynamic properties (Phase 5 code) copy the owner condition as text (`ownerWhere.ToString()`) into a matched-ids select and copy the parameters bound on the owner query; a value rendered twice got two names. Fixed in the library, the tests untouched: (a) in transitional naming a `SqlValue` keeps the placeholder of its first rendering (`SqlValue.TransitionalName`, a mutable name on a node, not part of equality; it goes when the Phase 5 paths stop copying text); (b) the multi-row update with property changes copies the condition before the query is compiled, so those paths bind the values of the condition themselves (`ConditionBuilder.Values`, `SqlDbQuery.BindValues`); (c) the string helper `Query(SelectEntitiesQueryBase)` prepares the inner query before copying its parameters. (b) is covered by `MultiModifyRegularValueConditionTest` (new; 12 of its 18 cases fail without the fix). String-API count 55 → 51. Full tier: EF.Test 4844 passed / 15 skipped / 0 failed, Sql.Test 213 passed. |
| 4a | `cf60dcb`, `139ce87` | Multi-delete and multi-update reference the owner condition (step 4, first part; NG agreed 2026-12-18 to take it from Phase 5). `UpdateQueryBuilder` / `DeleteQueryBuilder` give a condition a reference to their target; the target source is named by the table, so the text of a condition read alone (`ToString`) and the statement text are as before (golden unchanged, Sql.Test unchanged). The select of matched ids takes the target source as its own `FROM` and the owner condition as its `WHERE` (the same nodes, `MatchedIdsSelectTests` new); in the props delete it is a nested statement (`SqlIn` over `SqlSubquery`), not text. A command binds the values of the compile its text came from: `SqlDbConnection.GetQuery(AQueryBuilder)` binds the values of `builder.Compiled`, `MultiSqlQueryBuilder` gathers the values of its parts. The writer gives a value node written twice in one command one parameter. Gone: `SqlValue.TransitionalName`, `ConditionBuilder.Values`, `SqlGenerator.ExpressionValues`, the `BindValues` calls of step 3, `RealignQualifier`; `ConditionReferencesProps` walks the tree. `EntityConditionShapeTests.APropertySide_OfAMultiDelete_IsStillText` (added in step 2 of this phase) now asserts the reference (`…_IsAReferenceToTheTarget`). Full tier: EF.Test 4848 passed / 15 skipped / 0 failed, Sql.Test 213 passed. Follow-up: the combined cascade's binding checked as in step 3 (without it the same 13 existing tests go red), the text of the matched-ids select pinned (`FROM owner [AS] owner`, the table aliased by its name; no table name in the code is schema-qualified), the writer finds a value node by a reference dictionary. |
| 4 | `ad6cb38`, `df43b69` | Live subqueries. A builder gives its statement to a query that embeds it (`AQueryBuilder.EmbeddedStatement`: select, union, and the walk of a hierarchy as a statement of its own, `SqlHierarchyQuery`); a text-only builder (raw, FTS, parameter group) is still embedded as its text. Low level: `SingleConditionBuilder.Query(builder)` nests the statement (`SqlIn` / comparison over `SqlSubquery`; `[NOT] EXISTS` is `SqlExists`), `AddToResultset(SelectQueryBuilder)` a subquery column, `AddUpdateColumnSubquery` a subquery assignment, the view body is the select's statement (`SqlCreateView` takes a statement; the text form stays for the DDL tests); insert-select already was. MSSQL: a nested walk sets the command's prefix in the same compile, so the `WITH` is hoisted by the generator; the walk's CTE and step names are given once per hierarchical builder, so the walk is the same text alone and nested. MySQL 8: the SET-subquery wrap is a rewrite of the statement (`SqlFromItem.Derived`, `(SELECT * FROM target) AS alias`); the text form stays only for a text-only builder. Entity: `Query(SelectEntitiesQueryBase)`, `Query(builder)`, the `In` / `Exists` / `NotExists` extensions, `AddToResultset(SelectEntitiesQueryBase, …)` and `GeoPredicateOf(subquery)` embed the statement through one routine (`ConditionEntityQueryBase.Embed`), which copies the parameters bound on the inner query by name (dynamic-property conditions until Phase 5), and only those; the inner query is no longer prepared and its values are compiled by the outer query. The texts are still checked for scalars as before. **Deviation:** the prefix of `CompiledCommand` / `AQueryBuilder.CompiledPrefix` and `ITransitionalPrefixTarget` stay: the public string helper `ConditionBuilder.Query(AQueryBuilder)` (string API, Phase 9) still hands an MSSQL prefix to the outer query, and the existing `HierarchyFacadeTests` read `CompiledPrefix`; the library no longer goes through them. New: `LiveSubqueryShapeTests`, `LiveSubqueryDbTests` (an entity subquery with a dynamic-property condition and a value, all connections; red on all six without the copy in `Embed`). String-API count 51 → 48 (ConditionEntityQueryBase 5 → 6: the one copy; EntityQueryConditionBuilder 12 → 10; SelectEntitiesQueryBase 11 → 9). Golden unchanged on all 7 dialects. Full tier: EF.Test 4860 passed / 15 skipped / 0 failed, Sql.Test 213 passed. Follow-up: the text of a subquery column (`SelectQueryBuilderResultsetItem.Expression`) is again `(subquery text)`, not null; the MySQL 8 rewrite is covered by `T2_4_UpdateUsingSelect` on mysql8 (red without it); schema snapshot compare unchanged on all 7. Open for step 7: the inner query is still compiled alone for the scalar check (`Embed`, `SingleConditionBuilder.Query`); a correlated inner query names an outer source there, which step 7 makes a throw, so the check moves onto the statement's text leaves in step 7. |
| 5 | `71f20c2`, `1ed52a0`, `03a1f4d` | Result binding by result-column objects. A resultset item of the select builder owns its `SqlResultColumn`, one object for the life of the builder, put into every statement built from it. A rule of `SelectQueryResultBinder` made by the entity select holds that column; `Resolve(CompiledCommand)` gives it the ordinal of the command (`CompiledCommand.OrdinalOf`), once per command, also in the binders of the properties; a rule by column read before it is resolved throws. `IgnoreOnDynamic` hides by column object (`Binder.Reads(ColumnAt(i))`). The registries of `SelectEntitiesQueryBase` are gone: `mResultsetTypes` → `SqlResultColumn.ValueType`, `RegisterJsonColumn` / the dynamic-property map → `SqlResultColumn.Decoder` (`JsonResultDecoder`, `DynamicPropertyResultDecoder`); `TryGetJsonColumn` / `TryGetDynamicPropertyColumn` stay as adapters for LINQ over the column at the ordinal (`CompiledCommand.ColumnAt`). `ReadOneDynamic` names: the caller's name of the column at the ordinal (`Root.Name`, the old `ResultColumn(i).Alias`), else the reader's field name, as before. The public binder API (by index, by name) is unchanged. **Fix found:** the types of `mResultsetTypes` were looked up by ordinal, but the columns of the entity of `SelectEntitiesQuery` and the columns added through `SelectBuilder` or the public `AddExpressionToResultset(string, DbType, string)` did not enter the list, so an extra column of an entity select was read as the type of another column (`Id` read as `string`); new `ResultColumnBindingDbTests` red on all six connections before the step, green after. New: `ResultColumnBindingTests` (rules hold the column objects; one object in every statement; ordinal from the command when it differs from the order of the rules; unresolved and absent columns throw). Full tier: EF.Test 4871 passed / 15 skipped / 0 failed, Sql.Test 213 passed. Benchmark against step 1: Build_SelectById 18.98 → 20.30 µs (+7 %), Build_SelectJoinWhere 31.27 → 33.67 µs (+8 %), Execute_SelectById 70.17 → 77.04 µs (+10 %, StdDev 2.7 µs), the rest within ±4 %; allocations +2–3 KB on the selects. Follow-up: `ColumnAt` reads the ordinal directly; a probe (throw where the builder has a column but the command does not give one) stayed silent on the full tier, so no read loses its type or decoder; no pass adds a column (`AddedColumn` has no caller). Benchmark again after it, against the Phase 2 gate (`../PHASE_2/BENCHMARK.md`; Phase 3 was within −5.9 … +2 % of it): Build_SelectById 18.59 → 19.88 µs (+6.9 %), Build_SelectJoinWhere 30.79 → 32.91 µs (+6.9 %), Execute_SelectById 73.62 → 76.51 µs (+3.9 %), Execute_SelectJoinWhere 1,347 → 1,360 µs (+1.0 %); against the Phase 0 baseline Build_SelectById +8.7 %, Execute_SelectById +8.0 %. Within 10 %. **For NG (behaviour, §2.1):** the fix changes what `ReadOneDynamic` returns in two cases: an entity select (`SelectEntitiesQuery`) with extra columns, whose extra columns were read with the types of other columns, or raw (driver type) past the end of the list, and are now read as their own declared type; and a `SelectEntitiesQueryBase` with a column added without a type (public `AddExpressionToResultset(string, DbType, string)` or `SelectBuilder` directly), after which every column was read with the type of its neighbour. The decoders of JSON and dynamic-property columns were keyed by the right ordinal and do not change. **Accepted by NG 2026-12-18 as a fix** ("Исправь, конечно, ошибку"). |
| 6 | `d310b07`, `a74acfa` | Public expression API. Scope set with NG 2026-12-18: users write no string expressions (checked by NG), so the string API is removed in Phase 9 **without an `[Obsolete]` interim**; step 6 only adds. **Narrowed (accepted by NG 2026-12-18):** no `.Query(statement)` (a statement stays internal, DESIGN §11.0; `Query(builder)` already embeds the statement since step 4); `AddTable(queryBuilder)`, the editable resultset and `IsNull`/`NotNull` of a dynamic property (DESIGN §11.2) are not in this step (proposed: `AddTable` with the removal of `QueryTableDescriptor` in Phase 9, the dynamic-property ones in Phase 5). What is public: `SqlExpr` (namespace `Gehtsoft.EF.Db.SqlDb.QueryModel`, names and namespace accepted by NG 2026-12-18), abstract, `private protected` constructor, every member internal or `private protected` (only what `object` gives is visible); `SqlExpressions` (same namespace): `Null`, `Value(object, DbType)`, `Parameter(name, DbType?)` (an identifier), `Number` (int, long, double, decimal; no text literal), `Compare` / `Eq` / `Neq` / `Ls` / `Le` / `Gt` / `Ge` / `Like`, `IsNull` / `NotNull`, `In` / `NotIn` (list, or a builder), `Exists` / `NotExists` / `Subquery` (a builder), `And` / `Or` / `Not` (conditions only), `Add` / `Subtract` / `Multiply` / `Divide` / `Concat`, `Function(SqlFunctionId, …)`, `Aggregate` / `Count`, `Case`. Column references from the owner of the table: `QueryWithWhereBuilder.Column(column, entity = null)` (a table not in the query throws as `GetReference` does), `InQueryName.Expression` (the return type of `GetReference` is unchanged: existing tests use `IInQueryFieldReference` / `.Alias`; **deviation** from the plan's "GetReference returning an SqlExpr"). Overloads next to the string ones: low level `AddToResultset(SqlExpr, alias)`, `AddOrderBy(SqlExpr, dir)`, `AddGroupBy(SqlExpr)`, `Where.Add(LogOp, SqlExpr)` (a value is rejected), `.Expression(SqlExpr)` (side, and as the start of a condition), `.Value(object, DbType)`, `UpdateQueryBuilder.AddUpdateColumn(column, SqlExpr)`, `InsertQueryBuilder.SetColumnValue(column, SqlExpr)`; entity level `AddToResultset(SqlExpr, Type, alias)` (read as the type, step 5), `AddOrderBy(SqlExpr, dir)`, `AddGroupBy(SqlExpr)`, `Where.Add(LogOp, SqlExpr)`, `.Expression(SqlExpr)`, `MultiUpdateEntityQuery.AddUpdateColumn(property, SqlExpr)`. An expression passed where a value is taken (`Value(object)`, `Eq(object)`, …) throws (`SqlValue` refuses it). The obsolete `AddHaving(rsItem)` compares the expression of a column added as an expression (it has no text). A value of `.Value(object, DbType)` at the low level is bound only when the builder is executed through `GetQuery(builder)` (documented). New: `ExpressionApiShapeTests` (opacity by reflection, no public signature shows another type of the model, text, checks), `ExpressionApiDbTests` (low-level select, a correlated subquery through `outer.Column(…)`, an entity select, update / insert / multi-update; all six connections). Full tier at `d310b07`: EF.Test 4900 passed / 15 skipped / 1 failed (`EntityStringApiCountTest`: the entity `Where.Add(LogOp, SqlExpr)` called the public low-level `Add`, counted as the string API; it now calls an internal `AddCondition`), Sql.Test 213 passed; documentation (`doc1`, Debug build) 0 errors and no new link warnings (a `[clink]` to a member that has no overloads does not resolve, its key carries a CRC suffix; the docs link the class). Follow-up: the `AddHaving(rsItem)` overload without a logical operator takes the same path; `SetColumnValue` rejects a name that is not a column of the table; the entity `AddUpdateColumn(property, SqlExpr)` of `UpdateEntityQueryBuilder` is documented and checks null; the tests use their own table (`qmxa_row`), the reflection test unwraps generic arguments and checks fields, and new: an order by an expression with a page (`Skip`/`Limit`, the MSSQL and Oracle rewrites), a select of expressions as an `IN` subquery, an entity subquery correlated by `outer.GetReference(…).Expression` through the entity `Exists` (green on all six connections; step 7 must keep it so when the scalar check moves off the separate compilation of the inner query), a HAVING on an expression column without a parameter. No reader of the text of a resultset or order item dereferences it: the union order compares names (it has no expression overload), OData compares with the alias. Full tier after the follow-up: EF.Test 4921 passed / 15 skipped / 0 failed, Sql.Test 213 passed; documentation 0 errors, no new warnings, every `@brief` of the two new types on one line. |
| 7 | `28779b8`, `b590338` | An out-of-scope reference throws. Census first (§9): 15 diagnostics over the full tier, none from a legal pattern of the existing suite. The writer throws `SqlScopeException` (internal, an `InvalidOperationException`) where it recorded a diagnostic: a source that is in no enclosing scope (a table of another query, a correlated reference used outside its subquery) and a CTE no enclosing statement declares; `CompiledCommand.Diagnostics` stays, always empty (to go with the transitional text in Phase 9). Embedding no longer needs the inner query to compile alone: where a builder or an entity query is embedded (`Embed`, `SingleConditionBuilder.Query`, the entity `Query(AQueryBuilder)`, `GeoPredicateOf`, `AddUpdateColumnSubquery`, `AddToResultset(SelectQueryBuilder)`, the string helper `ConditionBuilder.Query(AQueryBuilder)`), the inner is prepared as before (its `Query` and `CompiledPrefix` are set, as callers and the `HierarchyFacadeTests` / `Mysql8SetSubqueryTests` read them); only when that throws for scope, the text for the scalar guard is made by `SqlGenerator.EmbeddedText` (the statement compiled with a source of an enclosing query named, as `ExpressionText` does). Limit: a correlated subquery given to the string helper on MSSQL with a CTE prefix keeps the prefix inside the subquery (no test or caller does that; the string API goes in Phase 9). Tests changed (all three written in this branch, Phases 1–2; they asserted the diagnostic step 7 replaces): `TransitionRulesTests.ACompiledStatement_ReportsNoDiagnostics_ForItsOwnSources` and `WriterTests.AReferenceOutOfScope_IsReported` expect the throw; `GateFixesTests.ACorrelatedColumnWithoutAlias_GetsNoGeneratedName` expects the throw alone and checks the name inside the outer query. New: `OutOfScopeReferenceTests` (a reference to another query's table in a condition and in the resultset; a correlated subquery alone throws and in its query compiles; embedded in a query that is not its outer it throws; the string helpers and the resultset subquery; an entity subquery alone throws), `OutOfScopeReferenceDbTests` (a correlated subquery as a column, all connections). Full tier: every failure is on `oracle18@25` — **the Oracle server is full** (`ORA-12954: The request exceeds the maximum allowed database size of 12 GB`; the rest of its failures follow from data that could not be inserted); on the other five connections EF.Test has no failure (4522 passed with Oracle's 412 failed, 14 skipped), Sql.Test 211 passed, its 2 failures are the same Oracle error. **Oracle:** the recycle bin of the test user held 202,400 dropped tables, 11.3 GB of the 12 GB of the XE server (the Oracle driver drops without `PURGE`; years of test runs); purged with NG's consent (43 minutes), and a new assembly fixture of the tests, `OracleRecycleBinFixture`, purges it before and after every run (the server setting `recyclebin = OFF` is NG's to make). MSSQL looked at the same way (read only): the `test` database is FULL recovery without a full backup, so its log is truncated at checkpoint (392 MB, 124 used); `SET RECOVERY SIMPLE` suggested to NG. Full tier again, Oracle included: EF.Test 4934 passed / 15 skipped / 0 failed, Sql.Test 213 passed. |
| 8 | `4530e88` | A query changed after compile throws, where decision 3 puts it (the plan's recommendation): the builders of an entity query are frozen when the query sets its command (`EntityQuery.PrepareQuery`, the first `PrepareQuery` / `Execute`); a builder is frozen when it is embedded in another query (`AQueryBuilder.StatementToEmbed`: a condition subquery, the entity `Embed`, `SqlExpressions` subqueries, a resultset subquery, an `UPDATE … SET` subquery, the string helper `ConditionBuilder.Query`, the body of a view and the source of an insert-select when they are compiled). A low-level builder used alone recompiles after a change, as before; a union recompiles its parts and does not freeze them. A change of a frozen builder throws `InvalidOperationException` ("The query cannot be changed after … : the change would be lost"). What counts as a change (`AQueryBuilder.BeforeChange`): a condition of `Where`, `Having` or a join, a group, a new single condition when it starts (the low-level and the entity one: a pending condition would otherwise be lost silently, as nothing prepares an embedded builder again), the resultset (`ResetResultset` included), order by, group by, a table, `Distinct` / `Skip` / `Limit`, the assignments of an update, the settings of an insert and an insert-select, the parts and order of a union. Not a change: `BindParam`, the `Root` of the tree query, the flush of the pending condition in `PrepareQuery`, a compile again without a change, embedding the same builder again. Census (§9): nothing in the existing suite or the library. New: `FreezeTests` (entity select, update, delete after compile; a new condition throws as it starts; prepared again without a change; an embedded entity subquery; a low-level builder alone recompiles; a builder embedded as a condition, by the factory, as a column, in an update; the source of an insert-select and the body of a view once compiled; embedding twice), `FreezeDbTests` (an entity select run three times with other values of its parameter, all connections). Full tier: EF.Test 4950 passed / 15 skipped / 0 failed (all six connections), Sql.Test 213 passed. |

**Gate.** Raw results in `TestResults/query-model/phase4-gate/` (first run) and `phase4-gate2/` (second run), not
committed.

*First run* (at `4530e88`, results `4d0b715`, `13bf5b4`): three acceptance lines not met. (1) The count of §6 was 30.
(2) Build `UpdateByCondition` +11–18 % over the baseline. (3) A corpus difference outside the named classes: the
multi-delete of an owner of dynamic properties by a regular column (19 commands, since step 4a `cf60dcb`) bound the value
of the owner condition once per statement of its cascade instead of sharing it, and the command carried one more bound
parameter its text did not use (the owner delete compiled alone first bound it). Sonar: 63 new issues (62 CA2263 in the
tests of this phase, S4035 on `SqlExpr`), fixed; `SqlExpressions` covered 69 %, `ExpressionFactoryTests` (new).

*NG's decisions* (2026-12-18): fix the multi-delete and the four `Raw` fallbacks of `EntityQueryConditionBuilder` now and
run the gate again; the builder-level `EntityConditionBuilder` goes to Phase 7 (with FTS, its user); the benchmark of
`UpdateByCondition` is accepted.

*The fixes.*
- Multi-delete: the parts of a `MultiSqlQueryBuilder` compile with one map of value names
  (`SqlCompileOptions.SharedValueNames`), so a value node written in two statements of the command is one parameter, as
  when the parts shared the text of the condition; `MultiDeleteEntityQuery.RunCascade` takes back the values the owner
  delete compiled alone bound (or the previous run's cascade) before it binds the cascade's (`SqlDbQuery.UnbindValues`,
  the driver's parameter removed too, so a second run does not meet the name again). New: `MultiDeleteCascadeParametersTest`
  (one parameter, used by the text, after a first and a second run; all connections).
- `EntityQueryConditionBuilder`: a null property path or a null parameter name is a missing side, as its text was; a
  parameter with an empty name, and a list that is null, empty or has an empty name, throw `ArgumentException` /
  `ArgumentNullException` where they are given (their text was SQL no server runs: `@`, `()`, `(@a, @)`; no test or
  caller passes them); a builder of text (raw SQL, the FTS select: no statement) is embedded as its text node, guarded as
  before. New: `EntityConditionEdgeTests`.

*Second run* (the fixes on `13bf5b4`, committed with this record).
- **Full tier** twice with the corpus: `Gehtsoft.EF.Test` 4965 passed, 0 failed, 15 skipped; `Sql.Test` 213 passed.
  Both runs the same.
- **Existing tests:** since the branch point (`091f3ad`) two existing test files changed, both in step 3 and both on the
  §5 list NG approved (`Entity/Query/ConditionBuilder.cs`, `Legacy/EntityTests.cs`); no other existing test file.
- **Corpus, second run against the Phase 3 gate** (`phase3-gate/run2`, to see this phase alone), `Gehtsoft.EF.Test`:
  1127 changed, 968 extra, 0 missing. Every changed command is in a class step 9 names (checked group by group with a
  normalising compare: the same statement once aliases, parameter names and parentheses are set aside, and the same
  parameters):

  | Class | Commands |
  |---|---:|
  | Parentheses the generator owns inside entity conditions: a single comparison that is the last operand of an `OR` loses its own parentheses (`…)OR(A.N > @p))` → `…)OR A.N > @p)`, the generic accessor's sequence reader, all six connections) | 900 |
  | The same: a condition of one `IN` subquery loses the parentheses around it (`WHERE(A.ID IN(…))` → `WHERE A.ID IN(…)`, FTS, all six) | 124 |
  | The matched-ids select of multi-delete / multi-update: the owner table aliased by its own name instead of `entityN` (and the property subqueries renumbered); the value of the owner condition shared by both statements, as before | 91 |
  | Parameter names of entity values: `@AUTOPARAMSQn` (the generic accessor's `WhereParamPrefix`) → generator names | 12 |
  | new tests of this phase (`ExpressionApiDbTests`, `LiveSubqueryDbTests`, `InsertSelectValuesTest`, `MultiModifyRegularValueConditionTest`, `MultiDeleteCascadeParametersTest`, `FreezeDbTests`, `OutOfScopeReferenceDbTests`, `ResultColumnBindingDbTests`) | 966 extra |
  | the Oracle recycle-bin fixture (`PURGE RECYCLEBIN` before and after the run) | 2 extra |

  No MSSQL `WITH` hoisting or MySQL 8 wrap difference: their text did not change. A bound parameter the text does not
  use: 75 commands, the same tests as at the Phase 3 gate (none of this phase). `Sql.Test`: 0 changed.
- **Corpus against the baseline** (protocol): `Gehtsoft.EF.Test` 3390 changed, 2049 extra; `Sql.Test` 41 changed (the
  Oracle block nesting of Phase 3). Not read group by group: it follows from the Phase 3 gate's diff against the
  baseline (only the classes of Phases 2 and 3) and the diff above.
- **Schema snapshot:** identical on all 7 connections.
- **Benchmark** (two runs of Build, one of Execute) against the Phase 0 baseline: Execute +0.7 … +4.3 %. Build
  `SelectById` +4.8 … +5.2 %, `SelectJoinWhere` +7.0 … +7.9 %, `SelectTreeAggregate` −0.5 … −0.2 %, `LinqProjection`
  −0.4 … +2.8 %, `UpdateByCondition` +12.0 … +12.2 % (1.91 µs against 1.70; 10.19 KB against 9.03; **accepted by NG**).
  Commit by commit (first run; the allocation is exact, the time ±0.05 µs): Phase 3 gate 1.78 µs / 9.68 KB; step 0
  1.80 / 9.68; step 1 (entity compiles describe the result, `TextOnly` off) 1.84 / 10.02; step 2 1.86 / 10.02; step 3
  (values as `SqlValue`, named at compile, decision 1) 1.92 / 10.04; step 4 10.18 KB (the owner condition referenced,
  4a); steps 5–8 1.84–1.91 / 10.18. No single step: about 0.1 µs and 0.5 KB on a 2 µs build, from steps 1, 3 and 4.
- **§6, the measure:** 26, not 0; accepted with the phases below. The counter leaves out the bodies of the public
  members that forward the caller's text, by name, as §6 says (18 calls), and
  `ConditionEntityQueryBaseBackwardCompatibility.cs` (0). What is left, file by file in the test with the reason:

  | File | Calls | What | Where it goes |
  |---|---:|---|---|
  | `ConditionEntityQueryBase` | 3 | the declarations of `WhereParamPrefix` and `NextParam` (a declaration, not a use) | — |
  | | 1 | `GetReference` renders the alias by `GetAlias` | Phase 9 (NG, 2026-12-18) |
  | | 2 | `Embed` copies the parameters bound by name (`CopyParametersFrom`) | Phase 5 |
  | `SelectEntitiesQueryBase` | 2 | internal `AddExpressionToResultset` / `AddGroupByExpr`, called only by `Linq/` | Phase 6 |
  | | 5 | a dynamic property as a column, an order, a group, a HAVING side | Phase 5 |
  | `EntityConditionBuilder` (builder level) | 11 | `Property`, `PropertyOf`, `Parameter`, `Query`… make text; used by FTS on its builders and by any user of the entity builders. In §2 scope; step 2 left it unchanged | Phase 7 (NG, 2026-12-18) |
  | `EntityQueryWithWhereBuilder` | 1 | `GetAlias`, under `GetReference` | Phase 9 |
  | `SelectEntityQueryBuilderBase` | 1 | internal `AddGroupByExpr` under the Linq adapter | Phase 6 |

  No index-keyed registry in `SelectEntitiesQueryBase` (one dictionary, of the dynamic-property joins, keyed by
  property). `CopyParametersFrom`, `NextParam`, `WhereParamPrefix` in the entity layer outside §6's exclusions: the
  declarations and `Embed`, above.
- **Coverage and Sonar** (project `EF`, the second run's code, with the full tier: `Gehtsoft.EF.Test` 4965 passed,
  0 failed, 15 skipped; `Sql.Test` 213 passed): quality gate **OK**, 0 new issues, new code coverage 89.0 %. The code of
  the fixes is covered except the two lines that keep a null property path or parameter name a missing side (the
  behaviour of before, no test reaches it). Left uncovered elsewhere, by reason: the benchmark and corpus tools (not
  run by tests), argument guards, and visitor members of nodes no dialect reaches.
- **Acceptance (§7):** all existing tests pass, no existing test file changed outside §5; the corpus only in the named
  classes; schema snapshot identical; the count of §6 and the benchmark of `UpdateByCondition` as NG accepted them;
  Sonar quality gate OK. For NG to approve the gate.
