# Phase 5 — Dynamic properties: lowering and multi-statement plans (plan)

*Drafted 2026-12-19. Status: **approved by NG 2026-12-19 with the recommendations of §8 (decisions 1–7; decision 3 after
an explanation: a text leaf always takes the materialized way); the five tests of §5 approved for change.** Part of `../PLAN.md` (approved, Gate 1). Phase 4 gate
accepted by NG 2026-12-19 ("Одобряем фазу 4"). The rules of `../PLAN.md` §1 apply; in particular §1.2: existing tests
are not changed without NG's explicit permission; new tests go into new files.*

## 1. Goal

`../DESIGN.md` §7.1 and §8:

- a dynamic property is an **expression of the model** (a logical node), not text and not a join made at the moment a
  method is called; a common pass of the entity layer (**lowering**) turns it into a join of the side table or a
  subquery, deciding on the **whole statement** when it is compiled;
- so the order of calls no longer matters: ORDER BY, GROUP BY and HAVING on a dynamic property do not need it in the
  resultset first;
- the fluent condition gets `IsNull` / `NotNull`;
- **behaviour change** of `../PLAN.md` §1.3: `NOT (property op value)` treats an absent property as NULL;
- the operations that need several statements (multi-delete, multi-update, insert / update / delete of one entity with
  properties) run an **execution plan** of statements of the model with values as value nodes, instead of builders with
  parameters named and bound by the library.

Text stays transitional (placeholders, resolved by `SqlDbQuery`) until Phase 9.

## 2. Scope

**In:**

- `DynamicPropertyConditionBuilder` (the fluent condition), the dynamic-property members of `SelectEntitiesQueryBase`
  (`AddDynamicPropertyToResultset` plain and aggregated, `AddDynamicPropertyToOrderBy`, `AddDynamicPropertyToGroupBy`,
  `HavingDynamicPropertyOf`), `DynamicPropertyProjection` (the fluent use of `EnsureJoin`).
- The lowering: every path that compiles or embeds an entity statement (§3 rule 2).
- `MultiDeleteEntityQuery`, `MultiUpdateEntityQuery`, the property rows of `InsertEntityQuery`, `UpdateEntityQuery`,
  `DeleteEntityQuery`; `DynamicPropertiesSaver` (`ConditionReferencesProps`, `BuildMatchedIdsSelect`, the row
  builders and binders).
- `Embed` (`ConditionEntityQueryBase`): it stops copying the bindings of dynamic-property conditions (they are value
  nodes after step 1).

**Out:**

- LINQ (`Linq/`, Phase 6). `ExpressionCompiler.ProcessDynamicPropertyGet` keeps the eager join of `EnsureJoin` and its
  alias text until Phase 6 (decision 4); the lowering reuses such a join for the same key (§3 rule 4).
- `DynamicPropertiesLoader` (the batch read of the bags): a select with a list of owner ids; it binds them by name, as
  `GetQuery(builder)` callers do. Not a condition, not text; no change.
- A public `SqlExpr` for a dynamic property (decision 5).
- The table management of the side table (Phase 3 is done; nothing changes).

### 2.1 Behaviour changes in this phase

1. **`NOT` over a dynamic-property comparison** (`../PLAN.md` §1.3), own step (step 3). With three owners (A has
   `color = 5`, B has `color = 7`, C has no `color`), `AndNot().DynamicPropertyOf<T>("color").Eq(5)` returns B, not B
   and C. Positive comparisons do not change. In a select the comparison reads the joined column; in an UPDATE or
   DELETE (no FROM to join into) the negation goes inside the subquery (§4, step 3).
   *Today the result already depends on the order of calls:* when the property was projected **before** the `Where`,
   the condition reads the joined column and `NOT` gives B; otherwise B and C. Step 1 makes the choice independent of
   the order (the join is used when the key is joined at all), so this one case (`NOT`, projected after the `Where`)
   moves to the new result already in step 1; step 3 makes it general.
2. **ORDER BY, GROUP BY, HAVING without a prior projection** work instead of throwing `InvalidOperationException`
   (step 1; four existing tests assert the throw, §5).
3. Not a change: an absent property in the fluent `IsNull` means "the owner has no row with this name, whatever its
   type" (`../DESIGN.md` §7.1, confirmed by NG 2026-12-17). New API, nothing changes for existing callers.

Nothing else changes behaviour: the rows of every query, the `Execute` result of every operation (multi-delete: the
driver's count of the command, 4 or −1 on an Oracle block, as today; multi-update: the matched count), the values read
back (decoders), the comparison of a HAVING value with the **encoded** stored value (documented today on
`HavingDynamicPropertyOf`; no encoding added there).

## 3. Rules

1. **One value, one node.** A value of a condition is a `SqlValue` node, and every statement that holds the condition
   holds the **same node** (by identity). Lowering and the plans never copy a value node: the lowered statement is a new
   tree over the same leaves. So the writer's rule "a value node written twice in one command is one parameter" and the
   gate fix `SqlCompileOptions.SharedValueNames` keep working. Pins: `MultiDeleteCascadeParametersTest` (two
   `Execute`s), `MultiModifyRegularValueConditionTest`, `LiveSubqueryDbTests`.
2. **One choke point for lowering.** A builder that takes a dynamic-property node is **marked**; embedding a marked
   builder marks the outer one (`Embed`, `Query(builder)`, the select of matched ids, the insert-select source, a union
   part, a view body, the count query). The compile of a marked builder lowers its statement first; an unmarked builder
   pays nothing (no walk; Build `SelectJoinWhere` is at +7–8 % of the 10 % budget). The generator **throws** on a
   dynamic-property node, so a path that misses the lowering fails loudly (a test pins it).
3. **Lowering never changes its input.** It returns a new statement; the builder's statement stays as the caller built
   it, so a second compile (paging changed before the first compile, a second `Execute`) lowers again and gives the same
   text. Result columns of the lowered statement keep their `Origin`, so the decoders and `ReadOneDynamic` names are
   found as in Phase 4.
4. **Per key** (owner source, property name, value type), on the whole statement, nested statements each on their own:
   - a join (`LEFT JOIN props ON owner = pk AND name = @name`), once, when the key occurs anywhere but a simple WHERE
     comparison (resultset, ORDER BY, GROUP BY, HAVING, inside a function or an aggregate), or when the key already has
     a join (an eager LINQ join, until Phase 6); every occurrence then reads the joined column;
   - otherwise each simple WHERE comparison becomes `pk IN (SELECT owner FROM props WHERE name = @name AND column op
     @value)`; under a `NOT`, see step 3;
   - in an UPDATE or DELETE only the subquery form exists; a key anywhere else there throws (as it cannot be built
     today).
5. **The compared value is encoded when the condition is built**, as today (`DynamicPropertiesValueMapper.Encode`: the
   value picks the value column and the key's type); a projected column decodes by its declared type, as today.
6. **Plans compile their own statements** (step 4). The owner statement is not prepared alone to be thrown away, and
   no statement of a plan binds a parameter named by the library; the values the caller bound by name (`Parameter(name)`
   then `BindParam(name, …)`, `AddUpdateColumn<T>(property, value)`) are the only ones copied (decision 2).

## 4. Steps

Every step: build, the fast tier, the dynamic-property suite (209 test methods in `DynamicProperties/`) and
`QueryModel/` on all connections; the full tier at the end of steps 1, 3 and 4.

### Step 0 — Safety net and measures

New tests (new files), green on today's code:

- text of every dynamic-property shape the fluent API makes today, on all 7 dialects (golden, as Phase 4's
  `EntityTextGoldenTests`): WHERE subquery, WHERE on a projected key, resultset plain / aggregated / `COUNT`, ORDER BY,
  GROUP BY and HAVING after a projection, two types of one property, the condition inside an entity subquery, the
  combined multi-delete, the matched-ids select of the materialized multi-delete and of multi-update, the property rows
  of insert / update / delete;
- rows on all six connections: a condition before and after a projection of the same key, `AND` / `OR` / groups of
  property and regular conditions, the property condition in an entity subquery (`In`, `Exists`), multi-delete and
  multi-update by a property condition and by a regular one, two `Execute`s of each;
- the three-owner tests of §2.1 item 1 for a select, a multi-delete and a multi-update, and the order-independence
  tests (the same query built in different call orders gives the same rows), committed **skipped** with the step that
  enables them (as `InsertSelectValuesTest` was in Phase 4);
- `ENTITY_WHERE_PROBLEM.md`'s case on `mysql8@25` and `mariadb@25`: one predicate in two statements of one command
  (multi-delete by a regular condition with a value), and by a property condition (the materialized way).

The measure of §6: its numbers at step 0.

### Step 1 — The logical node and its lowering

- `SqlDynamicPropertyRef` (internal node: owner source, name, value type, side table): equality, clone, walk; the
  generator throws on it.
- The lowering (entity layer), rules 2–4; the mark on builders and its propagation.
- The fluent API onto the node: `DynamicPropertyConditionBuilder` compares the node with a `SqlValue`; the resultset
  members add a column of the node (an aggregate wraps it; `COUNT` stays `COUNT(DISTINCT …)`) with its decoder; ORDER BY,
  GROUP BY and HAVING take the node. The projection-first requirement is lifted (§5 items 1–4; behind an internal switch
  until NG approves them).
- Under a `NOT` in step 1: the subquery form, unless the key is joined (§2.1 item 1).
- `NextParam` and the eager `BindParam` of the fluent paths are gone; `TryGetDynamicPropertyJoin` and the join
  registry serve only the LINQ adapter (`EnsureJoin`, decision 4).
- `Embed` stops copying the bindings of dynamic-property conditions; it still copies what the caller bound by name
  (decision 2).

Tests: the order-independence tests unskipped; a dynamic-property node reaching the generator throws; a lowered
statement compiled twice gives the same text; the builder's statement is unchanged by a compile.

### Step 2 — `IsNull` / `NotNull`

`DynamicPropertyConditionBuilder.IsNull()` → `pk NOT IN (SELECT owner FROM props WHERE name = @name)`, `NotNull()` →
`pk IN (…)`; two-valued, so the same form in every position and statement, under `NOT` too. Tests on all six
connections (with a property of each type, absent, and under `AndNot`), multi-delete and multi-update by them.

### Step 3 — Behaviour change: `NOT` over a dynamic-property comparison

- Select: a comparison under a `NOT` reads the joined column (the key is joined).
- UPDATE, DELETE: the `NOT` is pushed down to the comparisons (De Morgan; in SQL's three-valued logic it gives the same
  truth value), and a negated property comparison becomes `pk IN (SELECT owner FROM props WHERE name = @name AND NOT
  (column op @value))`. After the push-down the condition has no `NOT` above an `IN`, so an UNKNOWN that the join would
  give and the FALSE that the subquery gives exclude the same rows.
- The three-owner tests of step 0 unskipped (red on step 2's code: recorded in §10); §5 item 5.

### Step 4 — Execution plans

- `EntityOperationPlan` (internal, `../DESIGN.md` §8): ordered steps `Execute(statement or batch)`,
  `MaterializeKeys(select)`, `ForEachBatch(keys, size, statement template)`, optionally in a nested transaction; one
  implementation for sync and async.
- Onto plans: `MultiDeleteEntityQuery` (combined command; or materialized keys, then property rows and owners by key
  batches, the one-statement props delete where the dialect allows self-reference), `MultiUpdateEntityQuery` (keys, the
  owner update by the condition, property changes by key batches), and the property rows of insert, update and delete of
  one entity. Values are value nodes: the row-suffixed names (`name_0`, `v_int_0`, …, `muown_0`, `mdid_0`) and the
  shared `owner` parameter go.
- "Reads the side table" is a walk of the model: a dynamic-property node, a nested statement over the side table, or a
  text leaf (decision 3). `ConditionReferencesProps` and `BuildMatchedIdsSelect` move into the planner; the
  `SqlDbQuery.UnbindValues` of the Phase 4 gate goes (the plan does not prepare the owner statement alone).
- **Deviation from `../PLAN.md`:** step 4 there names insert and delete of one entity; update of one entity is in too
  (decision 6). The owner condition is already referenced, not copied (Phase 4, step 4a).

### Step 5 — Gate

- Full tier twice; corpus diff against the Phase 4 gate corpus (`phase4-gate2/run2`). Expected classes:
  - the WHERE of a key that is also projected reads the joined column whatever the order of calls (before: a subquery
    when the `Where` came first);
  - the side-table joins after the other sources in FROM (they are added at compile, not at the call);
  - the names of the name / value parameters of the property subqueries and of the property rows (library names →
    generator names), and the numbering of the subquery aliases;
  - `NOT` over a property comparison (step 3): the joined column in a select, the negation inside the subquery in an
    UPDATE or DELETE;
  - a multi-delete or multi-update whose condition has a text leaf takes the materialized way (decision 3);
  - the new tests.
  Any other difference blocks the gate.
- Schema snapshot compare (nothing expected).
- Benchmark: Build and Execute within 10 % of the baseline (`UpdateByCondition` as NG accepted it at the Phase 4 gate,
  1.91 µs; not worse).
- Coverage and Sonar (quality gate on new code); the measure of §6.

## 5. Existing tests to change (needs NG's explicit approval, test by test)

| # | Test | Today | Proposed | Still covered by |
|---|---|---|---|---|
| 1 | `DynamicProperties/DataSelecting/DynamicPropertiesProjectionSqlTest.cs` `OrderBy_NotProjected_Throws` | ORDER BY of a property not in the resultset throws | delete | new: the ORDER BY of a key not projected joins the side table once and orders by its column (text and rows) |
| 2 | `… GroupBy_NotProjected_Throws` | the same for GROUP BY | delete | new: the same for GROUP BY |
| 3 | `… OrderBy_ProjectedDifferentType_Throws` | ORDER BY under a type other than the projected one throws | delete | new: a second join for the second type, the order reads it |
| 4 | `… Having_NotProjected_Throws` | HAVING on a property not in the resultset throws | delete | new: the HAVING joins the side table and aggregates its column |
| 5 | `DynamicProperties/DataManagement/DynamicPropertiesFilterTest.cs` `AndNot_IncludesUnset` | `AndNot()…Eq("red")` returns blue, green **and the owner with no color** | the expected set `{ Blue10, Green }`, the comment says an absent property is NULL; name `AndNot_TreatsUnsetAsNull` | the three-owner tests of step 0 (select, multi-delete, multi-update, all connections) |

Items 1–4 go red in step 1, item 5 in step 3. Until NG approves an item, its change waits behind an internal switch
(`../PLAN.md` §1.3) and the test stays as it is. No other existing test is expected to change; one that turns red is
reported to NG with the reason before anything is done about it (§1.2).

## 6. Measure of the phase

1. `EntityStringApiCountTest` (branch test) no longer excludes `DynamicPropertyConditionBuilder.cs`,
   `DynamicPropertiesSaver.cs`, `MultiDeleteEntityQuery.cs`, `MultiUpdateEntityQuery.cs`. Today they hold 10 calls of
   the low-level string API (`DynamicPropertyConditionBuilder` 4, `MultiDeleteEntityQuery` 2, `MultiUpdateEntityQuery`
   4, of them 1 in a public forwarder); `DynamicPropertyProjection.cs` (2) stays excluded as the LINQ adapter (Phase 6).
   Allowed at the gate: `SelectEntitiesQueryBase` 7 → 2 (the two LINQ adapters, Phase 6); `ConditionEntityQueryBase`
   6 → 6 and one copy in the plan executor (decision 2); the four files 0 apart from that copy. Total 26 → 22 or less.
2. Parameters named and bound by the library in the dynamic-property paths (`BindParam` / `BindNull` with a name made
   by the library in the files of §2 "In"): 18 today → 0. Left: `AddUpdateColumn<T>(property, value)` binds the value
   by the property's name, public behaviour, unchanged.
3. `Replace` / `Contains` / `IndexOf` / `Substring` / `StartsWith` on SQL text in `EntityDiscovery/`: 1 today
   (`ConditionReferencesProps`, `text.Text.Contains(table.Name)`) → 0 (decision 3).

## 7. Acceptance

- All existing tests pass; no existing test file changed except the tests of §5 that NG approved.
- Corpus: only the classes of step 5. Schema snapshot identical.
- The numbers of §6. No dynamic-property join made at a call outside the LINQ adapter; the generator never sees a
  dynamic-property node.
- Benchmark, coverage and Sonar as in step 5. NG approves the gate.

## 8. Decisions for NG

1. **The five tests of §5**, test by test. *Recommendation:* approve all five now, so no internal switch is needed: items
   1–4 assert the requirement the phase lifts (`../PLAN.md` Phase 5 names them); item 5 asserts the result that
   `../PLAN.md` §1.3 changes.
2. **Parameters the caller bound by name are still copied** where a statement runs on another `SqlDbQuery` (`Embed`;
   the plan's statements inside a transaction, which need a query created inside it). They are not text: the public API
   keeps `Parameter(name)` + `BindParam(name, …)`. *Recommendation:* accept; the measure counts the copies with the
   reason (§6 item 1). *Alternative:* a named parameter becomes a node that carries its binding, which changes when a
   caller's `BindParam` after `Embed` takes effect; not worth it before Phase 9.
3. **A text leaf in the condition of a multi-delete or multi-update** (a caller's raw text, string API until Phase 9).
   Today the text is searched for the side table's name to choose the way. *Recommendation:* a text leaf always takes
   the materialized way (always correct, one more round trip for such a condition); the search goes. *Alternative:* keep
   the search until Phase 9 (the measure's item 3 stays 1).
4. **LINQ keeps the eager join until Phase 6** (`EnsureJoin` and its alias text, used by `ExpressionCompiler` only).
   `../PLAN.md` Phase 5 says `EnsureJoin` is replaced; LINQ builds text until Phase 6 and needs the alias when it
   builds. *Recommendation:* yes; the lowering reuses a LINQ join of the same key, so a LINQ query never gets a second
   join of a key.
5. **No public expression for a dynamic property** in this phase (a `SqlExpr` usable inside `SqlExpressions`).
   *Recommendation:* not now; nobody asked for it, and the fluent members cover resultset, order, group, having and
   where. Phase 8 (the expression API for callers) can add it.
6. **Update of one entity with properties onto a plan** too (`../PLAN.md` names insert and delete). *Recommendation:*
   yes; it uses the same row builders as insert and the same named parameters that the step removes.
7. **Deviations from `../PLAN.md` Phase 5**, to record there once approved: decisions 4 and 6; `RealignQualifier` was
   already removed in Phase 4 (step 4a); "no `Replace` / `Contains` on SQL text in `EntityDiscovery/`" depends on
   decision 3.

## 9. Risks

| Risk | Mitigation |
|---|---|
| A path compiles or embeds an entity statement without lowering it | rule 2: the mark travels with embedding; the generator throws on the node; tests per path (own query, entity subquery, builder subquery, count, insert-select, matched-ids select) |
| A value is copied by the lowering or a plan, and gets two parameters again (the Phase 4 gate deviation) | rule 1; the pins of rule 1; the corpus scan for bound parameters the text does not use (75 at the Phase 4 gate, none of this phase) |
| Build gets slower | unmarked builders pay nothing (rule 2); benchmark at step 1 and step 4, not only at the gate |
| A join changes the rows: several rows of one owner and name | the library keeps one row per owner and name (update clears then inserts); the projection and LINQ join this way today |
| The `NOT` push-down in UPDATE / DELETE gives other rows than the join would | the three-owner tests on all connections for select, multi-delete and multi-update, and groups (`NOT (p = v AND q = w)`, `NOT (p = v OR name = x)`) |
| MySQL rejects a statement that reads the table it changes (error 1093) | the plan keeps today's shapes per capability (`SelfReferenceInDeleteAllowed`); `ENTITY_WHERE_PROBLEM.md` case on `mysql8@25` and `mariadb@25` |
| Oracle blocks and MySQL multi-statement commands of the property rows | packaging unchanged (`MultiSqlQueryBuilder`); `DynamicPropertiesMultiStatementDebugTest` and the CRUD suite on all connections |
| Decoders lost when the resultset is rebuilt by the lowering | `Origin` of the result columns (rule 3); projection tests of every type on all connections |

## 10. Outcome

| Step | Commit | What was done |
|---|---|---|
| 0 | `2e44ef0` | New, in `QueryModel/DynamicProps/`: `DynamicPropertyTextGoldenTests` (20 shapes × 7 dialects, `dynamic-property-text.golden.txt`; the three shapes that throw today are recorded as the throw) and `DynamicPropertyRowsDbTests` (four owners, all six connections: a condition before and after a projection of its key, AND / OR / groups with regular columns, a negated conjunction that gives the same rows under both semantics, the condition in an entity subquery (`IN`, `NOT IN`), a count, decoded projected values, multi-delete by a regular condition and by a property condition (the `ENTITY_WHERE_PROBLEM.md` case, `mysql8@25` and `mariadb@25` included) and by a negated conjunction, multi-update by a property condition with column and property changes, of columns only, by a regular condition, each run twice where it matters). Seven tests are committed skipped: four for step 1 (ORDER BY, GROUP BY, HAVING without a projection, ORDER BY under another type), three for step 3 (`NOT` over a comparison in a select, a multi-delete and a multi-update). With the skip taken off they fail on today's code on all six connections (42 runs) for the stated reason: the `InvalidOperationException` of the projection requirement, and the owner without the property selected, deleted or updated. **Adjusted:** the golden covers what a query prepares; the commands that multi-delete, multi-update and the property rows of insert / update / delete send when they execute are compared through the SQL corpus of the dynamic-property and `QueryModel` tests (`EF_SQL_CORPUS`) against the Phase 4 gate corpus at steps 1, 3 and 4, not by a golden (the dummy driver returns no rows to the matched-ids select). Measure at step 0: low-level string API in the four Phase 5 files 9 as the counter counts (`DynamicPropertyConditionBuilder` 4, `MultiDeleteEntityQuery` 2, `MultiUpdateEntityQuery` 3; `DynamicPropertyProjection` 2, stays excluded), the rest of `EntityQueries` 26; parameters named and bound by the library in the dynamic-property paths 18; text search in `EntityDiscovery/` 1. `DynamicProperties` and `QueryModel` on all connections: 1257 passed, 22 skipped (7 of them new), 0 failed. |
| 1 | `76be1b0` | The internal node `SqlDynamicPropertyRef` (`QueryModel/Nodes/SqlLogicalNodes.cs`: the owner's key as a reference to its source, the side table, the name as one `SqlValue` for the life of the reference, the value type and its column; equal by owner key, name and type); the generator's dispatcher throws on it. `DynamicPropertyLowering` (entity layer) is called first in `SqlGenerator.Rewrite` for a statement marked `NeedsLowering`; a builder is marked when the fluent API adds a property (`AQueryBuilder.NeedsLowering`), each `BuildStatement` of select / update / delete copies the mark, and so do `SqlCloner` (also the parts of a union) and `SqlRewrites.CopyShape` / the update and delete copies (Oracle copies the source of an INSERT … SELECT before it is rendered: without it that source reached the generator unlowered; a test catches it). A nested statement is lowered by its own mark when it is rendered, so `StatementToEmbed` needed nothing. Select: per key, a LEFT JOIN of the side table after the statement's own FROM items, once, when the key is read in the resultset, GROUP BY, HAVING, ORDER BY or anywhere in the WHERE but a comparison with a value; then every reference reads the joined column; otherwise each comparison is `owner IN (SELECT owner FROM side WHERE name = @n AND column op @v)`. UPDATE / DELETE: the subquery only, anything else throws. The input is never changed; a result column that reads a property is `Copy` of the builder's column. A condition read alone (`ConditionBuilder.ToString`, the support check of a function in `Wrap`) lowers every comparison to its subquery and any other reference to the scalar subquery of the value. The fluent API takes the node: `DynamicPropertyConditionBuilder` (`Expression(node).Is(op).Value(encoded)`, no `NextParam`, no `BindParam`), the resultset (plain; aggregate; `COUNT` stays `COUNT(DISTINCT …)`), ORDER BY, GROUP BY, HAVING; the projection-first requirement is gone and `RequireDynamicPropertyJoin` / `TryGetDynamicPropertyJoin` with it; the join registry serves only the LINQ adapter (`EnsureJoin`). Multi-delete and multi-update: `ConditionReferencesProps` sees the node, the matched-ids select takes the owner's mark. **Deviations:** no internal switch for §5 items 1–4 (NG approved them with the plan); `TryGetDynamicPropertyJoin` is removed, not kept for LINQ (LINQ never called it). Tests: §5 items 1–4 deleted as approved; the four `Step1` rows tests unskipped (pass on all six connections); new `DynamicPropertyLoweringTests` (26: the generator throws on an unlowered node, an unmarked query stays unmarked, the same text compiled twice and the statement unchanged, subquery vs one join, two types two joins, the copied result column linked to its root, the comparison value and the name one node each over two lowerings, a condition and a HAVING read alone, UPDATE / DELETE outside a comparison throws, multi-delete, INSERT … SELECT source and union parts on 7 dialects, a cloned statement). Golden re-recorded: 4 blocks × 7 dialects changed, all intended: ORDER BY, GROUP BY and HAVING without a projection now join the side table instead of throwing, and a condition before a projection of its key reads the joined column (§2.1 item 1); the other 112 blocks are byte for byte the same. Branch test adjusted: `EntityStringApiCountTest` allows `SelectEntitiesQueryBase` 3 (was 7): the Linq adapters `AddExpressionToResultset`, `AddGroupByExpr` and the dynamic-property column Linq compiles, which until now shared its line with the fluent column (the plan's gate target says 2; this third one is Linq's, Phase 6). Measure: string API in `DynamicPropertyConditionBuilder` 4 → 0; parameters the library names and binds in the dynamic-property paths 18 → 15. Full tier: `Gehtsoft.EF.Test` 5084 passed, 18 skipped, 0 failed; `Gehtsoft.EF.Db.SqlDb.Sql.Test` 213 passed. Corpus against `phase4-gate2/run2`: `Gehtsoft.EF.Test` same 77928, changed 0, missing 0, extra 1560 (the new tests of steps 0 and 1); `Sql.Test` same 653150, nothing else. Benchmark (none of its queries holds a property; the step adds one flag test per compiled statement), Build against Phase 0: SelectById 19.229 µs (18.287), JoinWhere 32.967 (30.386, +8.5 %; +7–8 % accepted at the Phase 4 gate), Tree 3.408 (3.416), UpdateByCondition 1.930 / 10.19 KB (1.91 accepted), Linq 119.896 (117.858); Execute 76.0, 1377.9, 66.7, 17.5, 221.6 µs (70.8, 1326.2, 66.0, 16.9, 218.6). |
| 2 | `1c58f31` | `DynamicPropertyConditionBuilder.IsNull()` / `NotNull()`: `owner NOT IN` / `IN (SELECT owner FROM props WHERE name = @name)`, built as a plain condition of the model (`DynamicPropertyLowering.OwnersWithName`): it has no type to choose a value column by, so there is nothing to lower and the builder is not marked; two-valued, the same form under `NOT`, next to a projection of the key, in a select, a multi-delete (which takes the materialized way, as the condition reads the side table) and a multi-update. The resolution of the owner's key is shared with the reference (`DynamicPropertyReferences.OwnerKey`). Tests: rows on all six connections (`DynamicPropertyRowsDbTests`, 4 new: presence of a string, integer, real, boolean and date property and of an absent name; under `AndNot`, with other conditions and next to a projection; multi-delete by `NotNull` and by `IsNull`, run twice; multi-update by `IsNull` and by `NotNull`); `DynamicPropertyLoweringTests` +1 (the check is a plain `IN` / `NOT IN`, the statement is not marked); golden +3 shapes × 7 dialects (`is-null-not-null`, `is-null-with-a-projection`, `is-null-multi-delete-owner-statement`), no recorded block changed. Full tier: `Gehtsoft.EF.Test` 5109 passed, 18 skipped, 0 failed; `Sql.Test` 213 passed. Corpus against `phase4-gate2/run2`: same 77928 / 653150, changed 0, missing 0, extra 2076 (the new tests of steps 0–2). Benchmark not run again: the step changes none of its paths. |
| 3 | `de9355e` | Behaviour change (§2.1 item 1). Select: a comparison under a `NOT` joins its key, so it reads the joined column and an owner without the property makes it unknown. UPDATE, DELETE and a condition read alone (`DynamicPropertyLowering.LowerWithoutJoin`): the negations above a property comparison are pushed down (De Morgan: `NOT (a AND b)` is `NOT a OR NOT b`, `NOT NOT a` is `a`; a negation over a part without a property stays as it is), and a negated comparison becomes `owner IN (SELECT owner FROM props WHERE name = @name AND NOT (column op @value))`. With no `NOT` above a subquery, its FALSE for an owner without the property excludes the rows the join's UNKNOWN excludes. The `IsNull` / `NotNull` checks of step 2 are leaves to it. Tests: the three `Step3` rows tests unskipped; on step 2's code they are red on all six connections (18 runs: the owner without the property selected, deleted, updated), on this step green; §5 item 5 done as approved: `DynamicPropertiesFilterTest.AndNot_IncludesUnset` is `AndNot_TreatsUnsetAsNull`, expected `{ Blue10, Green }`, red on step 2's code. Golden: `where-not` re-recorded on 7 dialects (the subquery under `NOT` is now a join, the only recorded block that changed), +2 shapes × 7 dialects (`not-multi-delete-owner-statement`, `not-group-multi-update-owner-statement`: a `NOT` group of a property comparison, a column comparison and an `IsNull` pushed down). Full tier: `Gehtsoft.EF.Test` 5127 passed, 15 skipped, 0 failed; `Sql.Test` 213 passed. Corpus against `phase4-gate2/run2`: `Gehtsoft.EF.Test` same 77917, changed 0, missing 11 (all of `AndNot_IncludesUnset`, renamed; under its new name its select is the join form), extra 2411 (the new tests of steps 0–3 and the renamed one); `Sql.Test` same 653150. Benchmark not run again: the step changes only the lowering, which none of its queries reaches. |
| 4 | `90d5144` | `EntityOperationPlan` (internal, `EntityQueries/EntityQuery/`): ordered steps `Execute(statement)`, `Call(action)` (the operation's own statement bound to an entity), `MaterializeKeys(select)` (optionally stops the plan when there is no key), `ForEachBatch(keys, 50, template)`, optionally in a (nested) transaction; one implementation for sync and async (`Run` / `RunAsync`); each step compiles its statement when it runs and runs it on a query created then; the result is the sum of the steps that count. The only copy of parameters is there: the parameters the caller bound by name, to the steps that hold the caller's condition or values (`SqlDbQuery.CopyParametersFrom(query, callerBoundOnly)`: the values the compiled command of the operation's query bound are not copied). `DynamicPropertiesPlanner` (new, `EntityDiscovery/`): `ReadsSideTable` (was `ConditionReferencesProps`; decision 3: any text leaf counts as reading the side table, no text search), `MatchedIdsSelect` (was `BuildMatchedIdsSelect`), the delete cascade, the plans of multi-delete (keys first, then the rows by the condition where the dialect allows a self-reference or by key batches, then the owners by key batches) and multi-update (keys, the owner update by the condition, the property changes by key batches), and the rows of insert / update / delete of one entity. `DynamicPropertiesSaver` keeps the bag guards and builds the row statements from value nodes: the owner key, a name and the type / value columns are `SqlValue`s; one owner node per entity or per key of a batch, one name node and one set of value nodes per property, shared by the statements of a command (so they are one parameter each); `name_0`, `v_int_0`, `owner`, `muown_0`, `muclr_0`, `mdid_0` are gone. Single entity: the owner statement stays on the entity's query with its binder; insert and update run a plan of the rows command (no transaction, as before), delete runs the rows delete and the owner delete in a transaction (as before). **Deviation (how, not what):** the multi-delete by a condition that does not read the side table is not a plan step but the query's own command: `PrepareQuery` of an owner of dynamic properties prepares the cascade once (compiled, bound, frozen) and `Execute` runs it, so `query.Query` is the command that ran and a second `Execute` binds nothing new; before, `PrepareQuery` prepared the owner delete alone and `Execute` replaced it. With nothing prepared alone and thrown away, `SqlDbQuery.UnbindValues` (Phase 4 gate) is removed. Tests: new `DynamicPropertyPlanTests` (5, dummy: which conditions read the side table, a text leaf included) and `DynamicPropertyPlanDbTests` (4 × 6 connections: the cascade prepared first is one command that carries its value once, three times; a delete by a text leaf reads the keys first and counts the owners; a delete by a property that fails on a referenced owner changes nothing, sync and async; an update by a parameter the caller bound, after `PrepareQuery`, and a removal, async). Branch tests adjusted: `MatchedIdsSelectTests` calls `DynamicPropertiesPlanner.MatchedIdsSelect` (the call site only); `EntityStringApiCountTest` (§6 item 1) no longer excludes `DynamicPropertyConditionBuilder.cs`, `DynamicPropertiesSaver.cs`, `MultiDeleteEntityQuery.cs`, `MultiUpdateEntityQuery.cs` (0 each) and allows `EntityOperationPlan.cs` 1. Measure: string API in `EntityQueries` 23 (`ConditionEntityQueryBase` 6, `EntityOperationPlan` 1, `SelectEntitiesQueryBase` 3 (Linq, see step 1), `EntityConditionBuilder` 11, `EntityQueryWithWhereBuilder` 1, `SelectEntityQueryBuilderBase` 1); parameters the library names and binds in the dynamic-property paths 15 → 0 (left: `AddUpdateColumn<T>` binds the caller's value by the property's name, public behaviour); text search in `EntityDiscovery/` 1 → 0. Full tier: `Gehtsoft.EF.Test` 5156 passed, 15 skipped, 0 failed; `Sql.Test` 213 passed. Corpus against `phase4-gate2/run2`: `Gehtsoft.EF.Test` same 74759, changed 3158, all of them the names of the parameters of the property rows and of the key batches (library names → generator names; the text with the names taken out is the same), in 20 groups also fewer parameters (a multi-update batch: a name and a value are one parameter for all owners, for example 351 → 55); missing 11 (the test renamed in step 3); extra 2927 (the new tests of steps 0–4 and the renamed one); no command of an existing test changed its way (no new select of keys); `Sql.Test` same 653150. Benchmark (the step changes no benchmarked path), Build: SelectById 20.610 / 19.851 µs in two runs, JoinWhere 34.585 / 36.441, Tree 3.592 / 3.655, UpdateByCondition 1.974 / 2.199, Linq 131.434 / 127.054; the code of step 3 on the machine in the same state: 20.471, 36.734, 3.877, 2.262, 144.820, so the machine was slower than at step 1, not the code; Execute 77.0, 1385.7, 70.1, 17.6, 226.9 µs. The gate measures again on a quiet machine. |

**Gate.** Raw results in `TestResults/query-model/phase5-gate/` (full tier, corpus, schema, benchmark) and
`sonar5b/` (coverage and Sonar), not committed. The code is `90d5144` with the gate fixes of this commit.

- **Full tier** twice with the corpus: `Gehtsoft.EF.Test` 5156 passed, 0 failed, 15 skipped; `Sql.Test` 213 passed;
  both runs the same. A first attempt is set aside (`phase5-gate/spoiled/`): its first run stopped in the xUnit runner
  ("Test process did not return valid JSON") while the test process went on alone, beside the second run, on the same
  databases (three "table does not exist" failures in tests of other features, each in a table the other process
  dropped). The first clean run met the tables that attempt left: `CatalogParityTest` sent 1911 commands fewer (its
  DDL depends on what exists); the second clean run did not.
- **Existing tests:** since the branch point (`091f3ad`) four existing test files changed: the two of Phase 4 (§5 of
  its plan) and the two of this phase's §5 (`DynamicPropertiesProjectionSqlTest`, four tests deleted;
  `DynamicPropertiesFilterTest`, `AndNot_IncludesUnset` → `AndNot_TreatsUnsetAsNull`), all approved by NG.
- **Corpus** (the second clean run against `phase4-gate2/run2`): `Gehtsoft.EF.Test` 3158 changed, 11 missing, 2928
  extra; `Sql.Test` same 653150, nothing else. Every changed command is in the class "the names of the parameters of
  the property subqueries and of the property rows" (checked group by group with a normalising compare: the statement
  is the same once the parameter names are set aside): the rows of insert, update and delete of one entity and of
  multi-update (fewer parameters in 20 groups: a name and a value are one parameter for all owners of a batch), the key
  batches of multi-delete and multi-update, the property subqueries. Missing: the test renamed in step 3. Extra: the
  new tests (`DynamicPropertyRowsDbTests`, `DynamicPropertyPlanDbTests`, the renamed test) and one command of
  `LeaseInstanceLockTest`, whose number of commands depends on timing. The other classes the plan expected (the WHERE of
  a key also projected, the place of the joins in FROM, a text leaf on the materialized way) occur in the new tests
  only: no existing test reaches them.
- **Bound parameters the text does not use:** 95 commands (71 at the Phase 4 gate by the same scan, which counts a
  little differently from its 75). The 24 new ones are new tests of the same old case that the Phase 4 gate already had
  in `DynamicPropertiesMultiUpdateTest` (12): a multi-update with `AddUpdateColumn<T>` binds the value by the property's
  name on the query, and the select of matched keys, which holds only the condition, gets it with the copy of the
  parameters the caller bound (decision 2). Not changed here: copying only the parameters a statement uses needs the
  generator to report the names a compile writes, also inside a text leaf; **NG 2026-12-19: moved to Phase 9**, when the
  string API and its text leaves go (`../PLAN.md`, Phase 9 step 4).
- **Schema snapshot:** identical on all 7 connections.
- **Benchmark** against the Phase 0 baseline (NG: the network was loaded, so the numbers move between runs): Build
  `SelectById` 19.07 / 19.35 µs (+4.3 … +5.8 %), `SelectJoinWhere` 32.32 / 32.75 (+6.4 … +7.8 %), `SelectTreeAggregate`
  3.37 / 3.43 (−1.5 … +0.4 %), `UpdateByCondition` 1.91 / 1.97 (1.91 accepted at the Phase 4 gate), `LinqProjection`
  118.86 / 117.29 (−0.5 … +0.8 %); Execute `SelectById` 71.4 (+0.8 %), `SelectJoinWhere` 1370.2 (+3.3 %),
  `SelectTreeAggregate` 66.0 (0 %), `UpdateByCondition` 17.0 (+0.9 %), `LinqProjection` 241.3 (+10.4 %, StdDev 15.2 µs);
  a second Execute run was 12–18 % slower on every query (`LinqProjection` 256.6, against `SelectById` 83.8: the same
  ratio as the baseline). No benchmarked query reaches the code of this phase.
- **§6, the measure:** string API in `EntityQueries` 23 (`ConditionEntityQueryBase` 6, `EntityOperationPlan` 1 (the
  copy, decision 2), `SelectEntitiesQueryBase` 3 (the LINQ adapters, Phase 6; the plan's target says 2, see step 1),
  `EntityConditionBuilder` 11 (Phase 7), `EntityQueryWithWhereBuilder` 1 and `SelectEntityQueryBuilderBase` 1 (Phases 9
  and 6)); the four dynamic-property files are counted and hold 0; parameters the library names and binds in the
  dynamic-property paths 18 → 0; text search in `EntityDiscovery/` 1 → 0. No dynamic-property join is made at a call
  outside the LINQ adapter; the generator throws on a dynamic-property node (`DynamicPropertyLoweringTests`).
- **Coverage and Sonar** (project `EF`): the first analysis had one new issue (CA2263 in `DynamicPropertyLoweringTests`,
  step 1) and showed the asynchronous insert of an entity with properties and the walk of a nested statement in
  `ReadsSideTable` uncovered. Fixed in this commit: the issue; new tests `TheRowsOfOneEntity_AreWrittenAsynchronously`
  (insert, update, delete, all six connections), `ASubqueryOfAnotherTable_DoesNotReadTheSideTable`,
  `ASubqueryThatReadsAProperty_ReadsTheSideTable`; the unused `EntityOperationPlan.Keys` removed. Second analysis, with
  its full tier (`Gehtsoft.EF.Test` 5164 passed, 0 failed, 15 skipped; `Sql.Test` 213 passed): quality gate **OK**,
  0 new issues, new code coverage 90.9 %. Left uncovered in the code of this phase: argument guards, a hierarchical
  query inside a multi-delete condition, a name both set and removed in one multi-update, and the throws of the lowering
  for a property in the ON of a join or as the new value of an UPDATE column.
- **Acceptance (§7):** all existing tests pass, no existing test file changed outside the approved §5 lists; the corpus
  only in the named classes; schema snapshot identical; the measure as above; Sonar quality gate OK. **Gate approved by
  NG 2026-12-19.**
