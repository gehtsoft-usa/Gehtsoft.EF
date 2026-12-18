# Phase 2 — benchmark at the gate

*2026-12-17, same machine and job as `../PHASE_0/BENCHMARK_BASELINE.md` (default BenchmarkDotNet job, Release).
Raw logs in `TestResults/query-model/phase2-gate/benchmark*.log` (not committed).*

Phase 2 is the first phase where the Build path goes through the model: every builder builds a statement and the
dialect's generator compiles it. The budget is 10 % over the baseline for Build and Execute.

## Build and Execute

| Query | Baseline Build | Phase 2 Build | Δ | Baseline Execute | Phase 2 Execute | Δ |
|---|---:|---:|---:|---:|---:|---:|
| SelectById | 18.287 μs | 18.594 μs | +1.7 % | 70.839 μs | 73.622 μs | +3.9 % |
| SelectJoinWhere | 30.386 μs | 30.793 μs | +1.3 % | 1,326.152 μs | 1,347.006 μs | +1.6 % |
| SelectTreeAggregate | 3.416 μs | 3.400 μs | −0.5 % | 65.976 μs | 66.114 μs | +0.2 % |
| UpdateByCondition | 1.702 μs | 1.796 μs | +5.5 % | 16.851 μs | 17.029 μs | +1.1 % |
| LinqProjection | 117.858 μs | 118.219 μs | +0.3 % | 218.577 μs | 219.839 μs | +0.6 % |

Allocations are lower than the baseline for every Build except UpdateByCondition (9.68 KB against 9.03 KB).

Build is the second run, after the last change of the writer (a list of names instead of a dictionary per scope,
a larger first buffer); Execute is from the run before it (that change does not touch execution).

## How it got there

After step 4 Build was +22–28 %. The generator allocated 48 KB for a select of 30 columns. Fixed, in this order:

1. No walk of every expression for the names callers bind, unless the compile names parameters itself (own mode).
2. One visitor per compile instead of one per node.
3. The facades read only the text: no description of the result columns (`SqlCompileOptions.TextOnly`).
4. The text of a column item of the select builder is made when it is read, not when the column is added.
5. A condition builder makes its frames on the first condition (every table of a select has an ON builder).
6. The writer makes its parameter and diagnostic lists when first needed.
7. No closure per compile for the GROUP BY text, no delegate for the geometry check.
8. A list of names instead of a dictionary per scope, and a 256-character first buffer.
