# Phase 1 — benchmark at the gate

*2026-12-17, same machine as `../PHASE_0/BENCHMARK_BASELINE.md`, default BenchmarkDotNet job, Release.*

## Build and Execute (product code; must stay within 10% of the baseline)

Product code does not use the model yet, so these should not move. They did not: every value is within
noise of the baseline, all slightly lower.

| Query | Baseline Build | Phase 1 Build | Baseline Execute | Phase 1 Execute |
|---|---:|---:|---:|---:|
| SelectById | 18.287 μs | 17.932 μs | 70.839 μs | 65.833 μs |
| SelectJoinWhere | 30.386 μs | 29.863 μs | 1,326.152 μs | 1,287.549 μs |
| SelectTreeAggregate | 3.416 μs | 3.215 μs | 65.976 μs | 63.688 μs |
| UpdateByCondition | 1.702 μs | 1.677 μs | 16.851 μs | 16.401 μs |
| LinqProjection | 117.858 μs | 106.040 μs | 218.577 μs | 206.396 μs |

## Compile (new): the generator alone

Hand-built models shaped like the five queries (`Gehtsoft.EF.Benchmark/CompileBenchmarks.cs`), compiled by
the SQLite generator including the placeholder resolution a query does. This is the reference for Phase 2,
where the builders start producing these models. Not directly comparable with Build: Build also creates the
entity query (descriptors, the tree of joins, binders).

```

BenchmarkDotNet v0.15.4, Windows 11 (10.0.26300.10251)
AMD Ryzen 9 9950X 4.30GHz, 1 CPU, 32 logical and 16 physical cores
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4


```
| Method                      | Mean      | Error     | StdDev    | Gen0   | Gen1   | Allocated |
|---------------------------- |----------:|----------:|----------:|-------:|-------:|----------:|
| Compile_SelectById          |  8.095 μs | 0.0605 μs | 0.0536 μs | 2.9144 | 0.0763 |   47.8 KB |
| Compile_SelectJoinWhere     | 14.849 μs | 0.0938 μs | 0.0877 μs | 5.3406 | 0.2289 |  87.41 KB |
| Compile_SelectTreeAggregate |  1.774 μs | 0.0116 μs | 0.0103 μs | 0.5608 | 0.0038 |   9.18 KB |
| Compile_UpdateByCondition   |  1.035 μs | 0.0107 μs | 0.0100 μs | 0.3433 | 0.0019 |   5.63 KB |
| Compile_LinqProjection      |  2.353 μs | 0.0211 μs | 0.0197 μs | 0.7515 | 0.0076 |   12.3 KB |
