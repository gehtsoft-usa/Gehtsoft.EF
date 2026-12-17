# Phase 0 — coverage baseline

*Captured 2026-12-17 from binaries built at the baseline commit `3daae35`, Release, all six
connections. `dotnet-coverage collect` over each test project, XML format; the two reports merged by
line (a line counts as covered if either project covers it).*

```
dotnet-coverage collect "dotnet test Gehtsoft.EF.Test\Gehtsoft.EF.Test.csproj -c Release --no-build" -f xml -o coverage-ef-test.xml
dotnet-coverage collect "dotnet test Gehtsoft.EF.Db.SqlDb.Sql.Test\Gehtsoft.EF.Db.SqlDb.Sql.Test.csproj -c Release --no-build" -f xml -o coverage-sql-test.xml
```

Line coverage of the libraries the rewrite touches, and of the folders it replaces:

| Scope | Lines covered | Lines | Coverage |
|---|---:|---:|---:|
| Gehtsoft.EF.Db.MssqlDb | 473 | 503 | 94.0% |
| Gehtsoft.EF.Db.MysqlDb | 374 | 412 | 90.8% |
| Gehtsoft.EF.Db.OracleDb | 553 | 594 | 93.1% |
| Gehtsoft.EF.Db.PostgresDb | 367 | 401 | 91.5% |
| Gehtsoft.EF.Db.SqlDb | 7551 | 8359 | 90.3% |
| Gehtsoft.EF.Db.SqlDb.OData | 897 | 1070 | 83.8% |
| Gehtsoft.EF.Db.SqlDb.Sql | 4986 | 6067 | 82.2% |
| Gehtsoft.EF.Db.SqliteDb | 550 | 633 | 86.9% |
| Gehtsoft.EF.FTS | 282 | 297 | 94.9% |
| Gehtsoft.EF.Db.SqlDb/QueryBuilder/ | 1284 | 1356 | 94.7% |
| Gehtsoft.EF.Db.SqlDb/EntityQueries/ (without Linq/) | 3193 | 3541 | 90.2% |
| Gehtsoft.EF.Db.SqlDb/EntityQueries/Linq/ | 1070 | 1207 | 88.6% |
| Gehtsoft.EF.Db.SqlDb/SqlLanguageSpecifics.cs | 217 | 237 | 91.6% |

## Sonar

The branch is analysed into a **separate project, key `EF`** (NG, 2026-12-17), so that it does not
replace other analyses. The way `sonarqube.bat` runs it, with `/k:"EF"` and the test results written to
`TestResults/query-model/sonar/` (the bat file deletes all of `TestResults`).

First analysis: commit `a8dbe7c` (the end of Phase 0), 2026-12-17, analysis `7ada9426-7ff0-4aec-aba7-092ca74b9280`.

| Measure | Value |
|---|---:|
| Quality gate | OK |
| Coverage | 87.9% |
| Line coverage | 89.7% |
| Lines of code | 35 681 |
| Bugs | 16 |
| Vulnerabilities | 6 |
| Code smells | 148 |
| Security hotspots | 0 |
| Duplicated lines | 2.1% |

These are the numbers every later gate starts from. The project's new-code definition points at this
analysis (set 2026-12-17 at NG's request), so "new code" on later gates means everything changed since
the start of the rewrite. `EF` is now the main Sonar project of the library; `EntityFramework` no longer
exists on the server.
