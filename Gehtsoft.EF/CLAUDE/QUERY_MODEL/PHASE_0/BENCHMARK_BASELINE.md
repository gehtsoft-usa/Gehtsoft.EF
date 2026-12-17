# Phase 0 — benchmark baseline

*Captured 2026-12-17 from the baseline commit `3daae35` (library code as of `3c32ed3`: the branch point
plus the internal command observer). Project `Gehtsoft.EF.Benchmark`, default BenchmarkDotNet job,
Release. Later gates compare on this machine only (`../PLAN.md` §2.4: no query slower by more than 10%).*

Run it again with:

```
cd Gehtsoft.EF.Benchmark
dotnet run -c Release -- --filter *
```

- **Build**: from creating the query to the final command text, including the placeholder resolution
  that `SqlDbQuery` does when the query runs; no database round trip.
- **Execute**: the same query end to end on an in-memory SQLite database with Northwind (200 orders).

```

BenchmarkDotNet v0.15.4, Windows 11 (10.0.26300.10251)
AMD Ryzen 9 9950X 4.30GHz, 1 CPU, 32 logical and 16 physical cores
.NET SDK 11.0.101
  [Host]     : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4


```
| Method                      | Mean         | Error     | StdDev    | Gen0    | Gen1    | Allocated |
|---------------------------- |-------------:|----------:|----------:|--------:|--------:|----------:|
| Build_SelectById            |    18.287 μs | 0.3354 μs | 0.3862 μs |  8.9111 |  1.8005 | 145.61 KB |
| Build_SelectJoinWhere       |    30.386 μs | 0.4514 μs | 0.3770 μs | 14.0381 |  3.6621 |  229.4 KB |
| Build_SelectTreeAggregate   |     3.416 μs | 0.0613 μs | 0.0544 μs |  1.2894 |  0.0496 |  21.09 KB |
| Build_UpdateByCondition     |     1.702 μs | 0.0224 μs | 0.0199 μs |  0.5512 |  0.0114 |   9.03 KB |
| Build_LinqProjection        |   117.858 μs | 2.3503 μs | 3.0561 μs |  4.3945 |  4.1504 |  75.69 KB |
| Execute_SelectById          |    70.839 μs | 0.6923 μs | 0.6137 μs |  9.5215 |  1.9531 |  159.1 KB |
| Execute_SelectJoinWhere     | 1,326.152 μs | 9.7782 μs | 8.6681 μs | 35.1563 | 19.5313 | 598.76 KB |
| Execute_SelectTreeAggregate |    65.976 μs | 0.4317 μs | 0.4038 μs |  1.3428 |       - |  22.09 KB |
| Execute_UpdateByCondition   |    16.851 μs | 0.1018 μs | 0.0952 μs |  0.6409 |       - |  10.51 KB |
| Execute_LinqProjection      |   218.577 μs | 3.0799 μs | 2.8810 μs |  5.3711 |  4.8828 |  92.61 KB |
