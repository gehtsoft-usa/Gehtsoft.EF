# Phase 0 — Baseline, harness, spike (plan, DRAFT)

*Drafted 2026-12-17; approved and carried out the same day. Status: **done, awaiting the gate to Phase 1** (§7). Part of `../PLAN.md` (approved,
Gate 1). The rules of `../PLAN.md` §1 apply, in particular §1.2: existing tests are not changed
without NG's explicit permission; new tests go into new files.*

## 1. Goal

Before any production code changes:

- everything needed to show that the rewrite is equivalent exists and has captured its baseline
  (test results per connection, SQL corpus, schema snapshot, benchmark, coverage);
- the three riskiest points of the design are tried on real databases, with a verdict for each.

## 2. Scope

**Production code changes (all of them):**

1. `SqlDbQuery`: an internal static observer, called in `Prepare()` with the query, its
   connection type, the command text **before** placeholder resolution (the text keeps the
   `{__ef_…}` tokens, which makes normalisation exact) and the bound parameters. It is null unless a test sets it; the cost
   when null is one comparison.
2. `Gehtsoft.EF.Db.SqlDb/Attributes.cs`: `InternalsVisibleTo` for `Gehtsoft.EF.Db.SqlDb.Sql.Test`
   (to set the observer) and for `Gehtsoft.EF.Benchmark` (to measure the build path without a
   database, and LINQ compilation).

Nothing else in the libraries changes in this phase.

**New, not packaged projects:**

- `Gehtsoft.EF.Benchmark` — BenchmarkDotNet console (§3, step 5).
- `Gehtsoft.EF.QueryModel.Tools` — console with the corpus and snapshot comparison commands
  (§3, steps 3 and 4).

Both go into a "tools" solution folder, have `IsPackable=false`, and are not listed in
`nuget/config.xml`.

**New test code**, in new files only: `Gehtsoft.EF.Test/QueryModel/` and
`Gehtsoft.EF.Db.SqlDb.Sql.Test/QueryModel/`.

**Existing tests to change: none.** No existing file of either test project is edited. The
assembly-level attribute that names the running test is declared in a new file.

## 3. Steps

### Step 1 — Branch

- Create `query-model` from `master` at `091f3ad` (or later, if only planning documents were added),
  push it to `origin` with upstream tracking. From here on, every commit goes to the branch.
- This plan and the phase documents are committed to the branch.

### Step 2 — Baseline test results

- Run both test projects with all six connections enabled (`mssql@25`, `oracle18@25`, `pgsql@25`,
  `sqlite-file`, `mariadb@25`, `mysql8@25`), with the TRX logger, Release build.
- Output under `TestResults/query-model/baseline/` (git-ignored).
- A small command of the tools project turns the TRX files into a table per connection: passed,
  failed, skipped, duration. A theory's display name carries the connection name, which is how a
  result is attributed to a connection; tests without a connection go to a "no connection" row.
- Result committed as `PHASE_0/BASELINE.md`: the table, the list of tests failing on the branch
  point with their messages, and the wall time of each run (it decides how often the full tier can
  run later).

### Step 3 — SQL corpus recorder and diff

Recorder (new files in both test projects):

- The running test is taken from xUnit v3's `TestContext.Current` at the moment a command is sent
  (the test display name, or the test class while a class fixture is set up). The recorder is
  installed by a module initializer in a new file. *(As built; the plan first proposed an
  assembly-level before/after attribute, which turned out unnecessary.)*
- The recorder is active only when the environment variable `EF_SQL_CORPUS` names an output
  folder; otherwise it does nothing, so normal runs are unaffected.
- One JSON-lines file per test project. Each line: test display name, connection type, order of the
  command within the test, raw command text, and the **parameters** of the command. Commands sent
  outside a test (fixture set-up) get the name of the test that triggered the fixture.
- A parameter is recorded with its name as bound (before placeholder resolution, so it matches the
  tokens in the text), its `DbType`, its direction, and whether the bound value is null. The value
  itself is **not** recorded: tests bind generated data (times, GUIDs), and the corpus must stay
  deterministic. This catches a value bound to the wrong parameter, with the wrong type, or a
  parameter that appeared or disappeared (NG, 2026-12-17).

Diff (tools project, command `corpus-diff <baseline> <current> <report.md>`):

- Normalises each command: `{__ef_<kind>N}` tokens renamed by kind and order of first appearance
  within the command, with the same renaming applied to the parameter names; whitespace collapsed;
  keywords upper-cased. Parameters are compared as a set of (normalised name, `DbType`, direction,
  is-null). An extension point is left for
  the generator's own alias and parameter names (decided in Phase 1, used from Phase 9).
- Pairs commands by test name and order; reports, per test, commands added, removed and changed,
  and groups identical changes so that one class of change is reviewed once.

Determinism check — part of this step's acceptance:

- The baseline corpus is captured from consecutive runs of the same commit. `corpus-diff` between
  them must be empty. *(As built: the first two runs differed because tests react to what the
  previous run left in the databases; the second and third were identical. So a gate runs the suite
  twice and compares the second run — `BASELINE.md`.)* Any difference (generated values, timestamps, ordering) is either removed by a
  normalisation rule or the affected tests are listed as excluded, with the reason, in
  `PHASE_0/BASELINE.md`.

Commands sent only by builders whose text is never executed (most `DummySqlConnection` AST tests)
do not reach `SqlDbQuery`, so they are not in the corpus. Those tests check the SQL structure
themselves.

### Step 4 — Schema snapshot

`Schema()` returns only column names on every driver, and `GetTableIndexes()` returns name,
columns, expression / unique / primary flags. That is not enough to prove that DDL is equivalent,
so the snapshot has its own catalogue reader.

- **Entities:** Northwind (scope `northwind`) plus a new set of entities, in a new file, scope
  `qm_snapshot`, built to cover every DDL feature once: autoincrement primary key, nullable and
  not-null foreign keys, unique and sorted columns, default values (string, integer, real, date),
  every `DbType` the drivers map, a composite index, a functional index with `ExcludeFor`, a JSON
  column with a JSON index, a geometry column with a spatial index, a dynamic-properties side
  table, a view.
- **Creation:** through the public path applications use, `CatalogEntityController.UpdateTables`
  (`CreateEntityController` is obsolete and only passes through), then the objects are dropped.
  The catalogue tables the controller creates for itself are part of the snapshot too.
- **Reader** (new test code, one implementation per driver, using the catalogue of each
  database): tables and views; columns with type, length, precision, scale, nullability and
  default (as text, whitespace-normalised); primary key; foreign keys with target and nullability;
  unique constraints; indexes with columns or expressions; Oracle sequences; spatial metadata
  (SpatiaLite `geometry_columns`, Oracle `USER_SDO_GEOM_METADATA`, the spatial indexes of each
  driver). Names generated by the database itself (for example MSSQL `PK__…` constraint names) are
  replaced by a placeholder.
- **Modes:** a new test class, a theory over the connections, active only when
  `EF_SCHEMA_SNAPSHOT` is `capture` or `compare` and `EF_SCHEMA_SNAPSHOT_DIR` names a folder.
  `capture` writes one JSON file per connection; `compare` reads it back and fails with a readable
  difference.
- The six baseline snapshots are small and contain no secrets; they are committed under
  `PHASE_0/schema/`.
- Same determinism check as the corpus: capture twice, compare, no difference.

### Step 5 — Benchmark

Project `Gehtsoft.EF.Benchmark` (BenchmarkDotNet, `net10.0`, Release only), references
`Gehtsoft.EF.Db.SqlDb`, the SQLite driver and `Gehtsoft.EF.Northwind`.

Five queries on Northwind:

| Name | Query |
|---|---|
| `SelectById` | `GetSelectOneEntityQuery<Order>(id)` |
| `SelectJoinWhere` | `SelectEntitiesQuery<OrderDetail>` (whole tree) with two conditions and an ORDER BY |
| `SelectTreeAggregate` | `SelectEntitiesQueryBase<Order>` with a join, GROUP BY and an aggregate |
| `UpdateByCondition` | `MultiUpdateEntityQuery<Product>` with a SET and a condition |
| `LinqProjection` | `Where` + `OrderBy` + projection into an anonymous type |

Two groups:

- **Build:** from creating the query object to the final command text, including the placeholder
  resolution `SqlDbQuery` does at execute; no database round trip. Uses the internals made visible
  in §2.
- **Execute:** the same five against an in-memory SQLite database seeded with a small Northwind,
  end to end (build, execute, read all rows).

Output: BenchmarkDotNet's markdown export, committed as `PHASE_0/BENCHMARK_BASELINE.md` with the
machine, OS and runtime. Later gates compare on the same machine only.

### Step 6 — Coverage baseline

- `coverage.bat` (dotnet-coverage) on the branch point with all connections.
- `PHASE_0/COVERAGE_BASELINE.md`: line and branch coverage per assembly for `Gehtsoft.EF.Db.SqlDb`,
  the five drivers, `Gehtsoft.EF.Db.SqlDb.OData`, `Gehtsoft.EF.Db.SqlDb.Sql`, `Gehtsoft.EF.FTS`,
  and separately for the folders that the rewrite replaces (`QueryBuilder/`, `EntityQueries/`,
  `Linq/`).
- The Sonar project `EntityFramework` is analysed once on the branch point, so later gates have a
  "new code" reference.

### Step 7 — Spikes

Throw-away code in `Gehtsoft.EF.Test/QueryModel/Spike/` (new files): a minimal node set and
renderer, just enough for each question, run through `GetQuery(string)` and the existing binders.
Deleted at the end of the phase; the findings stay in `PHASE_0/SPIKE.md`.

**Spike A — result columns survive copying.**
A select of `Order` with three result columns, bound by a `SelectQueryResultBinder` that holds the
original column objects. A "lowering" pass copies the select and inserts a join and a column at
the front; a "rewrite" pass copies it again and adds a hidden column at the end. The compiled
ordinals are mapped back through the origin links and given to the binder.
*Success:* on SQLite and MSSQL every property is read from the right column and the hidden column
is never read. *Stop:* the mapping needs knowledge of a pass's internals, or a pass has to keep
the original objects instead of copying.

**Spike B — boolean normalisation.**
Cases: a bool column as a condition; `NOT` over it; a comparison as a projected value; a bool
column compared with a comparison; `NOT` over a comparison; a condition inside `CASE`. One rule,
driven by one capability ("a boolean is a value"), true for SQLite, PostgreSQL, MySQL and MariaDB,
false for MSSQL and Oracle. Rendered and run on SQLite, MSSQL and Oracle; rows compared with
results computed in C#.
*Success:* every case returns the right rows on all three with the single rule. *Stop:* a case
needs a dialect-specific exception that the rule cannot express.

**Spike C — DDL packaging.**
One create-table operation: autoincrement key, a string column with a default value, a JSON column
with a JSON index (its path is a quoted literal). Rendered once; packaged for Oracle (one PL/SQL
block, each statement inside `EXECUTE IMMEDIATE '…'`, quotes doubled once by packaging) and for
MySQL 8 and MariaDB (several statements in one command, and one command per statement).
*Success:* the created objects read back by the snapshot reader of step 4 exactly as when created
by today's `CreateTableBuilder` for the same descriptor. *Stop:* a statement has to be rendered
differently because of the context it is packaged into.

A spike that hits its stop criterion ends the phase early: the design is changed and re-approved
before Phase 1 (`../PLAN.md`, Phase 0).

### Step 8 — Close

- Spike code deleted; `PHASE_0/SPIKE.md` holds, per spike: what was built, the result per
  database, the verdict, and any change of the design it implies.
- Full tier run once more on the branch head; the result must equal `BASELINE.md` (the observer
  and the new test files change nothing).

## 4. Order and dependencies

```
1 branch ─┬─ 3 recorder ─┐
          ├─ 4 snapshot ─┼─ 2 baseline run (one run captures results, corpus and snapshot) ─┐
          ├─ 5 benchmark ┤                                                                  ├─ 8 close
          └─ 6 coverage ─┘                                                                  │
          7 spikes (independent, after 1) ──────────────────────────────────────────────────┘
```

The baselines of steps 2, 3, 4, 5 and 6 are all taken from **one commit**: the branch point plus
the observer, the new test files and the tool projects, and nothing else. Its hash is written in
`BASELINE.md`.

## 5. Acceptance (Gate to Phase 1)

- `PHASE_0/BASELINE.md`, `BENCHMARK_BASELINE.md`, `COVERAGE_BASELINE.md`, `SPIKE.md` and
  `schema/` committed on the branch.
- Corpus and snapshot determinism checks pass (or the exclusions are listed and justified).
- The full tier on the branch head gives the same results as the baseline.
- No existing test file changed (`git diff --stat 091f3ad -- Gehtsoft.EF.Test Gehtsoft.EF.Db.SqlDb.Sql.Test`
  shows only added files).
- All three spikes succeed, or the design change they require is approved.
- NG approves the gate.

## 6. Risks

| Risk | Mitigation |
|---|---|
| xUnit v3 does not accept a before/after attribute at assembly level | fallback through a test framework extension, still in new files (step 3) |
| The corpus is not deterministic (test order, generated values) | determinism check; normalisation rules or listed exclusions |
| Catalogue readers differ a lot between drivers | one reader per driver; the snapshot compares only what every reader produces for its own driver, never across drivers |
| A full-tier run is slow | measured in step 2; the phase plans of later phases size their per-step checks by it |
| The spikes grow into a premature Phase 1 | each spike has a fixed question, a success and a stop criterion; its code is deleted |

## 7. Outcome (2026-12-17)

| Step | Result |
|---|---|
| 1 Branch | `query-model` from `091f3ad`, pushed |
| 2 Baseline results | no failures on any connection; `BASELINE.md` |
| 3 Corpus | recorder and `corpus-diff`; deterministic between consecutive runs; two tests excluded with reasons (`corpus-exclusions.txt`) |
| 4 Schema snapshot | catalogue readers for the five engines and SpatiaLite; deterministic; `schema/` |
| 5 Benchmark | `BENCHMARK_BASELINE.md` |
| 6 Coverage | `COVERAGE_BASELINE.md`. **Sonar not run** — needs NG's decision (below) |
| 7 Spikes | all three succeeded; `SPIKE.md`; one detail of `DESIGN.md` §9.2 corrected |
| 8 Close | spike code deleted; existing test files untouched (`git diff --stat 091f3ad` on both test projects shows only added files) |

Open for the gate: **Sonar**. If the server cannot analyse branches separately (Community Edition), an
analysis of `query-model` replaces the analysis of `master` in the project `EntityFramework`. Options:
a separate Sonar project key for the branch, or analysing `master` only, as a baseline, now.
