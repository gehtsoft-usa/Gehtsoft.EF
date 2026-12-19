# Query model — implementation plan (DRAFT for Gate 1)

*Drafted 2026-12-17. Status: **overall plan approved (Gate 1, NG, 2026-12-17).** Phase 0 done
(`PHASE_0/`); next: `PHASE_1/PHASE_1_PLAN.md`. Implements
`DESIGN.md` in this folder. Process mirrors the earlier features (dynamic properties, JSON, geo,
schema catalogue): this overall plan is approved first (Gate 1); then each phase gets its own
`PHASE_N/PHASE_N_PLAN.md`, approved before the phase is coded; advancing to the next phase is a
second explicit gate.*

## 1. Ground rules

### 1.1 Branch

- All work goes to a long-lived branch from `master`, proposed name `query-model`.
- The branch is **green at the end of every phase**: the whole suite passes on every configured
  driver. Inside a phase, every commit builds and passes the fast tier (§2.1).
- **`master` is frozen** while the branch is open: nobody else works on this library, and no
  changes, bug fixes included, go to `master` until the branch is merged (NG, 2026-12-17). So there
  is no merging from `master` into the branch. A bug found on the way is fixed on the branch, with
  a test, in a commit of its own.
- The branch is merged into `master` once, after the last gate, as version **1.11** (NG, 2026-12-17).

### 1.2 The existing tests are the oracle and are not touched without permission

**Rule (NG, 2026-12-17):** an existing test may be changed, replaced or deleted **only with NG's
direct permission**. Adding new tests is allowed without asking.

- "Existing test" means every file that is in the two test projects at the branch point: test
  classes, fixtures, helpers (`Utils/`, `DummyDb/`, the `SqlParser` AST helpers), `SqlTest.g4`.
  New tests and new helpers go into **new files**.
- **Permission is per test, never implied.** Each phase plan has a section "Existing tests to
  change" that lists every such test by name, what would change and why, and which unchanged
  tests still cover the same ground. Approving a phase plan does not approve that list; NG approves
  the list explicitly, and may approve it only in part. A test that is not on an approved list is
  not edited.
- **A red existing test is never fixed by editing the test.** It is a bug in the branch, or, if the
  test itself turns out to be wrong or to depend on an internal detail, it is reported to NG with
  the reason and the proposed change, and work on that test stops until NG answers.
- Where an existing test reaches an internal that is being rewritten (for example `LinqUnit`, which
  compares `ExpressionCompiler` output text with `GetReference(...).Alias`), the default is to keep
  the internal it needs working on the branch. Changing the test instead is a request to NG, with
  the list above.
- The public string API (§11.3 of the design) keeps working until the last phase, so every existing
  test can run unchanged through Phases 0–8. Moving tests off it is a request to NG (Phase 8).
- Generated equivalence is shown by existing tests passing unchanged plus new tests; a new test that
  covers a changed behaviour is added before the change (§1.3).

### 1.3 Intentional behaviour changes, each in its own step

| Change | Phase | Proof |
|---|---|---|
| Oracle paging is rendered as `OFFSET … FETCH` | 2 | Oracle paging tests, before and after |
| A reference to a source out of scope throws at compile instead of reaching the server | 2 | new negative tests |
| A builder or query changed after compile throws | 4 | census of code that mutates after compile, then new tests |
| `NOT (dynamic property op value)` treats an absent property as NULL | 5 | a test with three owners, written to fail on the old semantics first |
| Removal of the string API | 9 | build of the whole solution, docs |

Nothing else may change behaviour. A red existing test outside this table is a bug in the branch.
An existing test made red by a change in this table is not edited: it goes on the list for NG
(§1.2), and the change waits behind an internal switch until NG answers.

### 1.4 What the transition looks like

The builders, the entity layer, LINQ, the SQL parser, OData and FTS all feed text into the same
builders today, so they cannot move at once. During Phases 2–8 the model has one **transitional
internal node**: a piece of text with the old placeholders in it (`{__ef_entity12}.col`). It is how
a not-yet-migrated caller's string reaches the model.

To keep such text valid, every source keeps a **transitional name** equal to its old placeholder
(`QueryNames.Placeholder("entity")`), and the generator uses that name as the alias. `QueryNames`
and the placeholder resolution in `SqlDbQuery` therefore stay until Phase 9, which switches the
generator to its own names and deletes them, together with the transitional node.

A check (a test that scans the compiled assemblies or the sources) counts the uses of the
transitional node per assembly. Each phase plan states the count it must reach; Phase 9 requires 0.

## 2. Verification

### 2.1 Tiers

| Tier | What | When |
|---|---|---|
| Fast | Build; `Gehtsoft.EF.Test` and `Gehtsoft.EF.Db.SqlDb.Sql.Test` on `DummySqlConnection` and `sqlite-file` | every commit |
| Full | Both test projects on every configured connection: `mssql@25`, `oracle18@25`, `pgsql@25`, `sqlite-file`, `mariadb@25` (MariaDB), `mysql8@25` (MySQL 8) | end of each step that touches a dialect; every gate |
| SQL corpus diff | §2.2 | every gate from Phase 2 on |
| Schema snapshot | §2.3 | Phase 3 gate and later gates |
| Benchmark | §2.4 | Phase 0 (baseline), every gate from Phase 2 on |
| Coverage and Sonar | §2.5 | every gate from Phase 1 on |
| .NET 11 runtime | `test-net11.bat` | Phase 9 |

Today's suite: 1707 test methods in `Gehtsoft.EF.Test` (501 entity, 351 SqlDb, 209 dynamic
properties, 128 geo, 118 catalogue, 85 Mongo, …) and 197 in `Gehtsoft.EF.Db.SqlDb.Sql.Test`.
363 tests use `DummySqlConnection`, whose dialect is `DummyDbSpecifics : Sql92LanguageSpecifics`.
It gets the **standard generator**, so the fast tier exercises the standard generator and SQLite.

### 2.2 SQL corpus diff

Equivalent SQL is allowed to differ in text, so a text comparison is a review tool, not a pass/fail
test.

- An internal observer in `SqlDbQuery` reports every command text it sends, with the current test
  name and the connection name. The test name is captured by an assembly-level xUnit
  before/after attribute declared in a **new** file, so no existing test file is edited.
- A normaliser renames aliases and parameters in order of first appearance, collapses whitespace
  and upper-cases keywords.
- The **baseline corpus** is captured once, in Phase 0, on the branch point, for all connections
  and the dummy driver. It is not committed (it is large and can be regenerated from the baseline
  commit); it is kept under `TestResults/`.
- At each gate the corpus is captured again and compared. Every changed query is classified
  (parentheses, alias order, Oracle paging, …). Each phase plan lists the classes it expects; an
  unexpected class blocks the gate until explained.

### 2.3 Schema snapshot

DDL text is checked by its effect. In Phase 0, for every connection, the test schema (Northwind
plus the dynamic-property, JSON and geo test entities) is created and read back through `Schema()`
and `GetTableIndexes()`; the result is stored as the baseline snapshot. From Phase 3 on, the same
schema created by the new DDL path must read back identically.

### 2.4 Benchmark

There is no benchmark today, while the cost per query was tuned recently (placeholder resolution,
13 to 5 µs). Phase 0 adds a separate, not packaged project with BenchmarkDotNet (NG, 2026-12-17)
that measures, for
five typical queries (select by id, select with joins and a condition, entity select with a whole
tree, update by condition, LINQ query with projection), the time from building the query to its
final command text, **including** the placeholder resolution that `master` pays at execute.

Gate criterion: no query slower than the baseline by more than 10%. After Phase 9 every query is
expected to be faster, because the regex pass is gone.

### 2.5 Coverage and Sonar

`coverage.bat` (dotnet-coverage) and the SonarQube project `EntityFramework`. At every gate:

- the Sonar quality gate passes on new code;
- every render method of every dialect generator is hit by at least one test of that dialect;
  an exception is allowed only when the phase plan names it and explains why.

## 3. Phases

| # | Phase | Depends on | Size |
|---|---|---|---|
| 0 | Baseline, harness, spike | — | S |
| 1 | Model and standard generator | 0 | L |
| 2 | Low-level DML builders become facades; dialect generators | 1 | L |
| 3 | DDL operations and DDL generators | 2 | M |
| 4 | Entity layer: references, values, result binding | 2 | L |
| 5 | Dynamic properties: lowering and multi-statement plans | 4 | M |
| 6 | LINQ | 5 | M |
| 7 | SQL parser, OData, FTS, instance lock, generic accessor | 4 | M |
| 8 | Expression API for callers; tests moved off the string API | 2–7 | M |
| 9 | Removal, cleanup, documentation, release | 8 | M |

Phase 3 can run in parallel with Phases 4–7. Phase 7 can run in parallel with Phases 5 and 6.
Phase 6 waits for Phase 5 because LINQ's `Get<T>` compiles to the dynamic-property node.

### Phase 0 — Baseline, harness, spike

**Goal:** everything needed to prove equivalence exists before production code changes; the three
riskiest points of the design are tried.

Steps:
1. Create the branch. Record the result of the full tier on the branch point per connection
   (passed, failed, skipped). Known failures on `master` are listed, so they are not taken for
   regressions later.
2. Add the corpus observer and normaliser (§2.2); capture the baseline corpus.
3. Capture the schema snapshot (§2.3).
4. Add the benchmark project (§2.4); record the baseline.
5. Collect a coverage baseline of `Gehtsoft.EF.Db.SqlDb` and the drivers.
6. **Spike** (throw-away code in a separate folder, deleted at the end of the phase):
   - result-column origin: a select whose resultset is copied by a lowering pass and by a rewrite
     pass, read back through a binder that holds the original column objects;
   - boolean normalisation: a bool column as a condition, a condition as a value, `NOT` over both,
     rendered for SQLite, MSSQL and Oracle and run on them;
   - DDL packaging: one create-table operation with a JSON index and a default string value,
     packaged for Oracle (`EXECUTE IMMEDIATE`, quotes doubled once) and for MySQL (several
     statements), run on both.

**Stop criterion:** if one of the three spikes needs a change of the design, the design is changed
and re-approved before Phase 1.

**Acceptance:** baselines recorded; spike results written to `PHASE_0/SPIKE.md`; no production code
changed except the internal observer.

### Phase 1 — Model and standard generator

**Goal:** the model of design §5–6 and the standard generator, complete for DML, internal and not
used by product code yet.

Scope:
- Nodes of design §5.2–5.4, equality, clone with a source map, rebind, freeze, origin links.
- `SqlWriter`: scopes, alias assignment, parameter collection, result-column collection.
- `CompiledCommand`, `CompiledScript`; an internal way for `SqlDbQuery` to take a compiled command.
- Standard generator: render of every DML node; rewrites that do not depend on a dialect (GROUP BY
  completion, boolean normalisation driven by a capability flag, geometry `FromWkb` wrap).
- Dialect generators for the five drivers and the dummy driver as empty subclasses whose leaf
  rendering **delegates** to the existing `SqlDbLanguageSpecifics` string methods (design §16).
  `InternalsVisibleTo` for the five drivers is added here, since they subclass the internal generator
  (moved from Phase 9; proposed in the Phase 1 plan).
- The transitional text node (§1.4).

Tests added:
- Model: equality, clone and rebind, freeze, origin links.
- Generator: every node rendered and parsed back with `SqlTest.g4`; the same model rendered twice
  gives the same text.
- Execution: a set of hand-built models compiled and run on every connection.

**Acceptance:** all existing tests pass unchanged (product code does not use the model yet); every
node has render tests; coverage of the new code per §2.5.

### Phase 2 — Low-level DML builders become facades

**Goal:** `SelectQueryBuilder`, `ConditionBuilder`, `InsertQueryBuilder`,
`InsertSelectQueryBuilder`, `UpdateQueryBuilder`, `DeleteQueryBuilder`, `UnionQueryBuilder`,
`HierarchicalSelectQueryBuilder` and `MultiSqlQueryBuilder` build the model; `PrepareQuery`
compiles it; `Query` returns the compiled text.

Steps:
1. Condition builder onto expressions. Strings still accepted through the transitional node.
2. Select, union and the other DML builders onto statements. `GetAlias` returns the transitional
   name of the source.
3. Driver builder subclasses deleted, their logic moved into dialect generators as rewrites and
   packaging: MSSQL (ORDER BY for paging, CTE hoisting, identity insert, `OUTPUT INSERTED`), Oracle
   (sequence `nextval`, `RETURNING … INTO`), PostgreSQL and SQLite (generated-key read-back,
   sequence resync), MySQL 8 (derived-table wrap of the update target), all five hierarchical
   builders (the hierarchy source). The `Get…Builder` methods of the connections stop being
   virtual.
4. **Behaviour change, own step:** Oracle paging as `OFFSET … FETCH`.
5. **Behaviour change, own step:** reference to an out-of-scope source throws.
6. Expression overloads added next to the string ones (design §11.2), with `SqlExpr` public and
   opaque. The string overloads stay.

Must pass unchanged: everything, including the 122 AST-tier tests of `SqlDb/SqlQueryBuilder` and
the visible column names of `ReadOneDynamic`, which stay exactly as today (§4, item 2).

Expected corpus classes: parentheses from precedence, alias numbering order, Oracle paging, MSSQL
CTE position.

**Acceptance:** full tier green on all connections; corpus diff reviewed; benchmark within §2.4.

**Changed by the approved Phase 2 plan** (`PHASE_2/PHASE_2_PLAN.md` §6, NG 2026-12-17):
`MultiSqlQueryBuilder` moves to Phase 3; `GetHierarchicalSelectQueryBuilder` and
`GetAlterTableQueryBuilder` stay virtual (test infrastructure overrides them); subqueries stay text
snapshots and the MySQL 8 wrap stays a text operation until Phase 4; step 5 (out-of-scope throw) and
step 6 (public expression API) move to Phase 4.

### Phase 3 — DDL operations and DDL generators

**Goal:** design §10. The public DDL builders stay as facades with their current outputs.

Steps:
1. DDL operations and the DDL part of each dialect generator; packaging of scripts (blocks, quote
   doubling for Oracle, one command or several).
2. `CreateTableBuilder`, `AlterTableQueryBuilder`, `DropTableBuilder`, `CreateIndexBuilder`,
   `DropIndexBuilder`, `CreateViewBuilder`, `DropViewBuilder` onto operations.
3. `TableDdlBuilder` and the driver DDL subclasses deleted; `forDdl`, the hand-doubled quotes and
   `Replace("''", "'")` removed.

Must pass unchanged: `SqlDb/SqlQueryBuilder` DDL tests (`CreateTable`, `AlterTable`, `CreateIndex`,
`Drop`), the catalogue suite (118), dynamic-property and geo table management, the patch tests,
`MysqlDropIndexIdempotencyTest`.

**Acceptance:** full tier green; schema snapshot identical on every connection (§2.3); corpus diff
reviewed for DDL.

**Changed by the approved Phase 3 plan** (`PHASE_3/PHASE_3_PLAN.md` §7, NG 2026-12-17):
`MultiSqlQueryBuilder` is in this phase (from Phase 2); a minimal public `MssqlTableDdlBuilder` stays as a shim over
the MSSQL generator (two existing geo tests use it) until Phase 9, after the tests move in Phase 8; the view body stays
a text snapshot until Phase 4; the schema controllers keep calling the builders (they move to operations in Phase 4
or 9); `forDdl` stays in the signature of `JsonExtract`, unused, until Phase 9 (an existing test calls it with four
arguments); the builder factory methods become non-virtual in Phase 9, all at once (Phase 2 left the DML ones
virtual too). Behaviour change of this phase besides DDL layout: an Oracle `DateTime` default inside a create
command works (quotes doubled by packaging).

### Phase 4 — Entity layer: references, values, result binding

**Goal:** entity queries build expressions and statements directly instead of strings.

Steps:
1. Property paths resolve to column references; `EntityQueryConditionBuilder` builds expressions;
   compared values become `SqlValue` (bound at compile). `NextParam`, `WhereParamPrefix` and
   `CopyParametersFrom` become unused internally (still public until Phase 9).
2. Subqueries passed as live statements (`.Query(builder)`, `Query(SelectEntitiesQueryBase)`).
3. Result binding by result-column objects: `SelectQueryResultBinder`, the JSON and geometry
   decoders, `ReadOneDynamic` names.
4. JSON and geometry entity APIs onto nodes.
5. From Phase 2: the public expression API (`SqlExpr` opaque, factory `SqlExpressions`, overloads
   next to the string ones, values and live subqueries included), then **behaviour change, own
   step:** a reference to an out-of-scope source throws (after a census with the diagnostic recorded).
6. **Behaviour change, own step:** freeze on compile. First a census of every place that changes a
   query after it was prepared; known candidates: `ODataProcessor` (count reuse with
   `ResetResultset`), `GenericEntityAccessor` and `…WithAggregates` (paging), `EfPatchProcessor`,
   `CatalogStore`, `ContextQuery` (`Limit` / `Skip` setters). Each found case is changed to set its
   values before the first compile or to clone; then the throw is enabled.

Must pass unchanged: entity (501), JSON (33), geo (128), catalogue, context, generic accessor tests.

**Acceptance:** full tier green; corpus diff reviewed; transitional-node count of
`Gehtsoft.EF.Db.SqlDb/EntityQueries` (outside `Linq/`) is 0.

**Changed by the approved Phase 4 plan** (`PHASE_4/PHASE_4_PLAN.md` §8, NG 2026-12-18): an auto value has no name
before compile (five existing tests change, approved); the measure is a count of the low-level string API in
`EntityQueries` outside `Linq/`, the Phase 5 files and the public members that forward caller text; step 4 (JSON and
geometry) is folded into step 1; live subqueries include the low-level builders, the view body and the insert-select
source, with the MSSQL `WITH` hoisting and the MySQL 8 wrap structural; the freeze throws where a change is lost today
(an entity query after its first prepare, a builder after it was embedded), not for a low-level builder used alone; the
schema controllers on DDL operations and `GeneratedKey` / statement kind from `CompiledCommand` move to Phase 9;
INSERT … SELECT of entities with values in the select's condition is fixed.

### Phase 5 — Dynamic properties: lowering and multi-statement plans

**Goal:** design §7.1 and §8.

Steps:
1. The logical node and its lowering (join or subquery, decided on the whole statement).
   `DynamicPropertyConditionBuilder` and `DynamicPropertyProjection.EnsureJoin` replaced.
   Projection-first requirement of ORDER BY, GROUP BY, HAVING lifted.
2. `IsNull` / `NotNull` on the dynamic-property condition.
3. **Behaviour change, own step:** `NOT` over a dynamic-property comparison. A new test is
   committed first, failing on the old semantics, then made to pass. If an existing test asserts
   the old result, it is put on the list for NG (§1.2).
4. `EntityOperationPlan`; `MultiDeleteEntityQuery`, `MultiUpdateEntityQuery` and the
   single-entity insert and delete with properties onto plans. `RealignQualifier`,
   `ConditionReferencesProps` and `BuildMatchedIdsSelect` deleted.

Tests added: order independence (the same query built in different call orders gives the same
rows); `ENTITY_WHERE_PROBLEM.md` case (one predicate in two statements) on MySQL 8.

Must pass unchanged: dynamic properties (209). Existing tests that assert "not projected throws"
fail once the requirement is lifted; they go on the list for NG (§1.2) with the new
order-independence tests as the proposed cover. Until NG answers, the requirement is lifted behind
an internal switch so those tests keep passing.

**Acceptance:** full tier green; no `Replace` / `Contains` on SQL text left in `EntityDiscovery/`.

**Changed by the approved Phase 5 plan** (`PHASE_5/PHASE_5_PLAN.md` §8, NG 2026-12-19): LINQ keeps the eager join of
`EnsureJoin` until Phase 6 (the lowering reuses it for the same key); update of one entity with properties is onto a plan
too; parameters the caller bound by name are still copied where a statement runs on another query; a condition with a
text leaf always takes the materialized way of multi-delete / multi-update (the search of the text for the side table
goes); no public expression for a dynamic property before Phase 8; the five tests of the plan's §5 change (approved);
`RealignQualifier` was already removed in Phase 4.

### Phase 6 — LINQ

**Goal:** `ExpressionCompiler` produces nodes; `QueryableEntityProvider` reads through result-column
descriptors; boolean normalisation is the generator's.

Must pass unchanged: all `Entity/Linq` tests and the LINQ tests of geo, JSON and dynamic
properties. The internal tests that compare compiler output text (`LinqUnit`, `LinqExtension`)
are kept passing by keeping a text view of the compiled expression available to them; if that
proves impractical, they go on the list for NG (§1.2).

**Acceptance:** full tier green; transitional-node count of `Linq/` is 0.

*Deviations approved by NG with the Phase 6 plan (2026-12-19):* the text of LINQ queries is the generator's (parentheses
by precedence, the generator's value names); the `Entity/Linq` text tests change with it, each changed pattern proven
equivalent by a tree comparison of the SQL (`PHASE_6/PHASE_6_PLAN.md` step 1); `LinqUnit` is rewritten onto the nodes
instead of keeping a text view; the translations of booleans that decide rows stay in the compiler, the normalisation
of a condition used as a value is the generator's.

### Phase 7 — SQL parser, OData, FTS, instance lock, generic accessor

**Goal:** the remaining consumers build nodes; their own string renderers (`GetStrExpression` in the
SQL-parser runners and in OData) are deleted.

Steps (independent of each other): SQL-parser runners translate CodeDom to the model (correlation
name = source; fixes `KNOWN_BUGS.md` item 4 and the self-join case); OData translation, values
instead of pasted literals, count as a clone; FTS; instance lock (`LinuxSeconds` call, NULL,
literals); generic accessor (`WhereParamPrefix` assignment dropped).

Must pass unchanged: `Gehtsoft.EF.Db.SqlDb.Sql.Test` (197), OData (51), FTS, instance lock (12),
generic accessor tests. The characterization test that pins `KNOWN_BUGS.md` item 4 asserts only that
the Code DOM is built, so it keeps passing; the fix is proven by a new test.

**Acceptance:** full tier green; transitional-node count in the library is 0 (only tests may still
reach it through the string API).

### Phase 8 — Tests moved to the expression API (by permission)

**Goal:** no test uses the API that Phase 9 removes, while that API still works.

- 24 test files use it today. The builder-alias uses are concentrated in `Entity/Query/SelectQueries.cs`
  (37), `Entity/Query/ConditionBuilder.cs` (23), `SqlDb/SqlQueryBuilder/Select.cs` (20) and
  `Entity/Query/QueryiesOnDb_Infrastructure.cs` (12); `Raw(` has 89 uses in 5 files.
- The phase plan is mostly the list of §1.2: every test, the proposed new form, and for tests whose
  only subject is the removed API (`QueryNamesTest`, `RawSqlQueryBuilderTest`, …) the proposal to
  delete them. Nothing is edited before NG approves the list.
- Each moved test must pass on the branch with the string API still present.
- If NG keeps some tests on the removed API, Phase 9 keeps that API (internal or obsolete) or the
  scope of Phase 9 is reduced; this is decided at the Phase 8 gate.

**Acceptance:** a search of the test projects for the removed members (design §11.3) finds only
the tests NG approved for deletion.

### Phase 9 — Removal, cleanup, documentation, release

Steps:
1. Generator switches from transitional names to its own aliases; `QueryNames`,
   `QueryNameResolver`, placeholder resolution in `SqlDbQuery`, the Oracle `HasPlaceholders` check
   and the transitional node deleted. Oracle statement cache applies to builder texts again.
2. The string API of design §11.3 deleted, as far as the Phase 8 gate allowed; tests approved for
   deletion deleted; `InternalsVisibleTo` added for OData; model types made
   internal where they still are not.
3. Leaf renderers absorbed from `SqlDbLanguageSpecifics` into the generators (design §9.5).
4. Injection protection reduced to `GetQuery(string)` (design §12).
   With the text leaves gone, a statement of an entity plan gets only the parameters the caller bound by name that its
   compile writes, not all of them (the select of matched keys of a multi-update receives the value of
   `AddUpdateColumn<T>` today; Phase 5 gate, moved here by NG 2026-12-19).
5. Documentation: `EF.md`, `skill/SKILL.md`, the docgen sources and the XML doc comments of every
   changed public member (with the docgen skill and `CLAUDE/WRITING-DOC-COMMENTS.md`).
6. `ENTITY_WHERE_PROBLEM.md` marked solved and archived; `KNOWN_BUGS.md` item 4 moved to "Fixed".
7. Version 1.11: a new `<version id="1.11.0">` entry in `nuget/config.xml` and `version.proj`.
8. Full tier, corpus diff, benchmark, coverage, Sonar, `test-net11.bat`.

**Acceptance:** all of §2 green; structural checks: no `QueryNames`, no transitional node, no
`Replace` / `Substring` / `IndexOf` / `StartsWith` on SQL text in the library outside `SqlDbQuery`
plumbing; NG review; merge to `master`.

## 4. Decisions for Gate 1 (all answered by NG, 2026-12-17)

1. **`master` during the work:** frozen, no changes at all until the branch is merged (§1.1).
2. **Names visible in `ReadOneDynamic` and `Field(name)`:** kept exactly as today: the explicit
   alias when given; no `AS` for a plain column without an alias (the database returns the column
   name); `column1`, `column2`, … for any other expression, numbered as today. Phases 2 and 4 check
   it (unchanged names in `ReadOneDynamic` tests).
3. **Benchmark:** BenchmarkDotNet in a separate project that is not packaged (§2.4).
4. **MariaDB connection:** `mariadb@25` (renamed from `mysql@25` in the local configuration).
   The plan assumes all six connections stay reachable for the whole work.

## 5. Risks

| Risk | Mitigation |
|---|---|
| A spike shows the design does not hold | stop criterion of Phase 0 |
| Silent behaviour change hidden behind "equivalent SQL" | existing tests unchanged (§1.2); corpus diff classes reviewed per gate |
| Many existing tests depend on internals, and every change needs permission | default is to keep the internal working; requests batched per phase, not per commit |
| Phase 2 is large: every DML builder and five drivers move at once | the transitional node keeps callers working; the phase plan splits it into commits per builder and per driver, each green on the fast tier |
| Multi-statement commands behave differently per driver (seen before with dynamic properties) | packaging is in the Phase 0 spike; full tier after every packaging change |
| Performance regression | benchmark gate from Phase 2 on |
| Documentation lags behind the API | Phase 9 does not close without `EF.md`, `skill/SKILL.md` and docgen updated |
