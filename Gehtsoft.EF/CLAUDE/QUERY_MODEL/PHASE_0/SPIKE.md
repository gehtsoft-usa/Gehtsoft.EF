# Phase 0 — spikes

*2026-12-17. The spike code is in commit `8c62b45` (`Gehtsoft.EF.Test/QueryModel/Spike/`) and was
deleted in the next commit. Each spike had a fixed question, a success and a stop criterion
(`PHASE_0_PLAN.md`, step 7). **All three succeeded; none needs a change of the design's structure.**
Spike B corrects one detail of `DESIGN.md` §9.2 (below).*

## Spike A — result columns survive copying

**Question.** Lowering and rewrite return copies of a select, while the binder holds the result-column
objects of the original. Can the compiled ordinals be mapped back through an origin link alone, with
columns added by the passes invisible to the binder?

**Built.** A select of three columns of `qmsp_item`, a `SelectQueryResultBinder` set up on those three
column objects. A "lowering" pass copies the select, joins `qmsp_tag` and inserts its column **first**;
a "rewrite" pass copies again and appends a hidden literal column. The final statement has five
columns; the binder gets its ordinals only through the origin links of the copies.

**Result.** SQLite and SQL Server: every property read from the right column; the two added columns
never read; the original select unchanged by the passes.

**What the design should take from it:**

- A copied result column links to the column of the **first** statement (its root), not to the column
  of the statement it was copied from, so the chain never has to be followed.
- A column added by a pass carries an "added" flag that every later copy keeps; its root is null.
- No pass knows about binders; the compile step alone produces "ordinal → root column".

## Spike B — boolean normalisation by one rule

**Question.** Can one rule, driven by one capability ("a boolean is a value"), render a bool column used
as a condition and a condition used as a value, on every engine?

**Built.** A minimal expression model and renderer; five WHERE cases (a bool column; `NOT` over it; a bool
column compared with a comparison; `NOT` over a comparison; a bool column `AND NOT` a comparison) and
three projected values (a comparison; `CASE` with a bool column as the condition; `CASE` with `NOT` over
a comparison). Rows compared with results computed in C#.

**Rule.**

- a bool value where a condition is expected: `(value = @true)`;
- a condition where a value is expected: the condition itself where a boolean is a value, otherwise
  `CASE WHEN condition THEN @true ELSE @false END`;
- `@true` / `@false` are **bound parameters**, so the driver encodes them.

**Result.** All eight cases right on SQLite (with the capability on and off), SQL Server and Oracle.

**What the design should take from it:**

- The bool constants must be **bound values**, not literals: a bool column is `int` on SQL Server,
  `INTEGER` on SQLite and `VARCHAR2(5)` holding `'true'` / `'false'` on Oracle. `CASE WHEN p THEN 1
  ELSE 0 END`, as `DESIGN.md` §9.2 writes it, would be wrong on Oracle. §9.2 is corrected accordingly.
  This is also what the LINQ compiler does today (`AsCondition` binds `true`).
- The general form works on SQLite as well, so the capability is only an optimisation; a dialect that
  does not declare it is still correct.

## Spike C — DDL rendered once, packaged per context

**Question.** If DDL statements are rendered with normal quoting and packaging alone adapts them (Oracle:
quotes doubled once inside `EXECUTE IMMEDIATE '…'`; MySQL: one command or one command per statement),
is the table the same as today's builder creates?

**Built.** Two entities: a table with an autoincrement key, a string with a default value (`'abc'`) and a
sorted column; on Oracle also a table with a JSON column and a JSON index (its path is a quoted literal).
The statements written by hand the way a generator would render them (modelled on today's builder text);
packaged by the spike; the result read back with the schema snapshot reader and compared with the table
today's builder creates.

**Result.** Identical on Oracle (one PL/SQL block), MariaDB and MySQL 8 (one command, and one command per
statement).

**What the design should take from it:**

- Today's Oracle builder renders `DEFAULT ''abc''` and `''$.age''` already doubled, because it knows the
  text will sit inside `EXECUTE IMMEDIATE`. Rendering normally and doubling in packaging gives the same
  objects, which confirms `DESIGN.md` §9.4.
- Two facts of today's DDL a generator must keep, seen in the builder text and in the snapshot: Oracle
  omits `NOT NULL` on a column with a default; Oracle autoincrement is a separate
  `CREATE SEQUENCE <table>_<column>`.
