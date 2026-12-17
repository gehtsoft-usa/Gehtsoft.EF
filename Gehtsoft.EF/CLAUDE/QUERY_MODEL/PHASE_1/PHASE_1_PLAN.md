# Phase 1 — Model and standard generator (plan, DRAFT)

*Drafted 2026-12-17. Status: **approved by NG 2026-12-17, with the three decisions of §6 as recommended; done, awaiting the gate to Phase 2** (§8). Part of `../PLAN.md` (approved, Gate 1).
The rules of `../PLAN.md` §1 apply; in particular §1.2: existing tests are not changed without NG's
explicit permission; new tests go into new files.*

## 1. Goal

The model of `DESIGN.md` §5–§6 and a generator that turns it into SQL, complete for DML, **internal and
not used by product code yet**. At the end of the phase a hand-built model compiles and runs on every
connection; nothing that exists today has changed its behaviour.

## 2. Scope

**In:**

- Nodes of `DESIGN.md` §5.2–§5.4 for DML: sources, expressions, statements, result columns.
- Model rules of §5.1: immutable expressions, mutable statements, structural equality, clone with a
  source map, rebind, freeze, origin links (as proven by spike A), "no copy without a change".
- **Freeze is a policy, off by default.** Today the low-level builders render again after a change
  (`SelectQueryBuilder.PrepareQuery` rebuilds the text on every call, `MultiSqlQueryBuilder.Add` resets
  it, `UnionQueryBuilder` prepares its sub-builders more than once), and Phase 2 puts those builders on
  this model. "Changed after compile throws" is a behaviour change that `../PLAN.md` §1.3 places in
  Phase 4, so in Phases 1–3 compile does not freeze unless the caller asks for it.
- `SqlWriter`: scopes, alias assignment, parameter collection, result-column collection.
- `CompiledCommand` / `CompiledScript`, and an internal way for `SqlDbQuery` to run a compiled command.
- The standard generator: render of every DML node; the dialect-independent rewrites (GROUP BY
  completion, boolean normalisation per spike B, geometry `FromWkb` wrap of assigned values).
- One generator class per dialect (five drivers) and the standard one for `Sql92LanguageSpecifics`
  (which `DummySqlConnection` uses). In this phase the dialect classes only **delegate** leaf
  rendering to the existing `SqlDbLanguageSpecifics` string methods (`GetSqlFunction`, `GetAggFn`,
  `JsonExtract`, `GeometryFunction`, `GeometryPredicate`, `TypeName` is not needed for DML).
- The transitional text node and transitional source names (`../PLAN.md` §1.4).

**Out (later phases):**

- Anything that uses the model from product code: builders, entity queries, LINQ, consumers (Phases
  2, 4–7).
- Dialect rewrites and packaging that today live in driver builder subclasses: MSSQL paging ORDER BY
  and CTE hoisting, Oracle `OFFSET … FETCH`, identity insert, `OUTPUT INSERTED`, `RETURNING … INTO`,
  generated-key read-back, the MySQL 8 derived-table wrap, the hierarchy source per dialect (Phase 2).
  Phase 1 renders them in the standard form only, and its execution tests on real engines avoid them.
- DDL (Phase 3). Logical nodes and lowering (Phases 4–5).

**Existing tests to change: none.**

## 3. Where the code goes

```
Gehtsoft.EF.Db.SqlDb/QueryModel/            namespace Gehtsoft.EF.Db.SqlDb.QueryModel, all internal
    Nodes/        SqlExpr and the expression nodes; sources; statements; SqlResultColumn
    Model/        equality, clone / rebind, freeze, origin
    Generation/   SqlGenerator, SqlWriter, CompiledCommand, CompiledScript, rewrites
Gehtsoft.EF.Db.<Driver>/<Driver>SqlGenerator.cs   one per driver, internal
Gehtsoft.EF.Test/QueryModel/Model/          new tests
Gehtsoft.EF.Test/QueryModel/Generator/      new tests
Gehtsoft.EF.Test/QueryModel/Execution/      new tests
```

- **Names** follow `DESIGN.md` (`SqlSelect`, `SqlColumnRef`, …). Checked against the SQL-parser CodeDom
  (namespace `Gehtsoft.EF.Db.SqlDb.Sql.CodeDom`): no identical names (`SqlSelect` vs
  `SqlSelectStatement`, `SqlLiteral` vs `SqlConstant`, `SqlIn` vs `SqlInExpression`, …), so Phase 7 can
  import both namespaces.
- **Generator lookup:** `SqlDbLanguageSpecifics` gets `internal virtual SqlGenerator CreateGenerator()`
  (default: the standard generator); each driver's specifics overrides it. One generator instance per
  specifics instance, created lazily. MySQL 8 and MariaDB get their own generator classes because their
  specifics differ.
- **Visibility:** the drivers subclass the internal generator, so `InternalsVisibleTo` for the five
  driver assemblies is added to `Gehtsoft.EF.Db.SqlDb` now (`../PLAN.md` had it in Phase 9).
- **New capability** `internal virtual bool BooleanIsValue` on `SqlDbLanguageSpecifics`: false by
  default (the general form of spike B, correct everywhere); true for SQLite, where spike B proved it.
  Other engines can be switched on later when a test proves it; it is an optimisation only.

## 4. Steps

Each step is a commit (or a few), green on the fast tier (`../PLAN.md` §2.1).

### Step 0 — Corpus diff: generated parameter names

From Phase 2 on, a value bound by a builder gets its name from the generator (`{__ef_qmp9}`) instead of
`NextParam` (`{__ef_auto5}_1`). Today's normalisation renames placeholders by kind, so every query with a
bound value would be reported as changed. `corpus-diff` gets one more rule: a **generated** parameter (its
name contains a name placeholder, or matches the generator's own-mode pattern of step 3) is renamed by
order of first appearance in the command text, whatever its kind (`@<gp0>`, `@<gp1>`, …), consistently
in the text and in the parameter list. Names chosen by callers are left alone.

Check: the baseline determinism comparison (run 2 against run 3) is still empty after the change.

### Step 1 — Expressions and sources

Nodes of `DESIGN.md` §5.2 and §5.3. Each expression: result `DbType` where known, predicate or value,
contains-aggregate. Structural equality and hash code. `SqlExpr` factory methods.

Tests (Model/): equality and hash of every node kind; column references equal by source **object**;
validation (`SqlLiteral` refuses strings, `SqlNamedCall` refuses a non-identifier name, `SqlJsonValue`
validates the path as `ValidateJsonPath` does).

### Step 2 — Statements, result columns, model rules

`SqlSelect` (with `SqlFromItem`), `SqlUnion`, `SqlInsert`, `SqlUpdate`, `SqlDelete`, `SqlBatch`;
`SqlResultColumn { Expression, Name?, DbType, Decoder, Origin, Added }` (the shape spike A proved).
Clone with a source map, `Rebind(from, to)`, freeze (a frozen statement and every statement nested in it
throw on change), origin links. Compile freezes only when the caller's policy asks for it (§2).

Tests (Model/): clone keeps outer references and replaces inner sources; rebind moves a predicate to
another statement; a copy's result columns link to the root column; an added column has no root; with the
policy on, a frozen statement throws on every mutator and a nested subquery is frozen with its outer
query; with the policy off, a statement changed after compile compiles again to the new text.

### Step 3 — Writer and compile contract

`SqlWriter`: text, scope stack (source → alias), one alias counter per command, parameter collector,
result-column collector. `CompiledCommand` (text, kind, parameters with values, result columns with
ordinal, name, type, decoder and root column, generated-key style) and `CompiledScript`.

- **Aliases.** Two modes, chosen per generator call: *transitional* — the alias of a source is its
  transitional name (an `{__ef_entity…}` placeholder created with the source, the same text `GetAlias`
  hands out today); *own* — `t0`, `t1`, … per command. Phases 2–8 use transitional, Phase 9 switches to
  own. Both are built and tested now.
- **Parameters.** A `SqlParam` keeps its name. A `SqlValue` gets a generated name: in transitional mode
  an `{__ef_qmp…}` placeholder (resolved by `SqlDbQuery` like every other placeholder, so it never
  clashes with the parameters of a not-yet-migrated caller); in own mode `qmp0`, `qmp1`, … skipping names
  already taken. Oracle bind names must start with a letter, hence no leading underscore.
- **Out-of-scope reference** detection is implemented here, but in Phase 1 it is a test-visible
  diagnostic only; it becomes an exception in Phase 2, step 5 (`../PLAN.md` §1.3).
- **Target of UPDATE and DELETE.** In transitional mode a reference to the target is qualified by the
  table name, with no alias, because that is what `GetAlias` returns for those statements today
  (SQLite does not allow an alias there). Own mode does the same; the target simply has no alias.

Tests (Generator/): alias numbering and scoping with nested subqueries; parameter naming in both modes;
UPDATE and DELETE targets qualified by the table name in both modes; result-column ordinals mapped back
to roots; the same model compiled twice gives the same text.

### Step 4 — Standard render of every DML node

The standard generator renders every node of steps 1–2: precedence and parentheses from the nodes;
`SqlFunctionId`, aggregates, JSON, geometry delegated to `SqlDbLanguageSpecifics`; LIMIT/OFFSET in the
standard form, including today's base-builder rule `SelectRequiresLimitWhenOffsetIsSet` (an OFFSET
without a LIMIT gets a large LIMIT); the hierarchy source as a standard recursive CTE.

Tests (Generator/), on `DummySqlConnection`'s dialect:

- **AST tier** for everything `SqlTest.g4` can parse (select, joins, where, group by, having, order by,
  limit/offset, union, insert, update, delete, IN, EXISTS, LIKE, IS NULL, NOT): parse the output with the
  existing helpers and assert the structure, the way `SqlDb/SqlQueryBuilder` tests do. The helpers are
  used, not changed.
- **Exact text** for what the grammar cannot parse (CASE, WITH / CTE, named vendor calls): asserted on
  the dummy dialect only, in new test files.
- Every render method hit at least once (checked with coverage at the gate).

### Step 5 — Dialect-independent rewrites

Implemented as tree → tree passes that return the same instance when they change nothing:

- GROUP BY completion with the non-aggregate result columns, when `AllNonAggregatesInGroupBy`
  (structural equality, not text);
- boolean normalisation exactly as spike B: a bool value as a condition is `(value = @true)`; a
  condition as a value is the condition itself if `BooleanIsValue`, else
  `CASE WHEN condition THEN @true ELSE @false END`; `@true` / `@false` are `SqlValue`s the driver encodes;
- `FromWkb` wrap of a plain value or parameter assigned to a geometry column.

Tests (Generator/): each rewrite on and off; "same instance when nothing changes"; the input statement
untouched.

### Step 6 — Dialect generator classes

`SqliteSqlGenerator`, `MssqlSqlGenerator`, `PostgresSqlGenerator`, `OracleSqlGenerator`,
`MysqlSqlGenerator` (plus the MySQL 8 / MariaDB split if their specifics need it), each overriding only
what differs **at the leaf level today**: parameter prefix, table-alias keyword (`AS` / none on Oracle),
statement terminator. `CreateGenerator()` overrides in each driver's specifics; `InternalsVisibleTo`
for the drivers.

Tests (Generator/): every dialect renders a reference set of models; the text uses that dialect's
parameter prefix and alias keyword.

### Step 7 — Running a compiled command

`SqlDbConnection` gets an internal `GetQuery(CompiledCommand)`: sets the text, binds the `SqlValue`
parameters with their `DbType`, keeps the result columns and the kind on the query. Placeholder
resolution and the corpus observer work on it unchanged.

Tests (Execution/), a theory over every connection, on new tables created for the tests:

- select with joins, where, group by, having, order by; subqueries in IN, EXISTS and as a scalar value;
  union;
- insert of values, insert from a select, update with a subquery, delete with a condition (without
  generated-key read-back: that is Phase 2);
- every `SqlFunctionId` the dialect supports today, aggregates, LIKE, IS NULL;
- the boolean cases of spike B through the real rewrite;
- JSON and geometry expressions where the engine supports them.

Rows are checked against values computed in the test. Paging, the hierarchy source and the other Phase 2
items run on SQLite and PostgreSQL only, where the standard form is valid.

The execution tests create their own tables (prefix `qm1_`) and drop them in a `finally`, so a failed
test leaves nothing behind that could change what existing tests send.

### Step 8 — Transitional node

`SqlTransitionalText(text, DbType?, isCondition, isAggregate)`: the text as-is, placeholders and all. Used
by Phase 2 to carry the strings of callers that have not moved yet. The count check of `../PLAN.md` §1.4
(a test that counts the uses per assembly) is added now with the count 0 everywhere.

### Step 9 — Gate

- Full tier twice; corpus diff of the second run against the baseline: **no changed and no missing
  commands in existing tests**, since product code does not use the model yet. Extra commands are allowed
  only under `Gehtsoft.EF.Test.QueryModel.` (the new tests).
- Schema snapshot compare: no difference.
- Benchmark: the five queries unchanged within noise. Added: a `Compile_*` group that compiles hand-built
  models of the same five queries, as the first measure of the generator alone (no baseline yet; it
  becomes the reference for Phase 2).
- Coverage of `QueryModel/` and the generators; every render method hit (`../PLAN.md` §2.5).
- Sonar analysis into `EF`: quality gate OK on new code.

## 5. Acceptance

- All existing tests pass unchanged; no existing test file changed.
- Corpus: no changed or missing commands in existing tests; extras only from the new tests. Schema
  snapshot identical to the baseline.
- Every node kind: equality, clone and render tests; every rewrite: on / off / same-instance tests.
- Execution tests green on all six connections (within the restrictions of step 7).
- Coverage and Sonar as in step 9. NG approves the gate.

## 6. Decisions for NG

1. **`InternalsVisibleTo` for the drivers now** instead of Phase 9: needed because the drivers subclass the
   internal generator. *Recommendation: yes.* (`../PLAN.md` is updated to say so.)
2. **`BooleanIsValue` true for SQLite only** in this phase; the others use the general form, which spike B
   proved correct, until a test proves the shorter one. *Recommendation: yes.*
3. **Generated parameter names** `qmp0`, `qmp1`, … in own mode (Phase 9 on). Any distinctive prefix that
   starts with a letter works; it only must not collide with names callers use.

## 7. Risks

| Risk | Mitigation |
|---|---|
| The model grows beyond what Phase 2 needs | nodes are limited to `DESIGN.md` §5; anything else waits for the phase that uses it |
| `SqlTest.g4` cannot parse some output | exact-text tests on the dummy dialect plus execution tests on real engines |
| Leaf delegation hides dialect differences that only show up in Phase 2 | execution tests on every connection in step 7 |
| Placeholder-named parameters collide with today's names | they come from the same global counter as every other placeholder |

## 8. Outcome (2026-12-17)

| Step | Result |
|---|---|
| 0 | `corpus-diff` renames generated parameters by order of appearance, whatever their kind; baseline determinism still empty |
| 1–2 | Nodes, sources, statements, clone / rebind, freeze (an option, off), origin links: `Gehtsoft.EF.Db.SqlDb/QueryModel/Nodes`, `Model` |
| 3–4 | `SqlWriter`, `CompiledCommand`, standard render of every DML node: `QueryModel/Generation` |
| 5 | GROUP BY completion, boolean normalisation (spike B), geometry `FromWkb` wrap, applied to each statement when it is rendered |
| 6 | `MssqlSqlGenerator`, `MysqlSqlGenerator`, `OracleSqlGenerator`, `PostgresSqlGenerator`, `SqliteSqlGenerator`; SQLite `BooleanIsValue`; `InternalsVisibleTo` for the drivers |
| 7 | `SqlDbConnection.GetQuery(CompiledCommand)`; execution tests on all six connections |
| 8 | Transitional node (exists since step 1) and the count test (0 everywhere) |
| 9 | Gate, below |

**Gate checks**

- Full tier twice: no failures (`Gehtsoft.EF.Test` 4636 passed, 15 skipped; `Gehtsoft.EF.Db.SqlDb.Sql.Test` 213 passed).
  Skipped: the 7 schema-snapshot tests without their variables, the paging / hierarchy execution test on the four
  engines where the standard form is not valid (Phase 2), JSON on the three engines without it, geometry on SQLite.
- Corpus of the second run against the baseline: **no changed and no missing command** in existing tests; 1071 extra
  commands, all from `Gehtsoft.EF.Test.QueryModel.` tests. The SQL-parser corpus is identical (653 150 commands).
- Schema snapshot: identical on all six connections and SpatiaLite.
- Existing test files: none changed (`git diff --stat 091f3ad` on both test projects lists only added files).
- Benchmark (`BENCHMARK.md`): Build and Execute within noise of the baseline; the new Compile group is the reference
  for Phase 2.
- Coverage of the new code: `QueryModel/Generation` 91.8%, `Nodes` 81.7%; every render method of the generator is
  hit by a test. Sonar (`EF`, new code since the first analysis): **quality gate OK** — 0 issues on new code (the 39
  of the first analysis fixed), new-code coverage 86.9%, no duplication.

**Changes to code that existed before the phase** (all without a change of behaviour):

- `SqlDbQuery`: internal `Compiled` property (the command a query was made from).
- `SqlDbConnection`: internal `GetQuery(CompiledCommand)`.
- `SqlDbLanguageSpecifics`: internal `Generator`, `CreateGenerator()`, `BooleanIsValue`; `ValidateJsonPath` widened
  from `protected` to `protected internal`.
- The five drivers' language specifics override `CreateGenerator()` (SQLite also `BooleanIsValue`).
- `AttachActiveTransaction` overrides in the MSSQL, MySQL and SQLite connections: `protected` → `protected internal`,
  which the compiler requires once the drivers see the internals of `Gehtsoft.EF.Db.SqlDb`.

**Found on the way, for later phases**

- Execution tests on Oracle give the autoincrement id explicitly: naming the sequence in an insert is the dialect's
  work of Phase 2.
- MySQL and MariaDB refuse a subquery over the updated table (the derived-table wrap is Phase 2).
- Column names that are SQL keywords (`group`, `blob`) are not quoted by the library (out of scope; the test
  entities avoid them).
