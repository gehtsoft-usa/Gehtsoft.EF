# Phase 3 — DDL operations and DDL generators (plan)

*Drafted 2026-12-17. Status: **approved by NG 2026-12-17, with the recommendations of §7 (decisions 1–5; decision 1: the
`MssqlTableDdlBuilder` shim). Gate accepted by NG 2026-12-18.** Part of `../PLAN.md` (approved, Gate 1; Phase 2 gate
approved 2026-12-17). The rules of `../PLAN.md` §1 apply; in particular §1.2: existing tests are not changed without
NG's explicit permission; new tests go into new files.*

## 1. Goal

`CreateTableBuilder`, `DropTableBuilder`, `AlterTableQueryBuilder`, `CreateIndexBuilder`, `DropIndexBuilder`,
`CreateViewBuilder`, `DropViewBuilder` build **DDL operations** of the model (`../DESIGN.md` §10); the dialect
generator turns each operation into an ordered list of statements, and **packaging** turns the list into one command
or one command per statement (`../DESIGN.md` §9.4). `MultiSqlQueryBuilder` (moved here from Phase 2) uses the same
packaging. `TableDdlBuilder` and the 25 driver subclasses of the DDL builders are deleted; their dialect knowledge is
in the dialect generators.

The builders keep their public shape and outputs: `Query` (one text) for create / drop / index / view,
`GetQueries()` (an array of texts) for ALTER, `NeedIndex`, `GetCreateSpatialIndexQueries`,
`GetDropSpatialIndexQueries`. The text may differ in layout only; the objects created in the database must be the same
(schema snapshot, `../PLAN.md` §2.3).

## 2. Scope

**In:** the DDL builders above and `MultiSqlQueryBuilder`; DDL operation nodes, the DDL part of the standard generator
and of the five dialect generators; packaging; deletion of `TableDdlBuilder`, of every driver DDL builder subclass and
of the DDL factory overrides in the driver connections; the `forDdl` argument, the hand-doubled quotes and
`Replace("''", "'")` no longer used.

**Out:**

- **Callers.** `CreateEntityController`, `CatalogEntityController`, `EfPatchProcessor`, the instance-lock table,
  `EntityConnection`, the dynamic-property and FTS table management keep calling the builders (decision 4). The
  command still leaves the builder as text, as in Phase 2.
- **The view body.** `CreateViewBuilder` takes a `SelectQueryBuilder`; its text is put in as it is today (a text
  snapshot, Phase 2 rule 4). The view compiled together with a live select comes with live subqueries in Phase 4
  (decision 2).
- **Alter column.** There is none, on purpose (`../DESIGN.md` §10.1).
- **Moving leaf renderers out of `SqlDbLanguageSpecifics`** (`TypeName`, `FormatValue`, `IndexName`, `JsonExtract`,
  `GeometryColumnDDL`, `PreBlock` …). The DDL generator calls them, as the DML generator does; they move in Phase 9
  (`../DESIGN.md` §9.5). The `forDdl` parameter of `JsonExtract` stays in the public signature until then; nothing
  passes `true` after this phase (decision 5).
- **Virtual factory methods.** Phase 2 deleted the driver overrides of the DML builder factories but left the methods
  virtual. The same here: the driver overrides of the DDL factories are deleted, the base methods stay virtual;
  `GetAlterTableQueryBuilder` changes from abstract to virtual with a default (the test infrastructure overrides it).
  Making the factories non-virtual is one change in Phase 9 (decision 5).

### 2.1 Behaviour changes in this phase

1. **Text layout of DDL.** Statement separators, line breaks and the nesting of Oracle blocks come from one packaging
   routine instead of 30 hand-written ones (§3, rule 3). Same statements, same order, same objects. Named corpus class.
2. **Oracle: a `DateTime` default value inside a create command.** Today the Oracle builder renders string defaults
   already doubled (`''abc''`, because the text sits inside `EXECUTE IMMEDIATE '…'`) but a date default single
   (`DATE '2020-01-01'`), which breaks the PL/SQL string. With quotes doubled by packaging both are right. No existing
   test has a date default. Step 1 confirms the failure on `oracle18@25` with a new test; the change lands with the
   facade switch (step 2), because rendering once and doubling in packaging cannot keep the old fault.
3. Public classes removed: `TableDdlBuilder` (`[DocgenIgnore]`, "Infrastructure class") and the public driver
   subclasses `MssqlCreateTableBuilder`, `MssqlDropQueryBuilder`, `MssqlDropIndexBuilder`, `MssqlDropViewBuilder`,
   `PostgresDropIndexBuilder`, `SqliteAlterTableQueryBuilder`, `SqliteDropIndexBuilder` — and `MssqlTableDdlBuilder`
   unless decision 1 keeps a shim of it. Protected members of the public builders removed (no subclass is left in the
   repository): `CreateTableBuilder.DdlBuilder`, `HandleCompositeIndex`, `HandleCompositeIndexColumns`;
   `CreateIndexBuilder.HandleCompositeIndexColumns`; `DropTableBuilder.AppendDropTable`; `AlterTableQueryBuilder.DdlBuilder`,
   `CreateDdlBuilder`, `Prepare`, `HandlePreDropQuery`, `HandleDropQuery`, `AddColumnKeyword`, `HandleCreateQuery`,
   `HandleAfterCreateQuery`, `HandleCreateGeometryColumn`; the protected fields (`mQuery`, `mDescriptors`, `mTable`,
   `mName`, …) become private.

Nothing else changes behaviour. In particular kept as they are, although they look accidental:

- the single-column index created by ALTER is named `{table}_{column}` by hand while the create path uses
  `IndexName(table, column)` — the same text, since no dialect overrides `IndexName`; one rule after this phase, same
  names;
- on Oracle an autoincrement column added by ALTER gets no sequence (only the create path creates one), but dropping
  it drops the sequence;
- on MySQL a dropped FK column drops `fk_{table}_{column}` for any FK column, self-references included.

**Constraints from existing tests** (they may not change, §1.2):

No existing test derives from a DDL builder, reads a protected member, mocks the block properties of the specifics
or uses `MultiSqlQueryBuilder` or `TableDdlBuilder` by name. What they do depend on:

- `GeometryDdlGenerationTest` constructs `new MssqlTableDdlBuilder(new MssqlDbLanguageSpecifics())` and calls its public
  `HandleGeometryAfterQuery(StringBuilder, ColumnInfo)`: the text must contain `CREATE SPATIAL INDEX`,
  `USING GEOMETRY_GRID`, `BOUNDING_BOX = (-180, -90, 180, 90)`; without a bounding box it throws `FeatureNotSupported`
  (decision 1).
- `SqlDb/SqlQueryBuilder/AlterTable.cs` constructs `new AlterTableQueryBuilder(specifics)` itself (the dummy
  connection's `GetAlterTableQueryBuilder` throws), so that constructor stays and the facade takes its generator from
  the specifics. The tests read `GetQueries()` by count and position (e.g. a sorted FK column: add column, `ALTER TABLE
  t ADD FOREIGN KEY (c) REFERENCES d (id)`, `CREATE INDEX t_c ON t (c)`).
- The standard generator's text (`DummySqlConnection`) is parsed by `SqlTest.g4`: unquoted identifiers, statements
  separated by `;`, a foreign key as a table-level `FOREIGN KEY (c) REFERENCES t (c)` without `CONSTRAINT`, `DROP
  INDEX IF EXISTS t_ix ON t`, `IF EXISTS` on drop table and view, index names `t_column` and `t_name`, single-column
  indexes in column order before composite indexes in declared order.
- `CreateIndexBuilder.Query` is `""` (not null) for an index excluded for the dialect; an unsupported function in an
  index, a JSON column or a geometry column on the dummy dialect throws `EfSqlException` from `PrepareQuery`, not from
  the factory.
- `DbUpdateTests` and `DropCreateTest` run each `GetQueries()` text through `GetQuery(text)` **with scalar protection
  on**, so an ALTER statement (other than a default value or a SpatiaLite / Oracle spatial call, which go through the
  catalogue with protection off) must carry no string literal — the ALTER statements stay bare, without the guarded
  "if exists" forms.
- Each `GetQueries()` text runs alone; drops are idempotent (`DropCreateTest`, `MysqlDropIndexIdempotencyTest`); a
  prepared `Query` is reused (`CreateAndDropTests` runs one drop-view builder twice); `DEFAULT` appears in CREATE
  TABLE and in ALTER ADD; the factories keep their return types (typed locals in `DbUpdateTests`,
  `HierarchicalTests`, `NestedTransactionTests`).
- `GeometryColumnDDL` of the specifics is pinned by exact strings (`GeometryDdlGenerationTest`); it is called, not
  changed. `FormatValue` likewise (`SqlDbConnectionTest`). `JsonExtract` is called with four arguments
  (`LanguageSpecificsTypeTests`), so its `forDdl` parameter cannot be removed without changing that test (decision 5).

Every other DDL test checks only the result in a live database.

**Existing tests to change:** none, if decision 1 takes the shim. Otherwise the two tests of decision 1.

## 3. Rules

1. **Render once, package per context.** A dialect renders a statement with normal quoting, as it would be sent on its
   own. Packaging alone knows whether the statement goes inside a block: on Oracle a DDL statement in a one-command
   script becomes `EXECUTE IMMEDIATE '…'` with every quote of the statement doubled once. No renderer doubles a quote;
   nothing un-doubles one.
2. **An operation is an ordered list of steps.** A step is one statement plus two marks:
   - *dynamic or direct*: every step of a DDL operation is dynamic — on Oracle it runs through `EXECUTE IMMEDIATE`,
     the `USER_SDO_GEOM_METADATA` INSERT and DELETE included, as today; only the sub-texts of `MultiSqlQueryBuilder`
     are direct (statements of the PL/SQL block itself);
   - *errors ignored or not*: the Oracle "drop if exists" is a block with `EXCEPTION WHEN OTHERS THEN NULL`. Every
     other dialect writes "if exists" into the statement text (`DROP … IF EXISTS`, `IF OBJECT_ID(…) IS NOT NULL`, the
     MySQL 8 prepared-statement guard), so nothing of it reaches the executor (`../DESIGN.md` §10.2).
3. **Three packagings, each the one a builder uses today:**
   - *one command* — `Query` of create table, drop table / index / view, create index: the dialect's block around the
     steps (`PreBlock` … `PostBlock`), each dynamic step inside `PreQueryInBlock` … `PostQueryInBlock`, a `;` after a
     step where `TerminateWithSemicolon` says so, steps separated by a line break. `MultiSqlQueryBuilder` is the same
     with direct steps, each followed by `StatementTerminator` (`;` on Oracle too), as today;
   - *one bare statement* — `Query` of create view: no block and no terminator on any dialect, Oracle included, as
     today;
   - *one command per statement* — `GetQueries()` of ALTER and the spatial-index queries: the bare statements, no
     block, no terminator, as today.
4. **Order is kept.** The steps of an operation and the operations of a script come out in today's order (the
   catalogue suite and the ALTER tests read `GetQueries()` in order).
5. **Metadata is the input.** Operations hold `TableDescriptor`, `ColumnInfo`, `CompositeIndex`,
   `SpatialIndexDefinition` as they are; nothing is copied into a parallel structure. The ALTER facade still sets
   `column.Table` when it is null, as today.

## 4. The model and the generator

**Operations** (internal, `Gehtsoft.EF.Db.SqlDb.QueryModel`), statements of the model:

| Node | Built by |
|---|---|
| `SqlCreateTable(table)` | `CreateTableBuilder` (one per table added), the dynamic-property side table |
| `SqlDropTable(table)` | `DropTableBuilder` |
| `SqlAddColumn(table, column)`, `SqlDropColumn(table, column)` | `AlterTableQueryBuilder.SetTable` |
| `SqlCreateIndex(table, index)` | `CreateIndexBuilder`, the spatial-index queries; also inside create table / add column |
| `SqlDropIndex(table, index, ifExists)` | `DropIndexBuilder` (`ifExists`: the guarded form of the dialect); ALTER drop column and the spatial-index queries (bare: MSSQL `DROP INDEX t_c ON t` before a column drop, every spatial-index drop) |
| `SqlCreateView(name, body)`, `SqlDropView(name)` | `CreateViewBuilder`, `DropViewBuilder` |

`SqlIndex` is one definition with three shapes (`../DESIGN.md` §10.1): a single column (the "needs an index" rule), a
composite index (fields as model expressions: a column reference, `SqlJsonValue` for a JSON path, `SqlCall` for a
function, each with its direction), a spatial index (column plus `SpatialIndexDefinition`). `DropIndexBuilder` knows
only a logical name, so a drop may carry a name alone. A composite field may name a column that is not in the
descriptor (today's code falls back to the name as written); such a field gets a `ColumnInfo` that carries only the name
and the table, so the field is still a column reference, not transitional text.

**Generator.** The DDL part lives in the same generator class as the DML part, one per dialect (a partial file per
class), so a dialect is one object obtained from the specifics as today:

```
CompileDdl(operations, packaging) → CompiledScript      (one command, or one per statement)
NeedsIndex(column)                                      the "needs an index" rule (AlterTableQueryBuilder.NeedIndex)
Package(steps, packaging)                               also used by MultiSqlQueryBuilder and RenderBatch
protected virtual: create table, column definition, autoincrement, NOT NULL rule, default value, foreign key,
                   index statement, index fields, spatial index create / drop, geometry column registration,
                   drop table / index / view guards, add / drop column, ADD keyword
```

Index fields are model expressions rendered by the DML part (column references unqualified inside DDL). Default values
are rendered by the generator's own literal renderer, which calls `FormatValue` except on Oracle: Oracle's
`FormatValue` returns string literals already doubled, and an existing test pins that (`SqlDbConnectionTest`), so it
stays as it is and the Oracle DDL generator renders the literal itself. That renderer is the one place a string
literal is written (`../DESIGN.md` §12), so it keeps `FormatValue`'s guards: a string with `'`, `\r` or `\n` is
rejected, a bool is `1` / `0`, a `DateTime` is `DATE '…'`, anything else goes to the base `FormatValue`.
`SqlCommandKind` gets `Ddl`.

**Dialect knowledge that moves** (today → after):

| What | Standard | MSSQL | Oracle | MySQL / MariaDB | PostgreSQL | SQLite |
|---|---|---|---|---|---|---|
| Autoincrement in a column | ` AUTOINCREMENT` | in `TypeName` | `CREATE SEQUENCE t_c …` after the table | ` AUTO_INCREMENT` | in `TypeName` | ` AUTOINCREMENT` |
| NOT NULL | not nullable and not PK | = standard | not nullable and no default (PK too) | not nullable (PK too) | = standard | = standard |
| Foreign key | `, FOREIGN KEY (c) REFERENCES t(pk)` unless self | `CONSTRAINT t_c_fk …` | = standard | `CONSTRAINT fk_t_c …` | = standard | ALTER: inline `REFERENCES`, no constraint |
| Needs an index | sorted, self-FK, or FK where the FK index is not automatic | = standard | (sorted or FK) and not unique and not PK | = standard (FK index automatic) | = standard | standard or any FK |
| Spatial index | not supported | `GEOMETRY_GRID` + bounding box (required) | `USER_SDO_GEOM_METADATA` row + `SPATIAL_INDEX_V2` | `CREATE SPATIAL INDEX` | `USING GIST` | `AddGeometryColumn` (column not inline) + `CreateSpatialIndex` |
| Drop table | `DROP TABLE IF EXISTS` | `IF OBJECT_ID(…, 'U') IS NOT NULL` | drop sequence, SDO metadata, table — each ignoring errors | = standard | = standard | = standard |
| Drop index, guarded (`DropIndexBuilder`) | `DROP INDEX IF EXISTS ix ON t` | `IF IndexProperty(…) IS NOT NULL` | ignoring errors | MariaDB `IF EXISTS`; MySQL 8 prepared-statement guard | `DROP INDEX IF EXISTS ix` | = PostgreSQL |
| Drop index, bare (ALTER, spatial) | — | `DROP INDEX ix ON t` | `DROP INDEX ix` (+ SDO metadata row for spatial) | `DROP INDEX ix ON t` | `DROP INDEX ix` | `DisableSpatialIndex` + drop of the R-tree table |
| Drop view | `DROP VIEW IF EXISTS` | `IF OBJECT_ID(…, 'V') IS NOT NULL` | ignoring errors | = standard | = standard | = standard |
| ALTER: add keyword; drop column | ` ADD COLUMN `; `DROP COLUMN` | `ADD`; drops the column's index and FK constraint first | `ADD`; drops the sequence first | standard; drops `fk_t_c` first | standard | standard; drop column not supported (throws) |
| Package | as is | as is | one block, `EXECUTE IMMEDIATE`, quotes doubled | as is | as is | as is |

## 5. Steps

Each step is a commit (or a few), green on the full tier.

### Step 0 — Operations, packaging, standard DDL

- The nodes of §4, `SqlIndex`, steps and the two packagings; `SqlCommandKind.Ddl`. Equality, freeze; the cloner and
  the rewrites pass DDL through unchanged.
- The standard generator's DDL: exactly what the base builders render today (`DummySqlConnection` uses them).
- New tests (new files): every operation rendered by the standard generator, and compared with today's base builder
  for the same input on `DummySqlConnection` (both exist in this step), modulo whitespace; packaging of one and of
  several steps; the error-ignoring step.

### Step 1 — Dialect DDL

- The DDL renders of `MssqlSqlGenerator`, `OracleSqlGenerator`, `MysqlSqlGenerator` (MariaDB and MySQL 8 differ in the
  drop-index guard, decided by the specifics type as in Phase 2), `PostgresSqlGenerator`, `SqliteSqlGenerator`, and the
  Oracle packaging (block, `EXECUTE IMMEDIATE`, doubled quotes, error-ignoring blocks).
- New tests, text-level per dialect through `specifics.Generator` (no database): create table with autoincrement key,
  defaults (string, number, bool), unique, not null, FK to another table and to itself, sorted column, composite /
  function / JSON / spatial indexes; drop table / index / view; ALTER add and drop of plain, FK, sorted, geometry
  columns. The expected texts are today's builder texts, normalised for whitespace. Negative tests: the Oracle
  default-literal renderer rejects `'`, `\r`, `\n` as `FormatValue` does.
- **Temporary live differential** (new file, deleted in step 2, when the old builders stop being reachable): on every
  configured connection, for a matrix of tables (the shapes above, plus the Northwind, dynamic-property, JSON and geo
  test tables), the text of today's builder from the connection factory is compared with the generator's output,
  whitespace-normalised; the same for ALTER `GetQueries()`, drops and the spatial-index queries. No command is
  executed. Its result goes into the outcome.
- New live test (new file, `oracle18@25`): a table with a `DateTime` default created by today's builder — expected to
  fail (§2.1, item 2). If it does not fail, item 2 is dropped from this plan and the outcome says so.

### Step 2 — Facades

- `CreateTableBuilder`, `DropTableBuilder`, `CreateIndexBuilder`, `DropIndexBuilder`, `CreateViewBuilder`,
  `DropViewBuilder` build operations and compile them with one-command packaging; `AlterTableQueryBuilder` with
  one-command-per-statement packaging (`NeedIndex` → `NeedsIndex`). `CreateIndexBuilder` keeps returning `""` for an
  index excluded for the dialect, and throws as today where functions in indexes are not supported.
- The driver connections no longer override the DDL factories; `GetAlterTableQueryBuilder` gets a default.
- The Oracle `DateTime` default test of step 1 now passes (§2.1, item 2): remove the `Skip` of
  `OracleDateDefaultTest.DateDefault_IsCreatedAndApplied` (the skipped count goes back from 16 to 15).

### Step 3 — Deletion

`TableDdlBuilder` and the 25 driver subclasses (and their csproj entries) deleted; `MysqlDbLanguageSpecifics.CreateDropIndexBuilder`
deleted; no caller passes `forDdl: true`; no hand-doubled quote and no `Replace("''", "'")` left in the library.
`MssqlTableDdlBuilder` per decision 1.

### Step 4 — MultiSqlQueryBuilder

Packs its sub-builders' texts as direct steps in one command through the generator's packaging (the text it gives today:
block, each statement terminated, a line break after each). `SqlGenerator.RenderBatch` uses the same packaging.

### Step 5 — Gate

- Full tier twice; corpus diff of the second run against the baseline. No difference outside these named constructs,
  each reviewed and listed in the outcome: Phase 2's classes; DDL layout (§2.1, item 1), Oracle block nesting included.
  Any other difference blocks the gate until it is explained and NG agrees.
- **Schema snapshot compare: identical on all 7 connections** (`../PLAN.md` §2.3) — the acceptance criterion of this
  phase. The snapshot covers the create path only; ALTER, the drops and the spatial-index queries are covered by step
  1's text tests and live differential, the live suites (catalogue, `DbUpdateTests`, `DropCreateTest`, geo, dynamic
  properties) and the corpus.
- Benchmark (DML is untouched, so within noise of the Phase 2 gate).
- Coverage and Sonar: quality gate on new code; every DDL render method of every dialect hit by a test of that dialect
  (step 1's text tests make this cheap); an exception only if named in the outcome with the reason.
- Transitional node count unchanged (`Gehtsoft.EF.Db.SqlDb` 1, `Gehtsoft.EF.Db.OracleDb` 1): the view body is a
  string on the node, as `SqlSelect.TransitionalPrefix` is, not a transitional expression.

## 6. Acceptance

- All existing tests pass unchanged; no existing test file changed (unless decision 1 says otherwise).
- Schema snapshot identical on every connection. Corpus: only the named constructs.
- No `TableDdlBuilder` and no driver subclass of a DDL builder left (decision 1 aside); no `forDdl: true`, no
  hand-doubled quote, no `Replace("''", "'")` in the library.
- Coverage and Sonar as in step 5. NG approves the gate.

## 7. Decisions for NG

1. **`MssqlTableDdlBuilder` is used by two existing tests** (`Geo/TableManagement/GeometryDdlGenerationTest`:
   `Mssql_SpatialIndex_UsesGeometryGridAndBoundingBox`, `Mssql_SpatialIndex_WithoutBoundingBox_Throws` — they construct
   it and call `HandleGeometryAfterQuery`). *Recommendation:* keep a minimal public `MssqlTableDdlBuilder` (the
   constructor and `HandleGeometryAfterQuery`, delegating to the MSSQL generator; no base class), deleted in Phase 9
   after the two tests move in Phase 8. *Alternative:* permission to change the two tests now to the same assertions on
   the generator's output.
2. **The view body stays a text snapshot until Phase 4.** *Recommendation:* yes; the same reasoning as the Phase 2
   decision on subqueries — the live form comes once, with values and live subqueries.
3. **The Oracle `DateTime` default** (§2.1, item 2) is fixed as a side effect of packaging. *Recommendation:* accept it,
   with the new test as proof.
4. **Callers stay on the builders.** `../DESIGN.md` §13 has the schema controllers build operations and run scripts.
   While the command leaves as text it gives nothing; *recommendation:* they move when the entity layer executes
   `CompiledCommand` (Phase 4) or in Phase 9, not here.
5. **Deviations from `../PLAN.md` Phase 3**, to record there once approved: `forDdl` stays in the public signature of
   `JsonExtract` (unused) until Phase 9, when `JsonExtract` moves into the generator (`../DESIGN.md` §9.5) — removing
   it now would change `LanguageSpecificsTypeTests`, which calls it with four arguments, and it would be a second API
   change of the same method; the builder factory methods become non-virtual in Phase 9, all at once (Phase 2 left the DML
   ones virtual as well); `MultiSqlQueryBuilder` is in this phase (from Phase 2).

## 8. Risks

| Risk | Mitigation |
|---|---|
| Oracle quoting: a statement doubled twice or not at all | rule 1 (one place doubles); text tests per statement kind; schema snapshot on `oracle18@25` with JSON indexes, defaults and geometry |
| A step lost or reordered (catalogue, ALTER) | rule 4; the catalogue suite (118) and the ALTER tests read `GetQueries()` in order |
| MySQL several statements in one command behave differently from one by one | packaging keeps today's split: one command where today there is one, one per statement where today there are several |
| SpatiaLite: the geometry column is registered, not declared | the SQLite generator keeps the column out of `CREATE TABLE`; `sqlite-spatialite` is one of the 7 snapshot connections |
| A dialect's quirk lost in the move (§2.1 "kept as they are") | the table of §4 is the checklist of step 1's text tests |
| Existing tests pin a DDL text | none does exactly, except the MSSQL spatial substrings (decision 1); the AST tests pin the standard shape (§2, constraints), which the standard generator keeps |
| An ALTER statement gains a string literal and trips scalar protection | ALTER statements stay bare (§2, constraints); `DbUpdateTests` and `DropCreateTest` run them on every connection |

## 9. Outcome

*(filled in as the steps land)*

**Step 0** (`138b927`). DDL operations, steps, three packagings and the standard DDL generator. Parity with the base
builders on the dummy connection (`StandardDdlParityTests`, temporary) and exact packaging texts
(`DdlPackagingTests`). Full run: 4734 passed, 0 failed, 15 skipped.

**Step 1.** The DDL of the five dialect generators (partial files `XxxSqlGenerator.Ddl.cs`) and the Oracle packaging.
- The live differential (`DialectDdlDifferentialTests`, temporary) gives the same normalised texts as the old
  factory builders on all 6 configured connections (mssql, oracle18, mysql8, mariadb, pgsql, sqlite-file) for
  create / drop table (with and without a bool default, function, JSON and geometry indexes), create / drop index
  (composite, function, JSON, guarded drop), create / drop view, ALTER add (int, string and bool defaults, unique,
  unique FK, self FK, geometry, autoincrement) and drop (FK, sorted, key, geometry), spatial index create / drop
  (with and without a bounding box) and `NeedsIndex`; where the old builder throws, the generator throws the same
  `EfSqlException` code. The seventh schema-snapshot connection, sqlite-spatialite, shares
  `SqliteDbLanguageSpecifics` with sqlite-file.
- Oracle `ALTER … DEFAULT 'abc'` was single-quoted by the old builder too: no further behaviour change.
- §2.1 item 2 confirmed live on oracle18@25: the old create builder fails with ORA-06550 / PLS-00103 on a `DATE`
  default; the generator's script creates the table and the default applies
  (`OracleDateDefaultTest.DateDefault_GeneratorScript_IsCreatedAndApplied`). The builder variant is skipped until
  step 2.
- Text tests per dialect (`DialectDdlTextTests`), Oracle literal guards included.
- Full run: 4811 passed, 0 failed, 16 skipped.

**Step 2.** The six DDL builders and `AlterTableQueryBuilder` are facades over the generator (`DdlFacade`); the
driver connections no longer override the DDL factories; `GetAlterTableQueryBuilder` is virtual with a default. The
driver builder classes and the protected members they override are unreachable and go in step 3.
`StandardDdlParityTests` and `DialectDdlDifferentialTests` deleted; `OracleDateDefaultTest.DateDefault_IsCreatedAndApplied`
passes through the builder on oracle18@25. Full run: 4785 passed, 0 failed, 15 skipped.

**Step 3.** Deleted: `TableDdlBuilder` and 24 driver DDL classes with their csproj entries;
`MysqlDbLanguageSpecifics.CreateDropIndexBuilder` and its two overrides. `MssqlTableDdlBuilder` is the shim of
decision 1 (public, no base class, its constructor and `HandleGeometryAfterQuery`, delegating to the SQL Server
generator). The protected members of the public builders listed in §2.1 item 3 are gone; their fields are private.
No caller passes `forDdl: true`, and no DDL path doubles quotes by hand. Two hand-doubling spots stay in
`OracleDbLanguageSpecifics` as public API: the `forDdl` branch of `JsonExtract` (unused now) and the string branch of
`FormatValue` (pinned by `SqlDbConnectionTest`). Full run: 4785 passed, 0 failed, 15 skipped.

**Step 4.** `MultiSqlQueryBuilder` packs its sub-queries' texts as direct steps through the generator's one-command
packaging (block, each statement with the terminator and a line break, as before); `RenderBatch` ends its statements
with the same `DirectStepEnd`. Text test of direct steps on MSSQL, Oracle and PostgreSQL. Full run: 4788 passed,
0 failed, 15 skipped.

**Gate** (at `d03cbb9`; the gate fixes `bba4443` after it).
- **Full tier** twice with the corpus: `Gehtsoft.EF.Test` 4788 passed, 0 failed, 15 skipped; `Sql.Test` 213 passed.
  Both runs the same. The transitional node count test passes unchanged (`Gehtsoft.EF.Db.SqlDb` 1,
  `Gehtsoft.EF.Db.OracleDb` 1).
- **Existing tests:** no existing test file changed.
- **Corpus, second run against the Phase 2 final corpus** (`phase2-final/run1`, to see this phase alone),
  `Gehtsoft.EF.Test`: 593 changed, 340 extra, 0 missing, each group checked:

  | Class | Commands |
  |---|---:|
  | DDL layout: a line break between the statements of one create command (`;CREATE` → `; CREATE`), MSSQL, MySQL 8, MariaDB, PostgreSQL, SQLite | 497 |
  | Oracle block nesting: a single error-ignoring drop is its own block, not wrapped in another `BEGIN … END;` | 94 |
  | sqlite-file catalogue state noise (the reference is a first run: `PRAGMA TABLE_INFO` commands and a create paired by position) | 2 changed, 330 extra |
  | new tests of this phase (`OracleDateDefaultTest`) | 10 extra |

  `Sql.Test`: 4 changed, all Oracle block nesting.
- **Corpus against the baseline** (protocol): `Gehtsoft.EF.Test` 3179 changed, 1081 extra; `Sql.Test` 41 changed.
  Besides the classes above, only Phase 2's: Oracle paging 304 (four of them an offset without a limit,
  `OFFSET n ROWS`), hierarchical query 25 (SQLite and PostgreSQL 20,
  MSSQL 5), whitespace. Nothing else.
- **Schema snapshot:** identical on all 7 connections (mssql, oracle18, mysql8, mariadb, pgsql, sqlite-file,
  sqlite-spatialite).
- **Benchmark** against the Phase 2 gate: Build −5.9 % … +2.0 %, Execute −4.9 % … +3.5 % (`Execute_LinqProjection`
  with a large deviation, median +1.5 %): noise; DML is untouched.
- **Coverage (first Sonar run):** the DDL files of the dialects 92–100 %. Gaps found and closed by the gate fixes:
  dropping a geometry column (the spatial indexes go first) had no test since the live differential went; bare index
  drops on PostgreSQL and SQLite; the standard dialect refusing spatial indexes. `SqliteSqlGenerator.UnregisterGeometryColumn`
  was unreachable (SQLite refuses to drop a column before it runs, as the old builder did) and is removed. Left
  uncovered, by reason: argument guards (`null`, an unknown operation or packaging) and the MySQL guard for a
  dialect without geometry (both MySQL dialects support it).
- **Sonar** (project `EF`, at `bba4443`, with the full tier: `Gehtsoft.EF.Test` 4798 passed, 0 failed, 15 skipped;
  `Sql.Test` 213 passed): quality gate OK; new code coverage 89.4 %; 0 new issues (the first run had 4 SYSLIB1045 in
  the DDL test helper, fixed). DDL files: the five dialect generators, `DdlFacade` and the `MssqlTableDdlBuilder` shim
  100 % except MySQL 94.9 % (the geometry guard); `SqlGenerator.Ddl` 96 %; `SqlDdl` 81 % (argument guards). The
  one non-guard line left in `SqlGenerator.Ddl` (several steps in a bare statement) got a test after this run.
- **Library code changed after the corpus and the snapshot:** only the removal of the unreachable SQLite override in
  `bba4443`; verified by the full tier under Sonar, not by another corpus run.
- **§6, literally:** two hand-doubled quotes stay in `OracleDbLanguageSpecifics` as public API — the string branch of
  `FormatValue` (pinned by the existing `SqlDbConnectionTest`) and the `forDdl` branch of `JsonExtract`. No DDL path
  uses them. For NG to accept, or to allow changing that test.
