# Phase 9 — Removal, cleanup, documentation, release (plan)

*Drafted 2026-12-20. Status: **approved by NG 2026-12-20**, with decisions 1–8 as recommended and the changes of §5 to the existing tests. Part of `../PLAN.md` (approved, Gate 1). Phase 8 gate
approved by NG 2026-12-20, with the list of what this phase removes (`../PHASE_8/PHASE_8_PLAN.md` §10, row 7). The rules
of `../PLAN.md` §1 apply; in particular §1.2: existing tests are not changed without NG's explicit permission; new tests
go into new files. Nothing is coded before NG approves this plan.*

## 1. Goal

`../PLAN.md` Phase 9: the transition ends. After the phase:

- the library writes no SQL text from text: no transitional node (`SqlTransitionalText`), no name placeholders
  (`QueryNames`, `QueryNameResolver`, the resolution in `SqlDbQuery`), no text subquery, no text prefix of a CTE;
- the public string API of `../DESIGN.md` §11.3 (as amended at the Phase 8 gate) is gone, with the tests NG approved
  for deletion (`D`); the tests tied to the placeholders (`D9`) and to the renderers (`R9`) are moved;
- the leaf renderers of `SqlDbLanguageSpecifics` live in the generators (design §9.5);
- injection protection is reduced to `GetQuery(string)` (design §12);
- `EF.md`, `skill/SKILL.md`, the docgen sources and the XML comments describe the new API; version 1.11.0.

Then the branch is ready for NG's review and the merge to `master`, which only NG decides.

## 2. Scope

### 2.1 What the probe showed (2026-12-20, scratch worktree, not committed)

The naming switch of `../PLAN.md` step 1 was tried first: the own naming of the generator turned on by default, the
rest of `HEAD` (`d12fbf9`) unchanged, the full tier on all connections.

| Run | `Gehtsoft.EF.Test` failed | `Sql.Test` failed | Cause |
|---|---:|---:|---|
| Own naming only | 646 of 5549 | 35 of 244 | ~570: the library itself still writes an alias as text, which the own naming leaves unresolved (`entityN.id` unknown); the rest: tests that read names |
| + the auto-join as column references | 201 | 1 | see below |

The cause of most failures is one line: the automatic join of `QueryWithWhereBuilder.AddTable` writes its `ON` through
`Raw($"{entity.Alias}.{column}")`. The library still has text of its own, so **the naming cannot change before the
library stops writing text**, and a caller's `Raw(GetAlias(…))` breaks the same way: the public string API cannot
outlive the switch. Hence the order of §4, which differs from `../PLAN.md` (decision 1).

The 201 of the second run (names `t0` / `qmp0` as Phase 1 planned):

- **The library's text again** (13 tests, all six connections): a correlated subquery names the outer table by its
  alias text (`QueryiesOnDb_*` `…_ConnectedSelect`, `Resultset_Query`, `Where_Query`, `AdvancedSelectTest.QueryInWhere`,
  `Legacy.EntityTests`, `Select.Where_Subquery` …), and GROUP BY compared by text (PostgreSQL: a column "must appear in
  the GROUP BY clause"). Step 1 and step 2 scope; no test change.
- **Existing tests that read names: 68**, in five files: `Entity/Linq/LinqUnit` 24, `SelectCompiler` 20, `LinqExtension`
  11 (all through the helper `Entity/Tools/StringAssertionsExtension`, whose `@n`, `@p`, `@w` match the placeholder
  syntax `{__ef_entityN}`, `@{__ef_qmpN}`), `Entity/Query/ConditionBuilder` 11 (through `AliasOf`, i.e. `SourceName`),
  `SqlDb/SqlQueryBuilder/Select` 2 (`From_TwoTables_NoJoin` compares with `SourceName`; `Where_Subquery` is the
  correlated case above). `SourceName` returning the name the generator writes and the three patterns of the helper
  cover all 68 (§5).
- **Branch tests: 30** in 15 files (the old forms of `QueryAsSourceTests`, texts with `t0` in the facade and writer
  tests, the four golden files); adjusted and reported (rule 5).
- `Legacy/BsonSerializerTests` 3: a time-zone difference of the scratch worktree, not of the naming (they pass in the
  same run of the gate); checked again in step 3.

The probe also showed that the corpus tool normalises the placeholder names (`<ENTITY0>`, `<gp0>`) but not names the
generator writes itself: all 9797 changed commands came out `different`.

### 2.2 The library's own text (census at drafting, from the tagged build of the Phase 8 gate)

198 uses of members of §11.3 in the library projects. Most go with the members themselves (a removed member built on
another one). The ones that are consumers and must move first:

| Where | What | Becomes |
|---|---|---|
| `QueryWithWhereBuilder.AddTable` (auto-join) | `On.Raw("alias.col").Eq().Raw("alias.col")` | `On.Property(col, entity).Eq().Property(col, other)` |
| `SelectEntityQueryBuilder` (3) | result column names `{entity.Alias}_{column}` | the name from the source in the writer (decision 3) |
| `ConditionEntityQueryBase`, `EntityQueryWithWhereBuilder` | `InQueryName.Alias`, `GetAlias` under `GetReference` | the reference object (Phase 4 decision 7) |
| `DynamicPropertiesPlanner` | `from.Alias = owner.Target.TransitionalName` | the source |
| `SelectEntityTreeQueryBuilder`, `SelectEntitiesQueryBase`, `HierarchicalSelectQueryBuilder` | `QueryNames`, `ResolveNames` | names of the compiled command |
| `OracleSqlGenerator` | `nextval` as transitional text | a node of its own (sequence value) |
| `UpdateQueryBuilder`, `ConditionBuilder`, `EntityQueryConditionBuilder`, `ConditionEntityQueryBase`, LINQ `ExpressionCompiler` | a subquery of a text-only builder as text; the MSSQL CTE prefix of a text subquery | nothing: the only text-only builders are `RawSqlQueryBuilder` and `ParameterGroupQueryBuilder`, both removed |
| `SqlGenerator` (GROUP BY completion) | compares the rendered text | structural comparison (Phase 2 decision 3) |
| `InsertQueryBuilder`, `UpdateQueryBuilder` | `SetColumnValueExpressions`, `AddUpdateColumnExpression` | removed with them |
| `ConditionEntityQueryBase`, `EntityOperationPlan` | `CopyParametersFrom`, `WhereParamPrefix` | only the parameters a statement writes (`../PLAN.md` step 4) |

The renderers of design §9.5 (`GetSqlFunction`, `GeometryFunction`, `GeometryPredicate`, `JsonExtract`, `FormatValue`,
`ParameterInQueryPrefix`, `TableAliasInSelect`, the block texts …): about 80 uses in `SqlGenerator`, its DDL part, the
driver generators and the builders, plus 38 driver overrides of them.

### 2.3 Earlier deferrals collected here

| From | Item | Here |
|---|---|---|
| Phase 2 decision 3 | GROUP BY by text | step 2 |
| Phase 3 decision 1 | `MssqlTableDdlBuilder` (minimal public) | step 4 |
| Phase 3 decision 5 | `forDdl` of `JsonExtract`; the builder factories non-virtual | step 4 |
| Phase 3 decision 4, Phase 4 decision 4 | the schema controllers on DDL operations | decision 7 |
| Phase 4 decision 4 | the generated-key style and the statement kind from `CompiledCommand` (no `IsInsert` text sniffing) | step 3 |
| Phase 4 decision 7 (NG) | `GetReference` returns the resolved reference; `.Alias`, `GetAlias` go | step 2 |
| Phase 5 gate (NG) | a statement of a plan gets only the parameters its compile writes | step 5 |
| Phase 7 decision 1 | `TransitionalNodeCountTest` at 0 (the facades and Oracle `nextval`) | steps 1–2 |
| Phase 8 gate (a), (b) | the mock set-up of `SqlDb/SqlQueryBuilder/ConditionBuilder.cs`; `PrepareQueryCalled` | decisions 4, 5 |
| `PLAN.md` step 6 | `KNOWN_BUGS.md` item 4 | already under "Fixed" (Phase 7); only `ENTITY_WHERE_PROBLEM.md` is left |

### 2.4 Out

- Anything not in §11.3 or §9.5; MongoDB; the Code DOM of the parser.
- The `[Obsolete]` members not about text (`CreateEntityController`, `SelectQueryTypeBinder`, `MD5HashCreator`,
  `MongoQuery.Reset`).
- The merge to `master`: NG's decision after the gate.

## 3. Rules

1. §1.2 of `../PLAN.md`: an existing test changes only as §5 says and only after NG approves that line. A line that
   cannot be done as approved stops and goes to NG with the reason.
2. The `D`, `D9`, `R9` rows approved at the Phase 8 gate are the permission for those tests: `D` are deleted with their
   member, `D9` / `R9` move keeping their assertions (only the means change), as in Phase 8 rule 2.
3. **The corpus is the oracle at every step.** Steps 1, 2, 4, 5: what the database tests send is the same, or equivalent
   by the tool, against the corpus of step 0 (the tests deleted in step 2 show as missing, nothing else). Step 3: every
   command is the same or a rename (decision 2): equivalent by the tool once the names are normalised.
4. Each step leaves the full tier green and is committed on its own; the counters of §6 hold their rows both ways, so a
   step removes its rows and nothing comes back.
5. New tests go into new files. Branch tests may be adjusted; each is reported in the outcome.
6. Public API that goes is removed without an `[Obsolete]` stage (NG 2026-12-18); the 1.11 release notes list it.

## 4. Steps

### Step 0 — Measures and safety net

- **Corpus tool:** names the generator writes itself (the aliases and value names of decision 2) are normalised like
  the placeholders, so a pure rename is `same` / `equivalent`; new tests of the tool for it.
- **`LibraryTextCountTest`** (new, `QueryModel/`): per library project, holds to a table the uses of what this phase
  removes from the library: `SqlTransitionalText`, `QueryNames` / `QueryNameResolver` / `ResolveNames`,
  `TransitionalName` / `TransitionalPrefix`, the members of §11.3 used inside the library, and `Replace` / `Substring` /
  `IndexOf` / `StartsWith` on SQL text outside the `SqlDbQuery` plumbing (`../PLAN.md` acceptance). Each step removes
  its rows; the gate asserts the table empty. `TransitionalNodeCountTest` and `EntityStringApiCountTest` are held to 0
  and then deleted with what they count (they are branch tests).
- `RemovedApiTestUseCountTest` keeps its table: step 2 removes the `D` rows, step 3 the `D9`, step 4 the `R9`; the
  gate asserts only `kept` rows are left.
- Corpus baseline: one run of the full tier with `EF_SQL_CORPUS`, kept in `TestResults/query-model/phase9/`.

### Step 1 — The library stops writing text (names still transitional)

The consumers of §2.2: the auto-join, the result column names (decision 3), references instead of aliases, the
dynamic-property planner, the tree select, Oracle `nextval` as a node, `QueryNames` out of the entity read path.
The string API still exists and still works (it is the caller's text now, nothing of the library's). Corpus: the same
(rule 3); this is the last step where it is byte for byte.

### Step 2 — The string API goes

The members of §11.3 except the renderers (step 4), `QueryNames` (step 3) and `SuppressScalarProtection` (step 5);
`RawSqlQueryBuilder`, `ParameterGroupQueryBuilder` and with them every text-subquery branch; `GetReference` returns the
reference (`.Alias`, `GetAlias`, `IInQueryFieldReference.Alias`, `QueryBuilderEntity.Alias` go);
`SqlTransitionalText`, `ConditionBuilder.Text`, `TransitionalPrefix` / `ITransitionalPrefixTarget`; GROUP BY compared
by structure. Tests: the `D` rows deleted; the mock set-up of decision 4; the branch tests of the old forms
(`QueryAsSourceTests`, the mocks of Phase 8 step 6). `QueryTableDescriptor` loses its text (decision 5).
Corpus: the same, except the deleted tests (missing).

### Step 3 — The generator's own names

`SqlNamingMode.Transitional` goes, the generator names sources and values itself (decision 2); `QueryNames`,
`QueryNameResolver`, `SqlDbQuery.ResolveNames` and the placeholder resolution, Oracle's `HasPlaceholders` check (the
statement cache applies to builder texts again), `TransitionalName` of the sources. The internal `SourceName(n)` of
Phase 8 returns the name the generator writes. The statement kind and the generated-key style come from
`CompiledCommand`. Tests: the `D9` rows; the tests of §5 that read names, as NG approves them; the benchmarks stop
calling `QueryNameResolver` (they measure the same path without the resolution).

### Step 4 — Renderers into the generators (design §9.5)

The members of the right column of §9.5 leave `SqlDbLanguageSpecifics` and become internal members of the generators;
the driver overrides move to the driver generators; `forDdl` goes; the builder factories become non-virtual;
`MssqlTableDdlBuilder` goes. Tests: the `R9` rows move to the internal renderers (same assertions).

### Step 5 — Injection protection and parameters

Design §12: `ContainsScalar` on builders, the bypass entry points and `SuppressScalarProtection` go;
`ProtectFromScalarsInQueries` applies to `GetQuery(string)` only (its tests, `SqlInjectPolicy.Override`, `InsertRun`,
`UpdateRun`, use it there and stay). A statement of an entity plan gets only the parameters its compile writes
(`../PLAN.md` step 4; the 95 commands of the Phase 5 gate that bind an unused value go to 0, measured by the corpus).

### Step 6 — Documentation

`EF.md`, `skill/SKILL.md`, the docgen sources (`doc1`), and the XML comments of every changed public member (docgen
skill, `../../WRITING-DOC-COMMENTS.md`). The new public members of Phases 4–8 (`SqlExpressions`, `AddTable(AQueryBuilder,
…)`, `SqlExpressions.Geometry`, the expression overloads) get their pages; the removed ones lose theirs.

### Step 7 — Release

`../../ENTITY_WHERE_PROBLEM.md` marked solved and archived. Version 1.11.0: a new `<version id="1.11.0">` entry at the top
of `nuget/config.xml` (the user-visible changes, the removed API, and that `CommandText` is now the text sent, with no
placeholders: 1.10.1 announced `QueryNames.Resolve`) and `VersionMajor` in `version.proj`.

### Step 8 — Gate

Full tier twice (EF.Test, Sql.Test), schema snapshot, corpus against step 0 (rule 3), benchmark, coverage and Sonar,
`test-net11.bat`, the structural checks of §6. NG reviews; the merge to `master` only on NG's word.

## 5. Existing tests to change (needs NG's explicit approval, test by test)

Beyond the `D` / `D9` / `R9` rows already approved at the Phase 8 gate, the probe (§2.1) finds these existing files:

| File | Tests | Why | Change (step) |
|---|---:|---|---|
| `Entity/Tools/StringAssertionsExtension.cs` (helper) | — (callers: `LinqUnit` 24, `SelectCompiler` 20, `LinqExtension` 11) | `@n`, `@p`, `@w` are regular expressions of the placeholder syntax | the three patterns match the generator's names (`entity(\d+)`, `@qmp(\d+)`, `\w+`); no caller changes (step 3) |
| `SqlDb/SqlQueryBuilder/ConditionBuilder.cs` (class `Condition`) | its tests through the constructor | the `GetAlias` set-up of the mock (decision 4) | the set-up gives a column as a node (step 2) |
| `SqlDb/SqlQueryBuilder/Select.cs` | `HierachicalSelectCore_IdOnly`, `_Complete` | only if decision 5 takes the alternative | the `PrepareQueryCalled` line goes |
| `Entity/Query/ConditionBuilder.cs`, `SqlDb/SqlQueryBuilder/Select.cs` (13) | — | read names through `SourceName` (Phase 8) | none: `SourceName` returns the generator's name (library, step 3) |

With decision 2 as recommended nothing else; with the alternative (`t0`), the helper patterns differ but the list is the
same (the probe ran with `t0`).

## 6. Measure of the phase

1. `LibraryTextCountTest`: **0** rows (no transitional node, no placeholders, no removed member, no text operation on
   SQL outside `SqlDbQuery`).
2. `RemovedApiTestUseCountTest`: only `kept` rows.
3. Corpus per step (rule 3): 100 % same or equivalent; step 2 adds only `missing` for the deleted tests; step 5 removes
   the unused bound values.
4. The public surface: a list of the public types and members removed, checked against design §11.3 (and §11.0: only
   `SqlExpr` / `SqlExpressions` of the model public).

## 7. Acceptance

- `../PLAN.md` Phase 9: all of §2 green; no `QueryNames`, no transitional node, no `Replace` / `Substring` / `IndexOf`
  / `StartsWith` on SQL text in the library outside `SqlDbQuery` plumbing.
- The full tier twice, the schema snapshot, `test-net11.bat`; the numbers of §6; benchmark and Sonar as at the gates.
- NG's review; the merge to `master` on NG's word.

## 8. Decisions for NG

1. **Order of the steps** (deviation from `../PLAN.md`, which has the naming switch first). *Recommendation:* the
   library's own text first (step 1), then the string API (step 2), then the names (step 3), as §2.1 shows the switch
   cannot come first. *Alternative:* none that keeps the tier green between steps.
2. **The generator's own names.** Phase 1 decision 3 chose `t0`, `t1` … and `qmp0` …. Today the resolver turns the
   placeholders into `entity0`, `entity1` …, `qmp0` …, `cte0`, `hier0` (numbered in the order they first appear in the
   text). *Recommendation:* the generator writes those same names, numbered the same way, so the text sent stays what it
   is today: the corpus stays the same, the tests that read names change only through the helper of decision 8, and the visible names of the entity
   result columns (`entity0_id`, decision 3) stay. Where the generator cannot number in the order of the text (a prefix
   written after the body), the tool's normalisation of step 0 accepts the rename. *Alternative:* `t0` / `qmp0` as
   planned in Phase 1: shorter names, but every command's text changes, and the tests of §5 change with it.
3. **The names of the entity result columns** (`{alias}_{column}`, read back by the entity read path). With decision 2
   as recommended they stay `entity0_id` …; the writer gives them from the source instead of the alias text.
   *Alternative* (with `t0` naming): `t0_id` …, a visible change for anyone who reads an entity select's reader by name.
4. **The mock set-up of `SqlDb/SqlQueryBuilder/ConditionBuilder.cs`** (Phase 8 gate, point a): the `GetAlias` set-up of
   the `IConditionBuilderInfoProvider` mock in the constructor of class `Condition` goes with `GetAlias`; its tests stay.
   *Recommendation:* permission to rewrite the set-up so the provider gives a column as a node (the tests' assertions
   unchanged). *Alternative:* delete the tests that need it.
5. **`QueryTableDescriptor` and `PrepareQueryCalled`** (Phase 8 gate, point b). *Recommendation:* taking the descriptor
   keeps preparing the query (it is how the result columns get their types), so `Select.HierachicalSelectCore_IdOnly` /
   `_Complete` do not change. *Alternative:* the descriptor is built without preparing, and the two assertions change.
6. **`BuilderLayout`** (the builders' old spacing of UPDATE and INSERT, `SET a=@p`, `( a, b)`), a transitional option
   that existing tests compare. *Recommendation:* keep it as the layout of the builder facades (not transitional in
   meaning: it is spacing, no names), and drop the word "transitional" from it; nothing changes. *Alternative:* the
   generator's layout everywhere, and the tests that compare the old spacing change (listed in §5 if chosen).
7. **The schema controllers on DDL operations** (design §13; deferred by Phases 3 and 4). The DDL text is already the
   generator's; moving the controllers from the DDL builders to operations changes nothing that is sent.
   *Recommendation:* leave them on the public DDL builders (which stay) and drop the item. *Alternative:* move them in
   step 3.
8. **The helper `Entity/Tools/StringAssertionsExtension`** matches the placeholder syntax, which is gone after step 3
   whatever the names. *Recommendation:* permission to change its three patterns (§5); its 55 callers do not change.
   *Alternative:* change the expected patterns of the 55 tests one by one.

## 9. Risks

- **Numbering in text order** (decision 2): the generator must give names in the order they appear in the final text,
  also when a part is written before another one it follows (the MSSQL `WITH` prefix, Oracle's hierarchy). A test per
  dialect pins it against the resolver's numbering while both exist (step 3, before the resolver goes).
- **A column named after a source of another statement** (step 1 keeps the source a column was named after through a
  copy or a clone, so the text stays): in the corpus of step 1 no command has such a name whose source is not a source of
  the same command (0 of the 7009 commands with entity-named columns), so step 3 can name the column after the clone's
  own source.
- **A condition or column rendered alone** (`Where.ToString()`, `SourceName(n)`, the `@n` of the helper) must get the
  name the source has in the whole statement, not a number of its own fragment; the names are given over the statement
  and the fragment reads them (Phase 8 risk, the same).
- **Texts glued by a caller**: two builder texts put into one `GetQuery(string)` had distinct placeholders; with the
  generator's names both may say `entity0`. The string API that did this is gone; noted in the release notes.
- **Removing public API breaks consumers** outside the repository: NG checked (2026-12-18) that the string API is not
  used; `QueryNames.Resolve` was announced in 1.10.1 notes and goes in 1.11 (release notes).
- **The parameter copy** (step 5) changes which values a statement binds; a caller who binds a name only one statement
  of a plan uses must still reach it. The corpus shows each removed binding.
- **Documentation drift**: three sources (EF.md, SKILL.md, docgen) describe the removed members; step 6 greps them for
  every removed name.

## 10. Outcome

| Step | Commit | Result |
|---|---|---|
| 0 | `9e8feb4` | Corpus tool: the names of decision 2 (`entity0`, `cte0`, `hier0` as sources; `qmp0`, `leq0`, `auto0_1`, `treeroot0` as generated parameters) are a rename of the placeholders, in `corpus-diff` and in the equivalence check; new `Tools/OwnNamesNormalisationTests` (11). New `LibraryTextCountTest`: the census of 67 rows in five kinds (node 14, names 10, transitional 15, string API 17, text on SQL 11), held both ways, plus 23 rows kept with their reason (text that is not SQL, the protection of `GetQuery(string)`, the parser's `ReferenceName`). Full tier with `EF_SQL_CORPUS` into `TestResults/query-model/phase9/step0`: EF.Test 5551 passed (15 skipped), Sql.Test 244. Corpus against the Phase 8 gate (run 2), new tool: Sql.Test 664184 same, nothing else; EF.Test 86387 same, 0 changed, 0 extra, 330 missing: `PRAGMA TABLE_INFO(NW_*)` of `CatalogParityTest` on `sqlite-file` only (the catalog reads every table of the file; in the Phase 8 gate run 2 `CatalogParityTest` read `nw_cat` before any test of that run created it, so the tables were left in the file by the run before; step 0 started with a file without them and created them later in the run: state of the database file, not of the code). This corpus is the baseline of rule 3. |
| 1 | `27851c5`, tests of the nodes in the next commit | The library writes no text of its own where the model has a node: the auto-join `ON` by column references (`QueryWithWhereBuilder.AddTable`); `Reference(IInQueryFieldReference)` gives the column node of the library's references (`GetReference` of a query, `InQueryName`), the text only for a reference implemented outside the library; the columns of an entity read named after their source (`SqlResultColumn.NamedAfter`: `<source>_<column>`, a copy or a clone keeps the source the name was made from, so the text stays; `SelectQueryBuilderResultsetItem.Alias` reads the column's name); Oracle's `nextval` a node of its own (`SqlSequenceValue`, rendered by the Oracle generator, refused by the others). New `Model/LibraryNodesOfStep1Tests` (10: the automatic join, a reference of a query and of an entity query are column nodes with no text in the statement; the sequence node; the names after a source). Branch tests adjusted: `TransitionalNodeCountTest` Oracle 1 → 0; `LibraryTextCountTest` node −1 (Oracle), string API −4 (`ConditionBuilder` 23 → 22, `QueryWithWhereBuilder` 11 → 8), transitional +1 (`SqlStatements`: the name after a source reads the source's transitional name until step 3). Left for later, with the reason: `DynamicPropertiesPlanner` `from.Alias = …TransitionalName` to step 2 (it keeps the public `QueryBuilderEntity.Alias` equal to the source while the string API that reads it exists); `QueryNames` out of the entity read path (`DynamicNames`' `ResolveNames`, the `treeroot`, `hier`, `auto` placeholders) to step 3 (the compiled names hold placeholders until the generator names, and only `SqlDbQuery` resolves them; no interim resolver). Full tier with the corpus (`TestResults/query-model/phase9/step1`): EF.Test 5557 passed, 15 skipped, 1 failed (`RemovedApiTestUseCountTest`: the new test read the resultset `.Alias`; it reads `Column.Name` now, the measures 130/130 green); Sql.Test 244. Corpus, compared exactly (`TestResults/query-model/phase9/rawdiff.py`: the raw text with only the placeholder numbers renamed, and the parameters) and by `corpus-diff`: against the Phase 8 gate run 2, EF.Test 86717 and Sql.Test 664184 the same, nothing changed, missing or extra; against step 0 the same plus the 330 `pragma table_info(nw_*)` of the Northwind tables now in the SQLite file. The baseline of the next steps is this corpus (`phase9/step1`), which starts with the Northwind tables in the file as the Phase 8 gate did. No existing test changed. |
| 2 | `ec41bc0`, comments in the next commit | In two parts. **2a** (the library's last text paths, found by a census: a throw in the text node's constructor, the full tier run once, `TestResults/query-model/phase9/step2-census`): a correlated column of an outer entity query is the outer source's column node (`ConditionBuilder.ColumnExpression`), the ORDER BY of a union names its column (`UnionQueryBuilder`), the geometry subquery predicate a subquery node. Full tier (`phase9/step2a`): corpus byte for byte the same as step 1 (EF.Test 86717, Sql.Test 664184); one branch test failed, `SelectFacadeTests.AColumnOfAnotherQuery_StaysText` (a `D` row: the column is a reference now). **2b** the removal: the members of §11.3 but the renderers, `QueryNames`, `CopyParametersFrom` / `WhereParamPrefix` and the scalar checks (steps 3–5); `RawSqlQueryBuilder`, `ParameterGroupQueryBuilder` (`GetParameterGroupBuilder`), every text-subquery branch (`TransitionalSetSubquery` of MySQL included), the compatibility classes of Phase 8 decision 7 (`ConditionEntityQueryBaseBackwardCompatibility` and the two HAVING / WHERE ones); `GetReference` returns the reference (`IInQueryFieldReference` has no member; `GetAlias`, `QueryBuilderEntity.Alias`, `InQueryName.Alias`, `IEntityInfoProvider.Alias` gone); `SqlTransitionalText`, `ConditionBuilder.Text`, `SqlSelect.TransitionalPrefix`, `ITransitionalPrefixTarget`; GROUP BY completed by structure only; `QueryTableDescriptor` named `(query result N)` and refused by `AddTable` (decision 5: taking it still prepares the query); `DynamicPropertiesPlanner` without `from.Alias`. Public behaviour that changes (each refused where text was taken before): `Parameter("")`, `Parameters()` with no or an empty name; `Query(builder)`, `AddUpdateColumnSubquery` and the geometry subquery with a builder without a statement (insert, update, delete); a comparison without its second side (`InvalidOperationException` when the condition is read); a column of a table not in the query (`NoTableInQuery`, also in the single-table builders, which wrote its text before); `AddToResultset(AggFn, alias)` but for COUNT; an `IInQueryFieldReference` made outside the library. Tests: the `D` rows of step 2 deleted (existing: `Entity/Query/ConditionBuilder` 3, `Legacy/SqlInjectionTests.SqlInjectionPrevention`, `SqlInjectPolicy` 3, `BasicQueryTests.T2_2_SqlInjectionProtectionInUpdate`, `RawSqlQueryBuilderTest`; branch: 17), the mock of decision 4 (`SqlDb/SqlQueryBuilder/ConditionBuilder.cs`, the provider gives `SqlColumnRef`; assertions unchanged); branch tests adjusted: the mocks of `ConditionFacadeTests` and `GateFixesTests`, `ConditionFacadeTests` (a column is a node; EXISTS over a select; the unknown operation throws when the condition is read; the open group with a structured condition), `GateFixesTests.AGroupOfOneCondition_WithANameOnly_*` (a structured first condition), `ExpressionApiShapeTests` 2 to `Having` (Phase 8 decision 7), the text-node tests of `RenderTests` 1, `TransitionRulesTests` 6 (GROUP BY by text, the prefix), `SqlExprTests` (its builder of the node), `LibraryNodesOfStep1Tests` (no node to look for); `TransitionalNodeCountTest` deleted with the node; `EntityStringApiCountTest` 6 → 5 and 1 → 0; `LibraryTextCountTest` 44 rows lowered or gone (node 0; string API left: the scalar checks and the parameter copy of step 5); `RemovedApiUses.txt` 51 `D` rows gone, one `kept` (the new test that `AddTable` refuses a query's descriptor). New `Facades/StringApiRemovalTests` (8, the refusals above and the correlated column as a reference). Full tier with the corpus (`phase9/step2`): EF.Test 5498 passed, 15 skipped, 0 failed; Sql.Test 244. Corpus against step 1 (`rawdiff.py` and `corpus-diff`): Sql.Test 664184 the same; EF.Test 86597 the same, 0 changed, 0 extra, 120 missing, exactly the commands of the two deleted DB tests (`SqlInjectionPrevention`, `ADeleteByATextLeaf_*`). The comments of two existing geometry test files (`GeometryValueWrapTest`, `GeometryRoundTripSupport`) named the removed value expressions: they name `SetColumnValue` / `AddUpdateColumn` now (NG 2026-12-20, comments only). NG: the mock of decision 4 may be changed again in step 3 if the generator's names need it. Left: the `doc1` pages of the removed members (step 6). |
| 3 | `73687da` | The generator names sources and values itself: a source takes the name its builder prefers (`entity0`, `entity1` … in the order the builder adds its tables; a single-table builder the table name) unless another node of the command has it, else its kind numbered (`entityN`, `hierN`, `cteN`); the sources of the statement's own FROM have theirs before anything is written; values are `qmpN` per command. A text on its own (a condition's `ToString`) writes a source in no scope by its preferred name. `SourceName(n)` is the name the last command gave the source (an embedded builder's: the outer command's), else the preferred one. Removed: `QueryNames`, `QueryNameResolver`, `SqlDbQuery.ResolveNames` and the resolution, `SqlNamingMode`, `TransitionalName`/`Tree`/`Step`; `treeroot0` and `auto0_` are fixed names. Kind and key style from `CompiledCommand`: `IsInsert` of a builder's command is its kind (a caller's text still by its start); the binder, when not told, reads a key when the command says it returns one. **Deviation:** Oracle's client statement cache stays off for builder texts (a flag set where the library puts a builder's text into a query, not `HasPlaceholders`): with the placeholders gone the 3a run had ORA-24449 after a table was recreated, the reason the cache was off. Tests: D9 rows moved, `QueryNamesTest` D rows deleted, the helper's 3 patterns (decision 8), the decision-4 mock re-pointed (`PreferredName`, NG allowed), branch tests renamed `t0`→`entity0` etc., 3 golden files re-recorded (renames only), 12 new tests (`OwnNamesTests`). Run `phase9/step3`: EF.Test 5500 passed / 15 skipped, Sql.Test 244. Corpus vs step2, resolved as the server got it: Sql 664172 same + 12 renamed, EF 86387 same + 210 renamed, nothing else; the rename is the alias order (builder order, not first appearance in the text), column names unchanged; `corpus-diff`: 11 "different" are its normalisation of `{hier}tree`, byte-identical. |
| 4 | `e3d6185` | The renderers of §9.5 are internal members of the generators (`SqlGenerator.Leaves.cs` and one per driver): `GetLogOp`, `GetSqlFunction`, `JsonExtract`, `GeometryFunction`, `GeometryPredicate`, `GeometryColumnDDL`, `FormatValue`, the block and terminator members, `ParameterInQueryPrefix`, `TableAliasInSelect`, `SelectRequiresLimitWhenOffsetIsSet`, with the OGC helpers and the driver helpers they use; the 38 driver overrides moved to the driver generators; the builders reach them as `Specifics.Generator`. `forDdl` gone (every caller passed `false`; Oracle keeps that branch). `GetOp` gone instead of moved: it only checked the operation in `ConditionBuilder` (its text was dropped) and held the four text operations the census allowed until this step; the check is `Enum.IsDefined` (an unknown operation still throws `UnknownOperator`; IN / EXISTS without the right side now throws the "misses a side" `InvalidOperationException`). `CloseLogOp`, `GetAggFn` had no use and are gone. MySQL `AppendColumnSrid` is `protected internal` (the generator calls it). The 14 builder factories of `SqlDbConnection` are non-virtual (signatures unchanged); `MssqlTableDdlBuilder` deleted. The public interface of the builders is unchanged. Tests: the `R9` rows moved with the same assertions (`GeometryRenderTest`, `GeometryDdlGenerationTest` — the two spatial-index tests read the generator's `DdlSteps`, `LanguageSpecificsTypeTests` 2, `SqlDbConnectionTest` 1); the dummy dialect's geometry overrides in a new `DummyDbGenerator`; NG allowed removing the two factory overrides of `DummySqlConnection` (no test expected their throws); `EntityTextGoldenTests.DialectConnection` lost its override (it built what the base builds); comment of `SqlFunctionNowTest` re-pointed; `RemovedApiScanner` does not count `Generator.X`, `base.X` and `internal override` (branch test); `RemovedApiUses.txt` 26 `R9` rows gone; `LibraryTextCountTest` the operator renderer row gone, the kept PostgreSQL JSON path row follows its file. Run `phase9/step4`: EF.Test 5500 passed / 15 skipped, Sql.Test 244. Corpus vs step 3, exact: Sql 664184 same; EF 86225 same, 0 changed, 0 extra, 372 missing — all the catalog's schema reads of the three FTS tables (`CatalogParityTest`, `Legacy` schema tests, `SchemaTest`; the tables were not in the databases at that point of this run): state of the databases, not of the code. Left: `GeoFunctionRequest` / `GeoPredicateRequest` stay public with only internal consumers (NG to decide). |
| 5 | `aeb0e36` | The builders take no text, so nothing of theirs is checked for string literals: `ContainsScalar` leaves the builders (the aliases and alias prefixes of `AddToResultset`, the parameter names of `Parameter`, `Parameters`, `AddUpdateColumn`, the text of an embedded subquery in `Query`, `AddToResultset(query)` and `Embed`), and `AQueryBuilder.SuppressScalarProtection` / `IConditionBuilderInfoProvider.SuppressScalarProtection` go; `ProtectFromScalarsInQueries` applies to `GetQuery(string)` only (its doc says so). **The names a caller gives are checked by the model instead, whatever the policy** (new `SqlNames`, design §12): a result column name (constructor of `SqlResultColumn`) is a letter or `_`, then letters, digits, `_` and `$` (OData names `Product$$$name`); a parameter name (constructor of `SqlParam`) the same with an optional `@` / `:` prefix. A census over the full tier (`phase9/step5-census`, logging every name outside `^[@:]?[A-Za-z_][A-Za-z0-9_]*$`) found only the OData `$` names. The embedded subquery is still prepared (decision 5). A subquery whose text holds a literal of the library (a JSON path) was refused before and is accepted now. **Parameters:** a statement of a plan binds the caller's parameters its compile names (`SqlDbQuery.BindParametersItUses`), `Embed` those its statement holds (`SqlParam` nodes); the writer records a caller's parameter name in every compile, a text-only one too (the readers of the compiled parameters take only the values). `CopyParametersFrom`, `WhereParamPrefix`, `NextParam` gone. A census showed `Embed` does carry values (`treeroot0` of a tree select, a LINQ subquery's `ttl`), so it binds, filtered, not nothing. **NG 2026-12-21:** `GeoFunctionRequest` / `GeoPredicateRequest` internal (the question of row 4 closed). The duplicate `Compile Include` of `SqlGenerator.Leaves.cs` (step 4, warning CS2002) removed. Removed public surface of this step: `AQueryBuilder.SuppressScalarProtection`, `IConditionBuilderInfoProvider.SuppressScalarProtection`, `ConditionEntityQueryBase.WhereParamPrefix`, the two Geo request structs. Tests: the `D` row `Parameters.CopyParams` deleted; `GateFixesTests.ParameterNames_*` lost its skip under the policy (branch test); `LibraryTextCountTest` the string API rows gone (0 allowed), the kept prefix row of `SqlQuery.cs` 1 → 3 (the bare name of a parameter); `EntityStringApiCountTest` 5 → 0 and 1 → 0; `RemovedApiUses.txt` only `kept` rows. New `Facades/InjectionProtectionTests` (10). Run `phase9/step5`: EF.Test 5509 passed / 15 skipped, Sql.Test 244. Corpus vs step 4, exact: Sql 664184 same; EF 86181 same, 43 changed, 1 missing (the deleted `CopyParams`); the 43 (`dropped.py`) have the same text and lose only parameters absent from it — the caller's `Name` / `Score` that a multi-update with dynamic properties copied to the select of matched keys (8 tests); none lost a used one. Commands that bind a value their text does not use: 98 → 54, none of a plan; the 54 are the tests' own bindings on their own queries (`HierarchicalTests`, `Parameters`, `UpdateBinder`, `DefaultValueInTableColumnTest`) and, on Oracle, the key output parameter `id` of an entity insert-select (2, older than this branch; not a plan). Against step 3 also the 372 FTS schema reads missing, as in step 4 (state of the databases). Checked after the run: no command of the step 5 corpus refers to a parameter it does not bind beyond the 14 of step 4 (MySQL user variables); `treeroot0` is bound where a tree select is embedded; the plan's caller-parameter steps are select, update and delete builders (none text-only after the writer change, none `MultiSqlQueryBuilder`). Follow-up commit: a letter of a name is a letter of a word, not a modifier letter (U+02BC looks like an apostrophe), with its test. |
| 6 | `227c233`, `7f54b3b`, `72d1ceb` | The documentation follows the expression API. doc1 tutorial: the correlated subquery is `.Expression(update.Column(...))` instead of `Raw(GetAlias(...))`; an entity query is a source by `AddTable(query.SelectBuilder, joinType)` instead of `QueryTableDescriptor` (the old example did not compile at the branch point either: `SelectBuilder.SelectQueryBuilder`); the placeholder and `QueryNames` note is gone. New doc1 page of the namespace `QueryModel` under `sql`. `skill/SKILL.md`: Expressions, a query as a source, the SET expression of a mass update instead of `AddUpdateColumnByExpression`, injection protection after step 5 (the policy covers `GetQuery(string)` only), two older examples that did not compile (`AddTable(table, joinType)`, `OrderBy.Add`). `EF.md`: Expressions, an update of many entities by an expression. XML comments of the changed public members: one-line briefs (16 wrapped by the branch), `[c]`/`[clink]` instead of `<see>`/`<c>`, no design references; the 7 broken docgen links fixed (4 of the branch, 3 older ones of the catalog controller); docgen: 0 unknown keys, 0 errors. On NG's request `SqlExpressions.Text(string)`: a text written like `Number`, bound as a string parameter. New `DocumentationExamplesDbTests` (10 theories and 1 fact, 61 runs): every new example on every connection, `Text` with a quote. `public-api-diff.txt`: the public surface of the branch point against now, 14 modifier-only, 354 removed, 68 added. QueryModel, count and removed-API tests: 1092 passed, 15 skipped, 0 failed. |
| 6a | `72d1ceb`, `3481cb2`, `d3192a1` | After step 6, on NG's requests. **`72d1ceb`:** NG's decision, the factory of the expressions is the static methods of `SqlExpr` itself (LINQ style): `SqlExpressions` removed without `[Obsolete]` (never released), `SqlExpr` partial (`QueryModel/Nodes/SqlExpr.Factory.cs`), the node members of the same names marked `new`; callers, docs and the API diff follow; the mechanical rename in 15 existing test files (75 occurrences, each diff the rename only) with NG's permission; the branch test `AnExpression_IsOpaque` now requires every static member to be a public factory of `SqlExpr`. **`3481cb2`:** `CLAUDE/QUERY_MODEL/MIGRATION.md`, the mechanical replacements of the removed API for consumer projects (source of a future migration skill) and the survey of Questionnaire, FFL, homeapps.media and the Toolbox (a text search, not a build): media and Toolbox need nothing, Questionnaire 3 lines of `Raw`, FFL the old filter helpers and text conditions and a query as the main source. **`d3192a1`:** the hole the survey found: in 1.10 `QueryTableDescriptor` (a table named by the text of the query) made a query the main source too, Phase 8 replaced only the joined use; now `SqlDbConnection.GetSelectQueryBuilder(AQueryBuilder)` (the query is `Entities[0]`), low-level builders only (NG). The new tests found two older faults, both in 1.10: the condition of an entity query written last was lost when its `SelectBuilder` was embedded by itself (now the builder ends them before it is embedded); SQL Server takes no ORDER BY in an embedded query without a page and Oracle none in the query of IN, EXISTS or a scalar subquery: the generator drops it there (`SqlGenerator.Embedded`, NG's decision); MySQL and MariaDB refuse `LIMIT` in the query of IN: a limit of the server, the test expects the error (NG). Tests: `QueryAsSourceTests` +10, `QueryAsSourceRowsDbTests` +22 on every connection (the commit message says 21). Docs: `SKILL.md`, the tutorial, the migration notes; `public-api-diff.txt` 14 modifier-only, 354 removed, 68 added. Full tier: EF.Test 5732 passed, 15 skipped, 0 failed; Sql.Test 244 passed; docgen 0 unknown keys. |
| 7 | `6672349` | Version 1.11.0 as planned (`version.proj` 1.10.1 → 1.11.0; the question of 2.0.0 for a release that removes public API stays NG's: no 1.10.1 package is in `nuget/`). `nuget/config.xml`: a new first entry `1.11.0`: the object model and the generators (equivalent, not the same text), the removed string API and what replaces it (`SqlExpr` and the expression overloads, `Column`, `GetReference(...).Expression`), the removed members by name, `GetQuery(string)` unchanged, `CommandText` and `builder.Query` the text sent with no placeholders (`QueryNames.Resolve` of 1.10.1 gone), the generator's names, the name checks, a change after compile or embedding throws, a query as a source (`AddTable(query, …)`, `GetSelectQueryBuilder(query)`), the dynamic-property changes (no projection first, `NOT` treats an absent property as NULL, plans), the fixes of phases 4–9 (INSERT … SELECT, `ReadOneDynamic`, the last condition of an embedded `SelectBuilder`, ORDER BY of an unpaged subquery on SQL Server and Oracle, a condition as a value and a boolean condition on SQL Server and Oracle, the SQL parser's self-join and auto join, OData `in`, string keys and `$count`, the FTS cleanup), Oracle paging. `CLAUDE/ENTITY_WHERE_PROBLEM.md` marked solved (by Phase 5, with its commits) and moved to the local archive `archive/CLAUDE/1.11.0` (git-ignored), as 1.9.7 archived its documents; the references to it in the plans, the design and two test comments stay as history. Release build clean. |
| 8 (gate) | `7ea6454` (§6.1 table), `7aa0547` (skill, docs), `fa692de` (Sonar fix) | Measured: `7ea6454` (the full tier, corpus, schema, `test-net11.bat`, benchmark and the first Sonar analysis, on its Release / Debug build; `7aa0547` after it changes only docs). **Version:** NG kept 1.11.0 ("Оставляем 1.11"), as step 7 set it. **Measure (§6).** 1: `LibraryTextCountTest`, the table of the step **empty**; the second table (`gKept`) holds what stays by decision: `7ea6454` moved there the one row left, `text|SqlQuery.cs` (`IsInsert` of a caller's own text via `StartsWith("INSERT ")`: the text the caller passes to `GetQuery(string)`, not the library's), 3 → 4 (a branch test, adjusted). No `QueryNames`, `SqlTransitionalText`, `TransitionalName` or `{__ef_` in the library. 2: `RemovedApiUses.txt`, only `kept` rows (11; the entity `Value(object)` with a string, a member that stays). 3: corpus below. 4: `public-api-diff.txt` (branch point `091f3ad` against step 6a): modifier only 14, removed 354, added 68, as recorded at steps 6 and 6a. The 354 removed checked against design §11.3 by a script (`public-api-removed-check.md`): 184 in a row of §11.3 by name (72 of them the `[Obsolete]` compatibility extensions, 42 the driver DDL subclasses and `TableDdlBuilder`); 74 the string renderers of the specifics (§11.3 last row, §9.5) with their argument types `GeoFunctionRequest` / `GeoPredicateRequest`; 37 driver overrides of the `Get…Builder` methods, the members stay public on `SqlDbConnection`; 50 protected members of the builders that wrote text (fields, `Build…`, `Handle…`, `TransformSubquery`, `NextParam`, `NextAlias`: §11.0, a builder is not subclassed outside); 9 not in §11.3 by name: FTS `Params`, `BindTo`, `QueryParameter` (Phase 7 decision 4) and `QueryBuilderEntity.Expression` / `SetJoin(type, string)`, the text of a join `ON` (removed with the string API at step 2, in `MIGRATION.md`); unclassified 0. **Existing tests:** the 36 existing test files changed since `091f3ad` (35 changed, 1 deleted: `RawSqlQueryBuilderTest`) are each in a row approved by NG: the `D` / `D9` / `R9` rows of the Phase 8 gate, §5, decisions 4 and 8, the two `DummySqlConnection` overrides of step 4, the `SqlExpressions.` → `SqlExpr.` rename of 6a (15 files). **Full tier twice** (`phase9-gate/run1`, `run2`): `Gehtsoft.EF.Test` 5732 passed, 15 skipped, 0 failed, both runs; `Sql.Test` 244 passed, both runs. **Corpus.** run2 is byte for byte run1 (`Gehtsoft.EF.Test` 90278 commands, `Sql.Test` 664184). Against step 5, exact: `Gehtsoft.EF.Test` same 86224, changed 0, missing 0, extra 4054: the new tests of 6a (`QueryAsSourceRowsDbTests` +2788) and `DocumentationExamplesDbTests` (894), the FTS schema reads (`fts_objects` / `fts_words` / `fts_words2objects`, the state of the database, as at steps 4 and 6) and `Legacy.EntityTests.TestEntities*`, whose count of commands varies with `new Random(DateTime.Now.Ticks)` (two runs of the Phase 8 gate commit differ, 170 / 188); `Sql.Test` same 664184, nothing else. Against step 0 (rule 3, `corpus-diff`): `Gehtsoft.EF.Test` same 86212, changed 54, missing 121, extra 4012; the changed are the dynamic-property multi-updates of step 5 (the unused values gone) and the hierarchical commands of the step 3 normalisation (byte-identical since, through the exact chain step 3 → 4 → 5 → gate); the missing are only the tests deleted by `D` rows (`ADeleteByATextLeaf`, `SqlInjectionPrevention`, step 2; `CopyParams`, step 5); `Sql.Test` identical. **Schema snapshot:** identical on all 7 connections. **`test-net11.bat`** (`DOTNET_ROLL_FORWARD=LatestMajor`, runtime 11.0.1): `Gehtsoft.EF.Test` 5732 passed, 15 skipped, 0 failed; `Sql.Test` 244 passed. **Benchmark** (one full run, then Build and Execute again) against the Phase 0 baseline: Build `SelectById` 13.34 / 13.09 µs (−27 / −28 %), `SelectJoinWhere` 21.99 / 22.78 (−28 / −25 %), `SelectTreeAggregate` 2.98 / 2.96 (−13 %), `UpdateByCondition` 1.73 / 1.75 (+1.6 / +2.9 %), `LinqProjection` 12.75 / 12.27 (−89 / −90 %); Execute `SelectById` 68.0 / 64.0 (−4 / −10 %), `SelectJoinWhere` 1364.0 / 1328.3 (+2.9 / +0.2 %), `SelectTreeAggregate` 66.1 / 65.9 (0 %), `UpdateByCondition` 16.9 / 17.0 (+0.3 / +0.6 %), `LinqProjection` 45.0 / 45.3 (−79 %). Against the Phase 8 gate every number is lower (Build −9 … −33 %, Execute −0.6 … −12 %); nothing over 10 %, so no A/B run. **Coverage and Sonar** (project `EF`): the first analysis failed the quality gate on 7 new issues: S4035 on the second partial declaration of `SqlExpr` (the factory of 6a; suppressed as on the first, the base of the nodes cannot be sealed), SYSLIB1045 ×4 and CA1875 in `QueryAsSourceTests` (generated regexes now), CA1845 in `LibraryTextCountTest` (span-based `Concat`) — `fa692de`. New code coverage 91.8 %; of the library 254 of 5228 new lines uncovered (95.1 %); the code of 6a (the `Embedded` overrides of MSSQL and Oracle, `SqlRewrites.WithoutOrderUnlessPaged`, the `BeforeEmbed` path, the new `SelectQueryBuilder(specifics, source)`) has no uncovered line; the uncovered lines of the files it touched are of Phases 2, 4, 8 and 9 step 2 (argument checks, `ResetResultset`, `MapInsert` of the rewrites, the MSSQL paging fallback without a key). Second analysis (`fa692de`), with its full tier (`Gehtsoft.EF.Test` 5732 passed, 15 skipped; `Sql.Test` 244 passed): quality gate **OK**, 0 new issues, new code coverage 91.8 %. **Skill:** the packaged `skill/SKILL.md` and the standalone `gehtsoft-ef-skill` repository checked against 1.11 (every C# example compiled against the 1.11 assemblies), the examples that did not compile fixed, a chapter "Upgrading code to Gehtsoft.EF 1.11" added (`7aa0547`; the standalone repository `986f190`, pushed on NG's word); `MIGRATION.md`: `Having.Property(aggFn, entity, column)`, `SqlExpr.Exists/In/Subquery` take a builder, `AddWhereGroup` → the `OpBracket` of `AddGroup`. **After the gate, on NG's decision (`IsInsert`):** the one text operation left on a caller's text was the guess of `SqlDbQuery.IsInsert` (`StartsWith("INSERT ")`), read only by `UpdateQueryToTypeBinder` when called without `insert`; no call does that with a text (the one call without it, `Legacy/CreateAndDropTests`, runs a builder's insert), nor any consumer project. NG: the argument is required, the guess goes. `BindAndExecute` / `BindAndExecuteAsync` take `bool insert`; `SqlDbQuery.IsInsert` and `IDbQuery.IsInsert` removed (`EntityQuery.IsInsert` stays); the existing test `Legacy/CreateAndDropTests.cs` passes `true` in its two calls (NG's permission, 2026-12-21: "Да, разрешаю"); branch tests: `OwnNamesTests` loses its `IsInsert` asserts and the test of `ReadsGeneratedKey` (removed), `LibraryTextCountTest` `gKept` of `SqlQuery.cs` 4 → 3; `MIGRATION.md`, `DESIGN.md` (binders), release notes 1.11.0, the upgrade chapter of both skills, `public-api-removed-check.md`; docgen 0 errors. Measured at `8306260`: the full tier twice (`run3` with the corpus, and the Sonar run): `Gehtsoft.EF.Test` 5731 passed (the branch test of `ReadsGeneratedKey` gone), 15 skipped, 0 failed; `Sql.Test` 244 passed; corpus `run3` against `run1`: `Sql.Test` same 664184; `Gehtsoft.EF.Test` same 89963, changed 0, extra 0, missing 315, all schema reads of the catalog and legacy tests (`fts_*` tables and the column reads of MSSQL per table: the state of the database, as at steps 4 and 6) and the random count of `Legacy.EntityTests`; Sonar quality gate **OK**, 0 new issues, new code coverage 91.8 %. **For NG:** the review of the phase; the merge to `master` on NG's word. |
