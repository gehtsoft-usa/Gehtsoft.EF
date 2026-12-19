# Phase 6 — LINQ (plan)

*Drafted 2026-12-19. Status: **draft, for NG to approve** (with the decisions of §8). Part of `../PLAN.md` (approved, Gate 1).
Phase 5 gate approved by NG 2026-12-19. The rules of `../PLAN.md` §1 apply; in particular §1.2: existing tests are not
changed without NG's explicit permission; new tests go into new files.*

## 1. Goal

`../PLAN.md` Phase 6 and `../DESIGN.md` §13 (LINQ `ExpressionCompiler`, `QueryableEntityProvider`):

- `ExpressionCompiler` produces **nodes of the model**, not text: its `Result` holds an expression node; the `Params` list
  goes (values are `SqlValue`s); `HasAggregates`, the dynamic-property type and the JSON type are properties of the node;
- a dynamic property read by LINQ (`e.DynamicProperties.Get<T>(name)`) is the dynamic-property node of Phase 5, lowered
  with the rest of the statement; the eager join of `EnsureJoin` and its registry go;
- subqueries (`SqlFunction.In / NotIn / Exists / NotExists / Value`) are embedded as statements, as the fluent
  `Query(...)` does since Phase 4, not pasted as text with their parameters copied;
- `Take(0)` is a false literal, not the text `1 = 0`;
- `QueryableEntityProvider` reads the rows through the result-column descriptors (their decoders), not through
  `TryGetJsonColumn(i)` / `TryGetDynamicPropertyColumn(i)`;
- the predicate ↔ value normalisation of booleans is the generator's where it is a normalisation (decision 3).

Text stays transitional (placeholders resolved by `SqlDbQuery`) until Phase 9.

## 2. Scope

**In:**

- `Linq/ExpressionCompiler.cs` (all of it), `Linq/EntityQueryLinqExtension.cs` (the adapters: resultset, ORDER BY,
  GROUP BY, the join condition of `AddEntity`, the update column, `Where.Expression`, the single condition, the
  backward-compatible `AddWhereFilter`), `Linq/QueryableEntityProvider.cs` (`CompileToQuery`, the read path).
- The LINQ adapters of the entity layer: `SelectEntitiesQueryBase.AddExpressionToResultset(string…)` (internal),
  `AddDynamicExpressionToResultset`, `AddJsonExpressionToResultset / ToOrderBy / ToGroupBy`, `AddGroupByExpr`
  (internal), `TryGetJsonColumn`, `TryGetDynamicPropertyColumn`; `SelectEntityQueryBuilderBase.AddGroupByExpr`;
  `SelectQueryBuilder.AddRawJsonExpressionTo…`; `DynamicPropertyProjection.cs` (`EnsureJoin`, the join registry
  `DynamicPropertyJoins`) and the branch of `DynamicPropertyLowering` that reuses a LINQ join.
- The model, for the transition only (decision 1): a layout flag "keep the parentheses" on an expression and a name hint
  for a value, both used only by the transitional naming and removed in Phase 9.

**Out:**

- `SelectExpressionCompiler`, `QueryableEntity`, `SqlFunctions`, `SqlSpatial`, `EntityQueryLinqConnectionExtension`:
  they hold no SQL text (no change expected).
- The public string API that LINQ does not use (Phase 9); the builder-level `EntityConditionBuilder` (FTS, Phase 7).
- `QueryNames` and the placeholder resolution (Phase 9).
- MongoDB's LINQ (`Gehtsoft.EF.MongoDb`): it shares nothing of this.

### 2.1 Behaviour in this phase

Nothing a passing test asserts changes. What changes:

1. **A condition used as a value** (`Select(e => e.Amount > 5)`, a condition as an argument of a function or a
   `CASE` branch) on SQL Server and Oracle, where a condition is not a value: today the text `(amount > @p)` is sent and
   the server rejects it; after decision 3 it is `CASE WHEN … THEN @true ELSE @false END` and the query works. On the
   other dialects the text is the same.
2. **A dynamic property in a LINQ condition of a multi-delete, a multi-update or a non-select query** throws
   `InvalidOperationException` today ("only supported in LINQ SELECT queries"); with the node and the lowering it works
   in a WHERE comparison (the subquery form, as the fluent condition since Phase 5) and throws elsewhere, as the fluent
   API does (decision 4). No existing test asserts the throw.
3. **A multi-delete or multi-update of an owner of dynamic properties with a LINQ condition**: since Phase 5 the LINQ
   text is a text leaf, so it takes the materialized way (decision 3 of Phase 5: a text leaf is taken as reading the
   side table). With nodes it takes the way its condition calls for, as a fluent condition does: the combined command
   when it does not read the side table. Rows: the same; `Execute` of a multi-delete returns the driver's count of the
   combined command again (as before Phase 5 step 4).

Not a change: a simple comparison of a dynamic property in a LINQ `Where` becomes the subquery form of the lowering
instead of the join LINQ makes today. A positive comparison gives the same rows either way (`../DESIGN.md` §7.1); a
negated one, a null check (`Get<int>("x") == null`, the NULL of the joined column of that type) and any other position
keep the join. Captured values are evaluated when the LINQ expression is compiled, as today (they are bound right after
the compile).

## 3. Rules

1. **The compiler does translation, the generator does rendering.** The compiler decides what the C# expression means
   in SQL (which function, which column, a captured value decided now, the encoding of a value compared with a
   bool / date dynamic property or JSON value, a bool ternary as a condition); it never writes text and never calls
   `SqlDbLanguageSpecifics` for text. The generator renders the functions (`SqlCall`), geometry (`SqlGeoPredicate`,
   `SqlGeoFunction`), JSON (`SqlJsonValue`) and dynamic properties (after the lowering) as it does for the fluent API.
2. **One value, one node** (Phase 5 rule 1): a captured value is one `SqlValue`, evaluated once at the compile of the
   LINQ expression; the statement holds it by identity.
3. **Subqueries are embedded statements** (`StatementToEmbed`), never prepared and pasted: the lowering mark travels
   with them, their values are their own nodes, and no parameter is copied (the parameters the caller bound by name on a
   subquery are copied by `Embed` as for the fluent API, Phase 5 decision 2).
4. **The text stays what the tests assert until Phase 9** (decision 1): where LINQ writes parentheses the node keeps
   them (layout flag), and a LINQ value keeps the `leq` placeholder name in the transitional naming. Both are rendering
   only: equality, walks, lowering and normalisation ignore them.
5. **The read path holds result columns, not positions**: a projected column carries its decoder (JSON, dynamic
   property) from the compile, as the fluent projection does since Phase 5.

## 4. Steps

Every step: build, the fast tier, `Entity/Linq`, the LINQ tests of `DynamicProperties/Linq`, `Geo`, JSON and
`QueryModel/` on all connections; `Build_LinqProjection` and `Execute_LinqProjection` measured as an A/B against the
previous step on the same machine state; the full tier at the end of steps 2 and 3.

### Step 0 — Safety net and measures

New tests (new files), green on today's code:

- **Golden of the LINQ shapes on all 7 dialects** (as Phase 5's `DynamicPropertyTextGoldenTests`): what the adapters
  prepare (resultset, ORDER BY, GROUP BY, the join condition, `Where.Expression`, the update column) and what
  `CompileToQuery` prepares, for: comparisons and arithmetic, `&&` / `||` / `!`, null checks of a column and of a
  captured null, functions (`SqlFunction.*`, `Math`, `string`, `DateTime` members, conversions), `StartsWith`, the
  ternary as a value and as a condition, a bare bool column as a condition, a captured bool condition decided now,
  `In / NotIn / Exists / NotExists / Value` with an entity query and with a builder, a reference into the outer query
  (`InQueryName`), geometry predicates and scalars, JSON values (bool, date, an array element) compared and projected,
  dynamic properties (`Get<T>` of each type in a where, a negated where, a null check, a projection, an aggregate, an
  order), grouping with aggregates and `Count(condition)`, `Skip` / `Take`, `Take(0)`.
- **Rows on all six connections** for what the phase can move: a dynamic-property comparison in a LINQ `Where`
  (positive, negated, null check, next to a projection of the same key), the bool ternary as a condition with an
  UNKNOWN test, a captured bool condition, a multi-delete and a multi-update of an owner of dynamic properties by a
  LINQ condition (count and rows, run twice), `Take(0)`, decoded projected values (JSON bool / date, dynamic
  bool / date, an aggregate of a dynamic date).
- Committed **skipped** with the step that enables them: a condition used as a value on all connections (§2.1 item 1,
  red on SQL Server and Oracle today), a dynamic property in a LINQ condition of a multi-delete and a multi-update
  (§2.1 item 2).

The measure of §6: its numbers at step 0.

### Step 1 — The transitional layout in the model

- `Parenthesized` (a layout flag) on every expression, generalised from `SqlLogical`; the generator writes the
  parentheses of a flagged node and does not add a second pair; `Clone` / `MapChildren` keep it; equality ignores it.
- A name hint on `SqlValue` used only by the transitional naming (`QueryNames.Placeholder(hint)`); the own naming of
  Phase 9 ignores it.

Tests: rendering of a flagged node in every position (no double parentheses), a hinted value named by the hint, both
ignored by equality and by the lowering's "simple comparison" test.

### Step 2 — The compiler onto nodes

- `ExpressionCompiler.Visit` / `VisitCondition` return a node: a column of the query (`GetReference` as a node of its
  source, an `InQueryName` of an outer query too), a `SqlValue` (constants, captured and static values, evaluated now;
  encoded now for a bool / date dynamic property, with the JSON encoding of `SqlValue` for a JSON value), `SqlBinary`,
  `SqlLogical` (binary, as LINQ nests it), `SqlNot`, `SqlIsNull`, `SqlCase`, `SqlCall` (aggregates included; `COUNT(*)`),
  `SqlGeoPredicate` / `SqlGeoFunction` over a `FromWkb` value, `SqlJsonValue`, `SqlDynamicPropertyRef`, `SqlIn` /
  `SqlExists` / `SqlSubquery` over embedded statements, `SqlLiteral` for the `'%'` of `StartsWith`; with the layout of
  step 1 where LINQ writes parentheses and the `leq` hint on its values.
- The adapters take the node: `SelectBuilder.AddToResultset(node)` with the column's decoder (JSON, dynamic property),
  `AddOrderBy(node)`, `AddGroupBy(node)`, `On.Add(LogOp.And, node)`, `AddUpdateColumn(property, node)`,
  `Where.Add(op, node)`, `SingleEntityQueryConditionBuilder.Expression(node)`. `BindExpressionParameters`,
  `NextLeqParam`, `ExpressionParameter` and the internal string adapters of §2 go; the lowering mark is set when a
  dynamic-property node is added (as the fluent API does).
- Dynamic properties: `Get<T>` is the node; `EnsureJoin`, `DynamicPropertyJoins`, `DynamicPropertyProjection.cs` and
  the lowering's "reuse a LINQ join" branch go; the "only supported in LINQ SELECT" throw goes (decision 4); the
  §2.1 item 2 tests unskipped.
- `LinqUnit` keeps its view (decision 2): `ExpressionCompiler.Result` wraps the node and offers the text of the node
  rendered alone (`Expression`), its values in the order of the text with the names of that text (`Params`, each with
  the C# expression it came from, which `BindExpressionParameters` of the view evaluates and binds by that name) and
  `HasAggregates`. Only `LinqUnit` uses the view.

Tests: the golden of step 0 byte for byte except the classes of the gate (§4 step 4); `DynamicPropertyLoweringTests`
+ (a LINQ reference is lowered; no join registry).

### Step 3 — The read path, `Take(0)`, booleans

- `QueryableEntityProvider` reads every column through `ColumnAt(i)` and its decoder (`ReadOneValue`, `CreateType`);
  `TryGetJsonColumn` and `TryGetDynamicPropertyColumn` go.
- `Take(0)`: `Where.Add(LogOp.And, SqlLiteral.False)`.
- The projection alias: none given, the builder names the column (no `QueryNames.Placeholder("col")` in `Linq/`).
- Booleans (decision 3): the statements that hold a LINQ expression are compiled with the generator's normalisation; the
  compiler keeps the translations that decide rows; the §2.1 item 1 tests unskipped.

### Step 4 — Gate

- Full tier twice; corpus diff against the Phase 5 gate corpus (`phase5-gate/run2`). Expected classes:
  - a simple comparison of a dynamic property in a LINQ `Where`: the subquery of the lowering instead of the join;
    the side-table join after the other FROM items where it stays;
  - a multi-delete / multi-update of an owner of dynamic properties with a LINQ condition: the combined command or the
    plain condition instead of the materialized way (§2.1 item 3);
  - `Take(0)`: `(1 = 0)` for `1 = 0`;
  - the name of an unnamed projected column (`{__ef_colN}` → the builder's name);
  - a condition used as a value on SQL Server and Oracle (new tests only);
  - the new tests.
  Any other difference blocks the gate.
- Schema snapshot compare (nothing expected).
- Benchmark: Build and Execute within 10 % of the baseline (`UpdateByCondition` as accepted, 1.91 µs; not worse).
- Coverage and Sonar (quality gate on new code); the measure of §6.

## 5. Existing tests to change (needs NG's explicit approval, test by test)

With decisions 1 and 2 as recommended: **none.** The text tests of `Entity/Linq` keep their text (layout and `leq`
names), `LinqUnit` keeps its API (the view).

If NG chooses the alternatives instead:

| # | Tests | What changes | Count |
|---|---|---|---|
| 1 | `Entity/Tools/StringAssertionsExtension.cs` (the helper of every pattern test) | `@p` matches a value name of the generator (`__ef_qmpN`) besides `__ef_leqN` | 1 line |
| 2 | `Entity/Linq/LinqUnit.cs`, `LinqExtension.cs`, `SelectCompiler.cs` | the expected text without the parentheses LINQ writes today (`(a = b)` → `a = b`, `ABS((TOREAL(x)))` → `ABS(TOREAL(x))`); the same SQL | 16 + 7 + 13 methods |
| 3 | `Entity/Linq/LinqUnit.cs` | rewritten onto the node (instead of `Result.Expression` / `Params`): all 29; `Variable` and `LocalExpression` change a captured variable between the compile and the bind and expect the later value, which a value node made at the compile does not have | 29 methods |

No other existing test is expected to change; one that turns red is reported to NG with the reason before anything is
done about it (§1.2).

## 6. Measure of the phase

1. `EntityStringApiCountTest` (branch test) no longer excludes `Linq/` and `DynamicPropertyProjection.cs`. Today
   (not counted): `Linq/` 13 (`EntityQueryLinqExtension` 11, `QueryableEntityProvider` 2), `DynamicPropertyProjection`
   2. At the gate: `Linq/` 0, `DynamicPropertyProjection.cs` deleted, `SelectEntitiesQueryBase` 3 → 0,
   `SelectEntityQueryBuilderBase` 1 → 0. Counted total 23 → 19 (left: `ConditionEntityQueryBase` 6 and
   `EntityQueryWithWhereBuilder` 1 for Phase 9, `EntityOperationPlan` 1, `EntityConditionBuilder` 11 for Phase 7).
2. Text built in `Linq/` (new branch test): calls of `SqlDbLanguageSpecifics` for text 58 today
   (`ExpressionCompiler` 56, `QueryableEntityProvider` 2), `Append` 122, `QueryNames.Placeholder` 2 → 0 each.
3. Parameters named and bound by the library in `Linq/` (`leq` names, `BindParam`): 1 site → 0.

## 7. Acceptance

- All existing tests pass; no existing test file changed except what NG approved (§5).
- Corpus: only the classes of step 4. Schema snapshot identical.
- The numbers of §6; `Entity/Linq` and the LINQ tests of geo, JSON and dynamic properties pass unchanged
  (`../PLAN.md` Phase 6).
- Benchmark, coverage and Sonar as in step 4. NG approves the gate.

## 8. Decisions for NG

1. **The text the existing LINQ tests assert.** 36 test methods (`LinqUnit` 16, `LinqExtension` 7,
   `SelectCompiler` 13) match the SQL exactly: LINQ's parentheses (`WHERE (a = b)`, `ON ((…) AND (…))`,
   `ABS((TOREAL(x)))`) and its value names (`@p` is `{__ef_leqN}` in the test helper). The generator writes parentheses
   by precedence and names values `{__ef_qmpN}`.
   *Recommendation:* **A** — keep the text through the transitional layout (§3 rule 4, step 1): no existing test
   changes, and the corpus of every LINQ query outside the classes of step 4 stays byte for byte the same, which is the
   strongest check of the phase. The layout flag and the hint go in Phase 9, when the names change anyway and these
   tests are touched for that. *Alternative:* **B** — the generator's text now; §5 items 1 and 2.
2. **`LinqUnit` reads the compiler's internal `Result`** (29 methods: `Expression`, `Params`, `HasAggregates`;
   `Variable` and `LocalExpression` bind after changing the captured variable). *Recommendation:* keep a view of the
   node for them (step 2); only `LinqUnit` uses it; its rewrite onto nodes goes to the list of Phase 8.
   *Alternative:* §5 item 3 now.
3. **Booleans.** Translation stays in the compiler: a bool ternary used as a condition (`(t AND a) OR (NOT t AND b)`;
   a `CASE … = @true` would give other rows when `t` is UNKNOWN), a condition that does not depend on the rows decided
   now, the encoded `= true` of a bool dynamic property or JSON value, and the `(column = @true)` of a bare bool column
   (its text, decision 1). Normalisation goes to the generator: a condition where a value is expected becomes `CASE`
   on the dialects without a boolean value, for statements that hold a LINQ expression (a mark, as `NeedsLowering`; the
   other statements pay nothing). *Recommendation:* yes; §2.1 item 1 is the only effect (a query that fails on SQL
   Server and Oracle works). *Alternative:* no normalisation in this phase (the compiler keeps `AsCondition` as it is,
   the condition-as-value case keeps failing there); `../PLAN.md` Phase 6's "boolean normalisation is the generator's"
   then moves to Phase 9.
4. **A dynamic property in a LINQ condition outside a select** (§2.1 item 2). *Recommendation:* allow it as the fluent
   API allows it since Phase 5 (a WHERE comparison; elsewhere the lowering throws). *Alternative:* keep the throw.
5. **The projected column without a name** (`{__ef_colN}` today): *Recommendation:* the builder names it (the tests
   match any name there, `@w`; the columns are read by position). *Alternative:* keep the placeholder until Phase 9
   (the measure's item 2 then counts 1).
6. **Deviations from `../PLAN.md` Phase 6**, to record there once approved: the transitional layout and name hint in
   the model (decision 1); the part of the boolean handling that stays in the compiler (decision 3).

## 9. Risks

| Risk | Mitigation |
|---|---|
| The node renders other text than the LINQ text (a parenthesis, a function's argument order, a literal) | the golden of step 0 on 7 dialects, byte for byte at step 2; the corpus of the gate |
| A captured value evaluated at another time | rule 2; `LinqUnit.Variable` / `LocalExpression` through the view; a new test: a variable changed after `Where` does not change the query |
| The lowering's subquery form gives other rows than LINQ's join | positive comparisons only (§2.1); negations, null checks and other positions keep the join; rows tests of step 0 on all connections |
| A subquery's values or the caller's named parameters lost when embedded instead of pasted | rule 3; rows tests with values in the subquery and in the outer query, and a caller-bound parameter in the subquery |
| Decoders lost on the read path | result-column decoders (rule 5); decoded projections of every type, plain and aggregated |
| The layout flag leaks into the logic (equality, the lowering's simple comparison) | step 1 tests; the flag is ignored by everything but the writer |
| Build of LINQ gets slower (nodes plus a compile instead of text) | A/B of `Build_LinqProjection` at every step; the normalisation only for marked statements |

## 10. Outcome

| Step | Commit | What was done |
|---|---|---|
