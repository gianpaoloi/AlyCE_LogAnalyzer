# Duplicate grouping benchmarks (measured 2027-01-02)

What duplicate grouping (deduplication presentation in Explorer/Live) costs, with grouping
off and on. Grouping is presentation only: parsing, the load guardrail and the snapshot pay
nothing. The cost is one extra pass over the already-filtered rows when grouping is on, in
Explorer after each query, in Live on each buffer snapshot, and once for a grouped export.
No optimisation was made for this measurement; it records the current implementation.

> The file name keeps the date of its first publication (2026-12) so existing links still work.
> The numbers below are from the run of 2027-01-02 on the laptop, plugged in. An earlier run of the same day
> on battery measured the same allocations but times about three times higher; see Reading.

## Environment and corpus

| Item | Value |
|---|---|
| Date | 2027-01-02 |
| Host | Lenovo 21SSS40S00 laptop (physical machine, not a VM) |
| CPU | Intel Core Ultra 7 265U, 12 physical / 14 logical cores, 2.10 GHz base |
| RAM | 32 GB installed (about 30.9 GiB visible) |
| OS | Windows 11 Enterprise, build 10.0.26200 (25H2) |
| SDK / runtime | .NET SDK 10.0.405, runtime 10.0.16, win-x64, X64 RyuJIT x86-64-v3, Release |
| Harness | BenchmarkDotNet 0.15.8, Monitoring, 1 warmup + 3 iterations, median, MemoryDiagnoser |
| GC | Non-concurrent workstation GC, as configured in `LogAnalyzer.Benchmarks` |
| Power | Plugged in (status recorded at start: on AC, charge 99 %). BenchmarkDotNet switches the power plan to High performance during a run and restores Balanced afterwards |
| Code | Commit `fe827a0`; the grouping code is unchanged since `4bc594d` |
| Corpus | Deterministic synthetic entries (seed 42), built in memory, no file load |

Corpus: `Rows` filtered entries; `DuplicatePercent` is the share of rows repeating an earlier
template. The first (100 - DuplicatePercent)% of rows are distinct word templates, the rest are
drawn from those templates with a Zipf distribution, so a few hot messages dominate. Each
occurrence carries varying numbers/ids (7 variants), so the similar/anyLogger keys must mask
them and the exact key keeps up to 7 groups per template. Levels and loggers vary by template.

Variants: `off` (no grouping, rows as-is), `similar` (level+logger+masked signature),
`exact` (level+logger+exact first line), `anyLogger` (level+masked signature), each sorted
`first` (first seen) or `count` (most frequent first). `off` is the trivial lower bound
(no grouping pass): read grouping in absolute ms/MB, not as a ratio against off.
Allocated MB is temporary allocation during grouping (GC pressure), which includes the
group/occurrence structures kept while grouping stays on.

Re-run locally:

```powershell
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*Deduplication*"
dotnet run -c Release --project LogAnalyzer.Benchmarks -- charts   # rebuilds the charts and tables below
```

## Warm grouping (signatures already materialised)

Repeat Explorer query / Live regroup: lazy signature and short-message caches are warm.
Median ms / allocated MB per grouping pass. Charts show the warm `similar-first`
series by rows and duplicate share (log scale, because the 1,000,000-row line would
flatten the others on a linear axis).

![Duplicate grouping time by duplicate share](benchmarks/dedup-grouping-time.svg)

![Duplicate grouping allocations by duplicate share](benchmarks/dedup-grouping-allocations.svg)

### 10,000 rows

| Duplicates | similar-first | similar-count | exact-first | exact-count | anyLogger-first | anyLogger-count |
|---:|---:|---:|---:|---:|---:|---:|
| 0% | 4.0 ms / 3.57 MB | 4.9 ms / 3.80 MB | 5.0 ms / 3.57 MB | 6.5 ms / 3.80 MB | 4.4 ms / 3.57 MB | 5.2 ms / 3.80 MB |
| 50% | 3.8 ms / 1.83 MB | 4.1 ms / 1.95 MB | 4.3 ms / 2.22 MB | 5.7 ms / 2.38 MB | 3.3 ms / 1.83 MB | 3.9 ms / 1.95 MB |
| 90% | 2.3 ms / 0.54 MB | 2.4 ms / 0.56 MB | 3.4 ms / 1.13 MB | 3.5 ms / 1.21 MB | 2.2 ms / 0.54 MB | 2.4 ms / 0.56 MB |
| 99% | 2.1 ms / 0.24 MB | 1.8 ms / 0.25 MB | 2.4 ms / 0.43 MB | 2.5 ms / 0.44 MB | 1.9 ms / 0.24 MB | 1.9 ms / 0.25 MB |

### 100,000 rows

| Duplicates | similar-first | similar-count | exact-first | exact-count | anyLogger-first | anyLogger-count |
|---:|---:|---:|---:|---:|---:|---:|
| 0% | 37 ms / 33.7 MB | 42 ms / 36.0 MB | 41 ms / 33.7 MB | 50 ms / 36.0 MB | 38 ms / 33.7 MB | 42 ms / 36.0 MB |
| 50% | 27 ms / 17.4 MB | 36 ms / 18.6 MB | 39 ms / 21.6 MB | 44 ms / 23.2 MB | 28 ms / 17.4 MB | 34 ms / 18.6 MB |
| 90% | 25 ms / 5.40 MB | 26 ms / 5.63 MB | 30 ms / 10.4 MB | 34 ms / 11.1 MB | 24 ms / 5.40 MB | 23 ms / 5.63 MB |
| 99% | 20 ms / 2.55 MB | 20 ms / 2.57 MB | 27 ms / 3.91 MB | 30 ms / 4.06 MB | 20 ms / 2.55 MB | 21 ms / 2.57 MB |

### 1,000,000 rows

| Duplicates | similar-first | similar-count | exact-first | exact-count | anyLogger-first | anyLogger-count |
|---:|---:|---:|---:|---:|---:|---:|
| 0% | 477 ms / 319.8 MB | 584 ms / 342.7 MB | 585 ms / 319.8 MB | 662 ms / 342.7 MB | 507 ms / 319.8 MB | 620 ms / 342.7 MB |
| 50% | 471 ms / 166.3 MB | 456 ms / 177.7 MB | 486 ms / 201.8 MB | 518 ms / 216.9 MB | 430 ms / 166.3 MB | 435 ms / 177.7 MB |
| 90% | 605 ms / 52.0 MB | 555 ms / 54.3 MB | 578 ms / 100.4 MB | 514 ms / 106.6 MB | 279 ms / 52.0 MB | 323 ms / 54.3 MB |
| 99% | 327 ms / 25.6 MB | 230 ms / 25.9 MB | 411 ms / 38.2 MB | 404 ms / 39.7 MB | 317 ms / 25.6 MB | 363 ms / 25.9 MB |

## Cold first activation (signatures not yet materialised)

Entries rebuilt fresh before every iteration, so grouping pays the signature-masking pass,
as when grouping is turned on before Triage materialised signatures. Median ms / allocated MB.

| Rows | Duplicates | similar | exact | anyLogger |
|---:|---:|---:|---:|---:|
| 10,000 | 0% | 44 ms / 8.60 MB | 8.6 ms / 6.01 MB | 62 ms / 8.60 MB |
| 10,000 | 90% | 44 ms / 5.55 MB | 5.6 ms / 3.53 MB | 44 ms / 5.55 MB |
| 100,000 | 0% | 88 ms / 84.1 MB | 57 ms / 58.2 MB | 83 ms / 84.1 MB |
| 100,000 | 90% | 68 ms / 55.5 MB | 42 ms / 34.5 MB | 73 ms / 55.5 MB |
| 1,000,000 | 0% | 2,050 ms / 830.8 MB | 931 ms / 563.9 MB | 1,679 ms / 830.8 MB |
| 1,000,000 | 90% | 1,342 ms / 553.9 MB | 811 ms / 342.0 MB | 1,655 ms / 553.9 MB |

At 10,000 rows the times are a few milliseconds and the run-to-run spread is a large fraction of them; read the
allocations and the 100,000 / 1,000,000-row timings for the trend.

## Reading

- **Allocation is the stable signal; time depends on the run.** The same code measured earlier on the same day,
  on battery, gave allocations identical to these (to the 0.1 MB) and times about three times higher (1,000,000
  rows, 0 % duplicates: 1,495 ms against 477 ms now). Compare times only within one run, and use allocations to
  compare runs.
- **Grouping is not free at scale, and the duplicate share decides the allocation.** Warm similar grouping of
  1,000,000 rows costs about 327 ms / 25.6 MB at 99 % duplicates and 605 ms / 52 MB at 90 %, against 477 ms /
  320 MB with no duplicates: the worst case, where every row becomes its own group and grouping gives no visual
  benefit.
- **Exact keeps more groups, so it allocates more at high duplicate shares.** With varying numbers/ids, exact keeps
  up to 7 groups per template: at 1,000,000 rows and 99 % duplicates, exact-first allocates 38.2 MB against
  25.6 MB for similar-first.
- **Sort by count adds allocation** (a second list of group references): at 1,000,000 rows and 0 % duplicates,
  similar-count allocates 342.7 MB against 319.8 MB for similar-first. The time difference between the two sorts
  is within the noise of the run.
- **Cold activation adds the masking pass.** At 1,000,000 rows and 0 % duplicates the similar key costs 2,050 ms /
  831 MB cold against 477 ms / 320 MB warm: signature masking and its retained strings are the hidden cost. Once
  materialised, repeat passes are warm.
- **Live regroup is the repeated case.** A warm pass over a 100,000-row buffer costs about 20–50 ms depending on key
  and duplicates on this machine in this run, paid on every snapshot while grouping is on (off the UI thread,
  previous rows stay visible).
- These are single-machine numbers from a laptop. They are not a desktop benchmark and are not compared with the
  2026-12-31 VM numbers in the git history.
