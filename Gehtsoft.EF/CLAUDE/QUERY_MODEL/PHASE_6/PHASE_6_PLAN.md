# Phase 6 — LINQ (plan)

*Drafted 2026-12-19. Status: **approved by NG 2026-12-19** with decision 1 as the alternative B under a double check
of equivalence ("Уже можно, только нужно дабл-чек, что запросы эквивалентные"), decision 2 as the alternative (`LinqUnit`
rewritten now), decisions 3–5 as recommended; §5 items 1–3 approved. Part of `../PLAN.md` (approved, Gate 1).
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
- The equivalence check (decision 1): `Gehtsoft.EF.QueryModel.Tools` compares two SQL texts as trees, so a LINQ text
  that changes only by redundant parentheses and parameter names is proven the same statement.

**Out:**

- `SelectExpressionCompiler`, `QueryableEntity`, `SqlFunctions`, `SqlSpatial`, `EntityQueryLinqConnectionExtension`:
  they hold no SQL text (no change expected).
- The public string API that LINQ does not use (Phase 9); the builder-level `EntityConditionBuilder` (FTS, Phase 7).
- `QueryNames` and the placeholder resolution (Phase 9).
- MongoDB's LINQ (`Gehtsoft.EF.MongoDb`): it shares nothing of this.

### 2.1 Behaviour in this phase

The text of every LINQ query changes: the generator writes parentheses by precedence and names the values itself
(decision 1); the statement is the same, which the equivalence check proves command by command (step 1). What changes
in behaviour:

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
4. **Equivalent, not identical** (decision 1): the text is the generator's. Every LINQ text that changes is checked by
   the equivalence check of step 1 against today's text (the golden of step 0, the corpus of the gate): the same tree
   once redundant parentheses and parameter names are set aside. A change the check does not accept is a class of
   step 4 or a bug.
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

### Step 1 — The equivalence check

- `Gehtsoft.EF.QueryModel.Tools`: a tokenizer of the SQL of the 7 dialects (identifiers, quoted names, placeholders,
  parameters, strings, numbers, operators, keywords) and a precedence parser of expressions (`OR` < `AND` < `NOT` <
  comparisons, `IS [NOT] NULL`, `LIKE`, `IN`, `EXISTS` < `||` / `+ -` < `* /` < unary; function calls, `CASE`,
  subqueries); a statement is the sequence of its clauses with each expression as a tree. Two texts are **equivalent**
  when their trees are equal with the parameter names mapped one to one in order of appearance (the placeholders of
  sources mapped the same way): a pair of parentheses that does not change the tree does not count, one that does
  counts. Whatever the parser does not know it compares as tokens, so it never accepts more than it understands.
- Used two ways: `equivalent <file of pairs>` for the golden of step 0 (today's text against the new), and inside
  `corpus-diff`, which reports a changed group as "equivalent" or "different" (the gate accepts only "equivalent" for
  LINQ commands outside the other classes of step 4).
- Tests of the tool (new, `Gehtsoft.EF.Test/QueryModel/Tools/`): redundant parentheses around a comparison, a
  conjunction, a function argument, a `CASE` are equivalent; `(a OR b) AND c` against `a OR b AND c`, `a - (b - c)`
  against `a - b - c`, `NOT (a AND b)` against `NOT a AND b`, a swapped pair of parameters are not; every pair of a
  golden block of Phase 5 with itself is.

### Step 2 — The compiler onto nodes

- `ExpressionCompiler.Visit` / `VisitCondition` return a node: a column of the query (`GetReference` as a node of its
  source, an `InQueryName` of an outer query too), a `SqlValue` (constants, captured and static values, evaluated now;
  encoded now for a bool / date dynamic property, with the JSON encoding of `SqlValue` for a JSON value), `SqlBinary`,
  `SqlLogical` (binary, as LINQ nests it), `SqlNot`, `SqlIsNull`, `SqlCase`, `SqlCall` (aggregates included; `COUNT(*)`),
  `SqlGeoPredicate` / `SqlGeoFunction` over a `FromWkb` value, `SqlJsonValue`, `SqlDynamicPropertyRef`, `SqlIn` /
  `SqlExists` / `SqlSubquery` over embedded statements, `SqlLiteral` for the `'%'` of `StartsWith`.
- The adapters take the node: `SelectBuilder.AddToResultset(node)` with the column's decoder (JSON, dynamic property),
  `AddOrderBy(node)`, `AddGroupBy(node)`, `On.Add(LogOp.And, node)`, `AddUpdateColumn(property, node)`,
  `Where.Add(op, node)`, `SingleEntityQueryConditionBuilder.Expression(node)`. `BindExpressionParameters`,
  `NextLeqParam`, `ExpressionParameter` and the internal string adapters of §2 go; the lowering mark is set when a
  dynamic-property node is added (as the fluent API does).
- Dynamic properties: `Get<T>` is the node; `EnsureJoin`, `DynamicPropertyJoins`, `DynamicPropertyProjection.cs` and
  the lowering's "reuse a LINQ join" branch go; the "only supported in LINQ SELECT" throw goes (decision 4); the
  §2.1 item 2 tests unskipped.
- Existing tests (§5, approved): the helper's `@p` takes the generator's value names; the expected texts of
  `LinqExtension`, `SelectCompiler` and `LinqUnit` lose the parentheses LINQ wrote, each changed pattern checked
  equivalent to the old one by the tool of step 1 (the list of changed patterns with the verdict goes into §10);
  `LinqUnit` is rewritten onto the node (decision 2): the node's kind and children, its text rendered alone, its values;
  `Variable` and `LocalExpression` assert the value of the variable when the expression was compiled (rule 2).

Tests: the golden of step 0: every changed block equivalent by the check of step 1 except the classes of the gate
(§4 step 4); `DynamicPropertyLoweringTests` + (a LINQ reference is lowered; no join registry); a variable changed after
`Where` does not change the query.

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
  - every other LINQ command: the parentheses and the value names only, **equivalent** by the check of step 1;
  - the new tests.
  Any other difference blocks the gate.
- Schema snapshot compare (nothing expected).
- Benchmark: Build and Execute within 10 % of the baseline (`UpdateByCondition` as accepted, 1.91 µs; not worse).
- Coverage and Sonar (quality gate on new code); the measure of §6.

## 5. Existing tests to change (needs NG's explicit approval, test by test)

Approved by NG 2026-12-19 (decisions 1 and 2), each changed pattern under the equivalence check:

| # | Tests | What changes | Count |
|---|---|---|---|
| 1 | `Entity/Tools/StringAssertionsExtension.cs` (the helper of every pattern test) | `@p` matches a value name of the generator (`__ef_qmpN`) besides `__ef_leqN` | 1 line |
| 2 | `Entity/Linq/LinqExtension.cs`, `SelectCompiler.cs` (and the patterns `LinqUnit` keeps) | the expected text without the parentheses LINQ writes today (`(a = b)` → `a = b`, `ABS((TOREAL(x)))` → `ABS(TOREAL(x))`); each pattern equivalent to the old one by the check of step 1 | about 7 + 13 methods (by a scan; the exact list in §10) |
| 3 | `Entity/Linq/LinqUnit.cs` | rewritten onto the node (instead of `Result.Expression` / `Params`): all 29; `Variable` and `LocalExpression` now expect the value of the captured variable at the compile, not after a later change (a value node is made at the compile; in the library the bind always followed the compile at once, so no caller sees a difference) | 29 methods |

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
4. LINQ commands of the corpus whose text changed: 100 % equivalent by the check of step 1, apart from the classes of
   step 4.

## 7. Acceptance

- All existing tests pass; no existing test file changed except what NG approved (§5), every changed pattern
  equivalent to the old one.
- Corpus: only the classes of step 4. Schema snapshot identical.
- The numbers of §6; the LINQ tests of geo, JSON and dynamic properties pass unchanged; `Entity/Linq` passes with the
  changes of §5 (a deviation from `../PLAN.md` Phase 6, decision 1).
- Benchmark, coverage and Sonar as in step 4. NG approves the gate.

## 8. Decisions for NG

*Answered by NG 2026-12-19:* 1 — the generator's text now (B), "only a double check that the queries are equivalent"
(the check of step 1); 2 — `LinqUnit` rewritten now; 3 — yes; 4 — allow; 5 — the builder names the column.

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
6. **Deviations from `../PLAN.md` Phase 6**, recorded there: the `Entity/Linq` text tests and `LinqUnit` change with
   NG's approval instead of passing unchanged (decisions 1 and 2); the part of the boolean handling that stays in the
   compiler (decision 3).

## 9. Risks

| Risk | Mitigation |
|---|---|
| The node renders another statement than the LINQ text (a parenthesis that mattered, a function's argument order, a literal) | the equivalence check of step 1 on the golden of step 0 (7 dialects) at step 2 and on the corpus at the gate; rows tests on all connections |
| The equivalence check accepts what it should not | it compares as tokens what it does not parse; its own tests with pairs that differ by one meaningful parenthesis; a sample of its "equivalent" verdicts read by hand in §10 |
| A captured value evaluated at another time | rule 2; a new test: a variable changed after `Where` does not change the query |
| The lowering's subquery form gives other rows than LINQ's join | positive comparisons only (§2.1); negations, null checks and other positions keep the join; rows tests of step 0 on all connections |
| A subquery's values or the caller's named parameters lost when embedded instead of pasted | rule 3; rows tests with values in the subquery and in the outer query, and a caller-bound parameter in the subquery |
| Decoders lost on the read path | result-column decoders (rule 5); decoded projections of every type, plain and aggregated |
| Build of LINQ gets slower (nodes plus a compile instead of text) | A/B of `Build_LinqProjection` at every step; the normalisation only for marked statements |

## 10. Outcome

| Step | Commit | What was done |
|---|---|---|
| 0 | `e2c080e` | New, in `QueryModel/Linq/`: `LinqEntities` (an item with a column of every kind and a nullable category, an owner of dynamic properties with tags; a JSON and a geometry entity for the text only); `LinqTextGoldenTests` (66 shapes × 7 dialects = 462 blocks, `linq-text.golden.txt`: comparisons, arithmetic, nested logic, `!`, bare and compared bool columns, null checks of columns and captured nulls, `Nullable.Value`, enums, captured and static values, captured conditions decided now, navigation, two entities, `And()` / `Or()` single conditions, `LogOp`, the string, `SqlFunction`, math and date functions, conversions, the ternary as a value, as a condition, captured and nested, resultset expressions and aggregates, a condition as a value, ORDER BY / GROUP BY, join conditions with occurrences, the update column, multi-delete and multi-update (of an owner of dynamic properties too), `In / NotIn / Exists / NotExists` with an entity query and a builder, a correlated reference, `Value` in a condition and a resultset, JSON values (bool, date, array elements) compared, projected, ordered, grouped, geometry predicates and scalars, dynamic properties of each type compared, negated, null-checked, bare bool, inside expressions, projected, aggregated, grouped, ordered, next to the fluent condition, in a multi-delete; the provider: where / order / `Skip` / `Take`, `Take(0)`, `FirstOrDefault`, `Count(condition)`, anonymous and single-value projections, a condition as a value, grouping with every aggregate and `Count(condition)`, a composite key, dynamic properties; the shapes that throw today are recorded as the throw: JSON on the dialects without it, geometry on `standard` and Oracle's unsupported predicates, a dynamic property in a multi-delete); `LinqRowsDbTests` (13 × 6 connections: a dynamic-property comparison positive, negated (an absent property is NULL), null-checked by its type, next to a projection of its key, decoded bool / date projections and a `Max` of a date; the bool ternary as a condition with an unknown test (the row is excluded); captured bool conditions; a captured variable changed after `Where`; subqueries with their own values, with a parameter the caller bound by name, correlated `Exists`; `Take(0)` and a page; multi-delete and multi-update of an owner of dynamic properties by a LINQ condition, twice); `LinqTextCountTest` (§6 item 2, held at today's numbers). Two tests are committed skipped: a condition as a value (step 3) and a dynamic property in a LINQ condition of a multi-delete and a multi-update (step 2); with the skip taken off they fail on today's code for the stated reason: SQL Server (`Incorrect syntax near '>'`) and Oracle (`ORA-00907`) reject the condition in the resultset (the other four connections pass), and `Dynamic properties are only supported in LINQ SELECT queries` on all six. Measure at step 0: string API in `Linq/` 13 (`EntityQueryLinqExtension` 11, `QueryableEntityProvider` 2), `DynamicPropertyProjection` 2 (both not counted by `EntityStringApiCountTest` yet); text in `Linq/`: `Specifics` calls 58, `Append` 122, `QueryNames.Placeholder` 2; parameters named and bound by the library in `Linq/` 1 site. `QueryModel/Linq`, `Entity/Linq` and the LINQ tests of dynamic properties, JSON and geometry on all connections: 562 passed, 2 skipped, 0 failed. |
| 1 | `68dfcb9` | `Gehtsoft.EF.QueryModel.Tools/SqlEquivalence.cs`: a tokenizer (names with quoted parts kept in their case, placeholders, parameters, strings, numbers, `:: || #>> #> ->> ->`) and a precedence parser (`OR` < `AND` < `NOT` < comparisons, `IS [NOT] NULL`, `[NOT] LIKE / IN / BETWEEN`, `EXISTS` < `||` and the JSON operators < `+ -` < `* / %` < unary < `::`; calls, `CASE`, subqueries, lists); `AND`, `OR`, `||` are chains, the arithmetic goes left to right; the clauses stay as their keywords. Compared as a key with the length of every leaf. Three points beyond the plan's text: the names of sources and the parameters the library generates (`{__ef_kindN}`, `{__ef_kindN}_M`, `qmpN`) are mapped in order of first appearance, a parameter name of any other form is compared as it is, so a swap of two caller parameters counts (with all names mapped, the swap the plan lists could not be seen); the parentheses that put `||` or a JSON operator under the arithmetic or the other way are kept, because the dialects rank `||` differently (SQLite above `*`, Oracle with `+`, PostgreSQL below `+`); when a token cannot be placed the two texts are compared token by token. The command is `equivalent <old golden> <new golden> <report.md>` (blocks matched by their `### case / dialect` header, a throw only equal to the same throw) instead of a file of pairs, since step 2 compares the golden recorded before with the one after; `canonical <file>` prints the trees. `corpus-diff` marks every changed command equivalent (the texts as sent equivalent and the same parameters: the text alone cannot show a swap of the type or the null of two generated values) or different, different groups first. Tests (new, `QueryModel/Tools/SqlEquivalenceTests`, `Gehtsoft.EF.Test.csproj` references the tools project, so its coverage counts): 18 equivalent pairs (parentheses around a comparison, a conjunction, an argument, a `CASE`, `NOT`, arithmetic, `||` chains, `NOT IN` / `NOT EXISTS` / `IS NOT NULL`, case and spaces, `::` with `#>>`, generated names), 25 different pairs (`(a OR b) AND c`, `a - (b - c)`, `a / (b * c)`, `NOT (a AND b)`, `-(a + b)`, `(a + b)::int`, `||` against `+` / `*` both ways, the order of operands and items, an operator, a literal's case, a quoted name's case, a swap of caller parameters, a generated name against a caller's, one source against two, an unbalanced parenthesis, an unknown character); every text of the entity, dynamic-property and LINQ goldens (7 dialects) parsed with nothing left unplaced (this replaces "every block with itself", which a deterministic check cannot fail); the LINQ golden of step 0, kept as `linq-text.step0.golden.txt` (the old side at step 2), with the parentheses LINQ writes around comparisons taken off: every changed text equivalent (over 200), and with a comparison turned round none. On real data, the corpus of the baseline against the Phase 5 gate (`Gehtsoft.EF.Test`): changed 6460, equivalent 2622 in 192 groups of 5 kinds, all read: spaces before `;` and between commands, around `=`, the parentheses round an `OR` operand and round an `IN`; different 3838: 3033 only in the names the library gave in plain words before Phase 5 (`@owner`, `@name_0`, compared as they are by design), 805 the real text changes of Phases 1 to 5 (the paging and the `DROP` block of Oracle, the alias of a dynamic-property multi-delete, `WHERE FALSE` reads); the same check on a golden with a comparison turned, a meaningful parenthesis taken off and two parameters swapped finds the three and only them. `QueryModel` on all connections: 793 passed, 17 skipped, 0 failed. |
| 2 | `4ed11b4` | `ExpressionCompiler` builds nodes and writes no text (834 lines instead of 1294): a column is `SqlColumnRef` of its source (of an enclosing query too, through `InQueryName`); a part that does not depend on the rows (a constant, a captured or static value, an operation or a call on them) is one `SqlValue` evaluated at the compile (a member of a closure is read by reflection, anything else compiled), encoded at the compile for a bool / date dynamic property and given the JSON encoding of the other side; `SqlBinary`, `SqlLogical` (as LINQ nests it), `SqlNot`, `SqlIsNull` (a comparison with a null value now), `SqlCase`, `SqlCall` (the functions, the aggregates, `COUNT(*)`, `||` of two strings as the dialect's `Concat` call, as `SqlFunction.Concat`), `SqlJsonValue`, `SqlGeoPredicate` / `SqlGeoFunction` over `FromWkb` of a value, `SqlDynamicPropertyRef` (the reference of the fluent API, which marks the builder for the lowering), `SqlIn` / `SqlExists` / `SqlSubquery` over the statement embedded by `Embed` (an entity query) or `StatementToEmbed` (a builder; a builder of text keeps its text, as in the fluent API). The ternary as a condition and `AsCondition` are as before (a bool value of the rows becomes `= true`, now for any bool value that is not a condition, not only a member; a local one is `(1 = 1)` / `(1 = 0)`). Two nodes are new in the model: `SqlUnary` (`-x`, `+x`; the operand in parentheses unless an atom; never `--`) and `SqlLiteral.LibraryString` (a quoted string the library writes, only the `'%'` of `StartsWith`; a caller's string is still refused). The adapters take the node (`AddToResultset(node, type, decoder, alias)`, `AddOrderBy`, `AddGroupBy`, `On.Add`, `AddUpdateColumn`, `Where.Add`, `SingleEntityQueryConditionBuilder.Expression`); removed: `BindExpressionParameters`, `NextLeqParam`, `ExpressionParameter`, `Result.Params / Expression / HasAggregates`, the internal `AddExpressionToResultset(string…)`, `AddDynamicExpressionToResultset`, `AddJsonExpressionToResultset / OrderBy / GroupBy`, `SelectQueryBuilder.AddRawJsonExpressionTo*`, both internal `AddGroupByExpr`, `DynamicPropertyJoins`, `EnsureJoin`, `DynamicPropertyProjection.cs` (`ColumnIdFor` moved to `DynamicPropertyReferences`), the "only supported in LINQ SELECT" throw. `ConditionEntityQueryBase` gives the compiler what it needs of the query outside `Linq/`: `ColumnOf`, `TryValueDbType` (the dialect's map; an entity as its key), `SubqueryOf`. A resultset item made of a node gives its text (`Expression`) by the generator when read. Golden of step 0 against the new one (`equivalent`): 462 blocks (518 texts, a block of several commands counts each): same 39, changed and equivalent 430, different 49 = 7 shapes × 7 dialects, all of the gate's classes: a dynamic property compared in a LINQ `Where` is the lowering's subquery instead of the join (`dynamic-where`, `-types`, `-with-fluent`, `provider-dynamic-where`, where the negated comparison keeps the join); `dynamic-where-bool-bare` is the subquery of `v_int = @p` (true, encoded) instead of `WHERE entity1.v_int`, which no dialect but SQLite and MySQL takes as a condition; `multi-delete-owner-of-properties`: the condition is a node, so the delete sees it does not read the side table and sends the one command of two deletes, as for the fluent API, instead of the delete of the owners with the keys read first; `dynamic-multi-delete` no longer throws (the owners' delete by the subquery; the keys are read first, as for the fluent API). Existing tests (§5, approved): `@p` matches `__ef_qmpN` too; 11 patterns of `LinqExtension` (6) and `SelectCompiler` (5) and the 28 patterns `LinqUnit` keeps changed, all 39 equivalent to the old ones by `equivalent` (0 problems): the parentheses LINQ wrote around comparisons, `AND` / `OR`, `CASE`, an argument, a sign and `NOT` taken off, the leading space of `IN` / `EXISTS` dropped, `@3.realvalue>@p` spaced; and one parenthesis added: `LIKE @p || '%'` is `LIKE (@p || '%')` (`LinqExtension.Where1` and `LinqUnit.Functions_String`), the generator's render of a concatenation inside `LIKE` (it does the same for the fluent API), equivalent by precedence. `LinqUnit` (29) is on the node: its kind, its text rendered alone, its values; `Variable` and `LocalExpression` expect the value at the compile (4 and 8). Tests of this branch changed: `LinqTextCountTest` holds 2 / 0 / 1 (what is left is the read path and the projection aliases of the provider, step 3); `EntityStringApiCountTest` loses `SelectEntitiesQueryBase` (3 → 0), `SelectEntityQueryBuilderBase` (1 → 0) and the exclusion of the deleted `DynamicPropertyProjection.cs`; `LinqRowsDbTests`: the step 2 test unskipped (passes on the 6 connections). New tests: `Generator/UnaryAndLibraryStringTests` (4), `Linq/LinqDynamicPropertyLoweringTests` (5: the reference of the fluent API, the same text as the fluent condition and order, a bare bool compared with the encoded true, the subquery in a multi-update and a multi-delete, the value taken at the compile). The whole suite: `Gehtsoft.EF.Test` 5302 passed, 16 skipped, 0 failed; `Gehtsoft.EF.Db.SqlDb.Sql.Test` 213 passed. |
| 3 | `75f6250` | The read path: `QueryableEntityProvider` reads every column by `SelectEntitiesQueryBase.ReadColumn(ordinal, type)`, which takes the decoder of the column of the result (a JSON value, a dynamic property) or reads it as the type; `TryGetJsonColumn` and `TryGetDynamicPropertyColumn` are removed. `Take(0)` is `Where.Add(LogOp.And, SqlLiteral.False)` (`1 = 0`, the parentheses gone, equivalent). A projected member of the provider has no alias of its own: the builder names it (`columnN` instead of `{__ef_colN}`; the columns are read by position). Booleans (decision 3): a statement is marked when a LINQ expression is compiled for its query (`NormalizesBooleans`, set by the `ExpressionCompiler` on the query builder, carried as `NeedsLowering` is: by the builders, `CopyShape`, the map passes, the cloner, the select of the keys a multi-update / multi-delete plans); the generator normalises the booleans of a marked statement whatever the compile options say (the mark is read before the lowering, which makes a new statement); the compiler keeps the translations that decide rows (the ternary as a condition, the conditions decided at the compile, the encoded `= true`). **One point beyond the plan's text:** the plan said the text of a condition used as a value changes on SQL Server and Oracle only; the generator takes a condition as a value on SQLite only (`BooleanIsValue`, Phase 1), so the `CASE WHEN … THEN @true ELSE @false END` is written on the six other dialects (`standard`, SQL Server, Oracle, PostgreSQL, MySQL, MariaDB); the value read is the same, but for a comparison with a NULL operand, which is now `false` where it was NULL (a C# comparison is a `bool`, also of nullable operands). Golden of step 2 against the new one (`equivalent`): 462 blocks (518 texts): same 470, equivalent 7 (`provider-take-0` × 7), different 41, all of the gate's classes and read one by one: the projected column names of the provider (`provider-select-new`, `-select-condition`, `-group`, `-group-composite`, `-dynamic` × 7) and the `CASE` of a condition used as a value (`resultset-condition-as-value` × 6, `provider-select-condition` × 6, not SQLite). Tests of this branch changed: `LinqTextCountTest` holds 0 / 0 / 0 (the measure of §6 item 2 reached); `LinqRowsDbTests`: the step 3 test (a condition used as a value) unskipped, passes on the 6 connections. New: `Linq/LinqBooleanNormalisationTests` (6: a condition in the resultset is a `CASE`, the mark is the switch, a statement without a LINQ expression is not marked, the mark outlives the lowering of a dynamic property, a condition as the new value of a column, a condition stays a condition). The whole suite: `Gehtsoft.EF.Test` 5314 passed, 15 skipped, 0 failed; `Gehtsoft.EF.Db.SqlDb.Sql.Test` 213 passed. |
| 4 (gate) | `2f42837`, `cd32ee5`, `6985f38` | **Measure (§6).** 1: `EntityStringApiCountTest` no longer excludes `Linq/` (the LINQ layer adds its conditions of the model by an internal `EntityQueryConditionBuilder.AddCondition`, as `ConditionBuilder` has one, which the public `Add(LogOp, SqlExpr)` forwards to, so the measure tells them from the `Add(LogOp, string)` of the string API; a change of a branch test, this commit): `Linq/` 0, `DynamicPropertyProjection.cs` deleted, `SelectEntitiesQueryBase` 0, `SelectEntityQueryBuilderBase` 0, total 19 (`ConditionEntityQueryBase` 6, `EntityOperationPlan` 1, `EntityConditionBuilder` 11, `EntityQueryWithWhereBuilder` 1). 2: `LinqTextCountTest` 0 / 0 / 0 (58 / 122 / 2 at step 0). 3: parameters named and bound by the library in `Linq/` 0 (1 site at step 0). 4: below. **Full tier twice** (commit `62c91e6`, the build before this commit): `Gehtsoft.EF.Test` 5314 passed, 15 skipped, 0 failed, both runs; `Sql.Test` 213 passed, both runs. **Corpus** against `phase5-gate/run2` (both runs give the same numbers): `Sql.Test` 653150 same, nothing else; `Gehtsoft.EF.Test` same 80327, changed 517 in 187 groups, missing 1, extra 2580. Extra: the new tests only (`LinqRowsDbTests` 84, `DynamicPropertyPlanDbTests` 6, which came with the Phase 5 gate fix after its corpus). Missing: one command of `LeaseInstanceLockTest`, whose number of commands depends on timing (as at the Phase 5 gate). Changed, all in LINQ tests (`Entity/Linq`, `DynamicProperties.Linq`, `JsonProperties.Linq`, the geometry LINQ tests, `QueryiesOnDb_Infrastructure.ExpressionFilter_*`, `QueryNamesTest.EntityQuery_BuiltTwice…`, which compile LINQ expressions): 119 commands equivalent by the tool (parentheses, spaces); of the 398 the tool calls different, 89 are the same and 231 equivalent once the names are mapped: the values LINQ bound by a name of its own (`@{__ef_leqN}`, the `@` in the parameter's name) are the generator's (`{__ef_qmpN}`), and the projected columns of the provider are `columnN` instead of `{__ef_colN}` (the tool compares a parameter's name as it is, by design of step 1); 72 commands (18 groups) are a comparison of a dynamic property in a LINQ `Where` lowered to the subquery instead of the join; 6 commands (`DynamicPropertiesLinqTest.OrderBy_Int`, 2 groups) have the two side-table joins in the order the lowering meets the references (the WHERE first, then the ORDER BY) instead of the order LINQ compiled them, the joins and their conditions the same. Every other class the plan expected (the materialized multi-delete, `Take(0)`, a condition as a value) occurs in the new tests only. **Schema snapshot:** identical on all 7 connections. **Benchmark** against the Phase 0 baseline (two runs of Build): Build `SelectById` 19.92 / 19.83 µs (+8.4 … +8.9 %), `SelectJoinWhere` 32.51 / 33.05 (+7.0 … +8.8 %), `SelectTreeAggregate` 3.41 / 3.51 (−0.3 … +2.8 %), `UpdateByCondition` 2.00 / 1.93 (the Phase 5 gate measured 1.91 / 1.97 for the same code path: within the spread of two runs), `LinqProjection` 14.00 / 14.53 (117.86: −88 %, 59 KB allocated instead of 76); Execute `SelectById` 74.1 (+4.6 %), `SelectJoinWhere` 1356.5 (+2.3 %), `SelectTreeAggregate` 66.7 (+1.0 %), `UpdateByCondition` 17.7 (+5.0 %), `LinqProjection` 47.9 (218.6: −78 %). **Coverage and Sonar** (project `EF`): the first analysis (commit `2f42837`) had the quality gate failed on 4 new issues, new code coverage 88.0 %: a nested ternary in `ExpressionCompiler` (S3358), `IndexOf` for `Contains` (CA2249) and two literals used five times (S1192, `BETWEEN`, `EXISTS`) in `SqlEquivalence`; the `equivalent` command of the tools (`GoldenEquivalence`) and the comparison of a reference with an entity (`TryValueDbType`, the key type of an entity) uncovered. Fixed in `cd32ee5`: the issues; new tests `Tools/GoldenEquivalenceTests` (4; the tools project shows its internals to the test project) and `LinqRowsDbTests.AReferenceComparedWithAnEntity_IsComparedByItsKey` (6 connections). Second analysis, with its full tier (`Gehtsoft.EF.Test` 5324 passed, 15 skipped, 0 failed; `Sql.Test` 213 passed): quality gate **OK**, 0 new issues, new code coverage 89.5 %. Left uncovered in the code of this phase: the throws of the compiler for an expression it does not take (an unsupported operation, member, function or spatial predicate, a dynamic property read another way, a query argument of another type), a conversion to a date, a string or an enumeration, a builder of text as a subquery (raw SQL, the FTS select: Phase 7), a captured `InQueryName` read as a member (the branch of the old compiler, kept). **Acceptance (§7):** all existing tests pass; existing test files changed only as NG approved (§5), every changed pattern equivalent; the corpus only in the gate's classes; schema identical; the measure reached; the LINQ tests of geometry, JSON and dynamic properties pass unchanged. **Gate approved by NG 2026-12-19.** |
