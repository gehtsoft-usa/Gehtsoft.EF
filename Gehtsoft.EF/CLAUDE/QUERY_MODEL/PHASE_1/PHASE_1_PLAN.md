# Phase 1 — Model and standard generator (plan, DRAFT)

*Drafted 2026-12-17. Status: **not yet approved; no code.** Part of `../PLAN.md` (approved, Gate 1).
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
  source map, rebind, freeze on compile, origin links (as proven by spike A), "no copy without a
  change".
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
throw on change), origin links.

Tests (Model/): clone keeps outer references and replaces inner sources; rebind moves a predicate to
another statement; a copy's result columns link to the root column; an added column has no root; a frozen
statement throws on every mutator; a nested subquery is frozen with its outer query.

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

Tests (Generator/): alias numbering and scoping with nested subqueries; parameter naming in both modes;
result-column ordinals mapped back to roots; the same model compiled twice gives the same text.

### Step 4 — Standard render of every DML node

The standard generator renders every node of steps 1–2: precedence and parentheses from the nodes;
`SqlFunctionId`, aggregates, JSON, geometry delegated to `SqlDbLanguageSpecifics`; LIMIT/OFFSET in the
standard form; the hierarchy source as a standard recursive CTE.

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

### Step 8 — Transitional node

`SqlTransitionalText(text, DbType?, isCondition, isAggregate)`: the text as-is, placeholders and all. Used
by Phase 2 to carry the strings of callers that have not moved yet. The count check of `../PLAN.md` §1.4
(a test that counts the uses per assembly) is added now with the count 0 everywhere.

### Step 9 — Gate

- Full tier twice; corpus diff against the baseline: **must be empty**, since product code does not use the
  model yet.
- Schema snapshot compare: no difference.
- Benchmark: the five queries unchanged within noise. Added: a `Compile_*` group that compiles hand-built
  models of the same five queries, as the first measure of the generator alone (no baseline yet; it
  becomes the reference for Phase 2).
- Coverage of `QueryModel/` and the generators; every render method hit (`../PLAN.md` §2.5).
- Sonar analysis into `EF`: quality gate OK on new code.

## 5. Acceptance

- All existing tests pass unchanged; no existing test file changed.
- Corpus and schema snapshot identical to the baseline.
- Every node kind: equality, clone and render tests; every rewrite: on / off / same-instance tests.
- Execution tests green on all six connections (within the restrictions of step 7).
- Coverage and Sonar as in step 9. NG approves the gate.

## 6. Decisions for NG

1. **`InternalsVisibleTo` for the drivers now** instead of Phase 9: needed because the drivers subclass the
   internal generator. *Recommendation: yes.*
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
