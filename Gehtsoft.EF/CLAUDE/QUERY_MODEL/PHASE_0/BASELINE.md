# Phase 0 — baseline test results and SQL corpus

*Captured 2026-12-17 on the branch `query-model`.*

## Baseline commit

`3daae35`: the branch point `091f3ad` plus, and nothing else:

- the internal command observer in `SqlDbQuery` and two `InternalsVisibleTo` entries (`3c32ed3`);
- new test files under `Gehtsoft.EF.Test/QueryModel/` and `Gehtsoft.EF.Db.SqlDb.Sql.Test/QueryModel/`
  (the corpus recorder, the schema snapshot);
- the tool projects `Gehtsoft.EF.QueryModel.Tools` and `Gehtsoft.EF.Benchmark`.

All baselines (results, corpus, schema snapshot, benchmark, coverage) come from binaries built at this
commit, Release.

## Test results

Both test projects, all six connections, three consecutive runs. All three runs: **no failures**.

| Project | Passed | Failed | Skipped | Wall time |
|---|---:|---:|---:|---:|
| `Gehtsoft.EF.Test` | 4497 | 0 | 7 | 4 m 51 s – 5 m 3 s |
| `Gehtsoft.EF.Db.SqlDb.Sql.Test` | 213 | 0 | 0 | 13 – 14 s |

The 7 skipped tests are the new schema snapshot (`SchemaSnapshotTest`), which runs only when its
environment variables are set. There are no failing tests at the branch point.

Per connection (third run, both projects; "(no connection)" are tests without a connection argument,
mostly `DummySqlConnection`, and the SQL-parser tests):

| Connection | Passed | Failed | Skipped | Test time |
|---|---:|---:|---:|---:|
| (no connection) | 2099 | 0 | 1 | 00:01:20 |
| mariadb@25 | 415 | 0 | 1 | 00:00:50 |
| mssql@25 | 422 | 0 | 1 | 00:00:49 |
| mysql8@25 | 415 | 0 | 1 | 00:01:32 |
| oracle18@25 | 445 | 0 | 1 | 00:01:07 |
| pgsql@25 | 450 | 0 | 1 | 00:00:25 |
| sqlite-file | 464 | 0 | 1 | 00:00:19 |

A full-tier run takes about 5 minutes 15 seconds, so it can run at the end of every step that touches a
dialect.

## SQL corpus

| Project | Commands |
|---|---:|
| `Gehtsoft.EF.Test` | 77 869 |
| `Gehtsoft.EF.Db.SqlDb.Sql.Test` | 653 150 |

The SQL-parser corpus is large because every test there seeds Northwind again (about 3 300 inserts);
it is fully deterministic.

### Determinism, and the protocol it implies

- **Run 1 against run 2 differed** in about 3 600 commands of `Gehtsoft.EF.Test`. The cause is state
  left in the databases by the previous run: catalogue parity, legacy update, FTS, schema and
  create/drop tests issue "drop if it exists" commands or skip inserts depending on what is already
  there. Run 1 started after unrelated runs, run 2 after run 1.
- **Run 2 against run 3 was identical** (75 879 commands) once two tests that vary by design are left
  out (`corpus-exclusions.txt`):
  - `Legacy.EntityTests.TestEntities*` generate data with `Random` seeded from the clock;
  - `InstanceLock.LeaseInstanceLockTest.Acquire_Throws_LockTimeout_WhenHeld` retries on a timeout.

**Protocol for every gate:** run the full tier **twice** and compare the corpus of the **second** run
with the baseline corpus, which is run 3 here. Use the exclusions file.

```
set EF_SQL_CORPUS=<folder>
dotnet test Gehtsoft.EF.Test\Gehtsoft.EF.Test.csproj -c Release
dotnet test Gehtsoft.EF.Db.SqlDb.Sql.Test\Gehtsoft.EF.Db.SqlDb.Sql.Test.csproj -c Release
(run both again, then)
dotnet run --project Gehtsoft.EF.QueryModel.Tools -c Release -- corpus-diff <baseline>\Gehtsoft.EF.Test.jsonl <folder>\Gehtsoft.EF.Test.jsonl report.md CLAUDE\QUERY_MODEL\PHASE_0\corpus-exclusions.txt
```

The corpus files are not committed (about 630 MB). They are kept under
`TestResults/query-model/baseline/run3/corpus/` and can be regenerated from the baseline commit with the
protocol above.

## Schema snapshot

Captured with `EF_SCHEMA_SNAPSHOT=capture`, then checked with `EF_SCHEMA_SNAPSHOT=compare` (no
difference). Stored in `schema/`: one file per connection plus `sqlite-spatialite.json`.

```
set EF_SCHEMA_SNAPSHOT=compare
set EF_SCHEMA_SNAPSHOT_DIR=<repo>\Gehtsoft.EF\CLAUDE\QUERY_MODEL\PHASE_0\schema
dotnet test Gehtsoft.EF.Test\Gehtsoft.EF.Test.csproj -c Release --filter FullyQualifiedName~QueryModel.Schema.SchemaSnapshotTest
```

Run it on its own: it drops and recreates the Northwind tables.

Two facts the snapshot shows about today's DDL, recorded so that they are not mistaken for changes later:

- Oracle: a column with a default value is created **nullable** (`NOT NULL` is omitted when a default is
  present), e.g. `qms_main.intvalue`.
- MariaDB ignores the descending direction of an index column (`qms_cmp.created` is `A`); MySQL 8 keeps
  it (`D`).
