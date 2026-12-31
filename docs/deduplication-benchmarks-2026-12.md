# Duplicate grouping benchmarks (2026-12-31)

What duplicate grouping (deduplication presentation in Explorer/Live) costs, with grouping
off and on. Grouping is presentation only: parsing, the load guardrail and the snapshot pay
nothing. The cost is one extra pass over the already-filtered rows when grouping is on, in
Explorer after each query, in Live on each buffer snapshot, and once for a grouped export.
No optimisation was made for this measurement; it records the current implementation.

## Environment and corpus

| Item | Value |
|---|---|
| Date | 2026-12-31 |
| Host | Shared KVM virtual machine |
| CPU | AMD EPYC 9D25 (host model), 4 logical CPUs visible, **1.5-CPU quota** |
| RAM | About 7.8 GiB |
| OS | Ubuntu 24.04.5 LTS, x86_64 |
| SDK / runtime | .NET SDK 10.0.405, runtime 10.0.16, Release |
| Harness | BenchmarkDotNet 0.15.8, Monitoring, 1 warmup + 3 iterations, median, MemoryDiagnoser |
| GC | Non-concurrent workstation GC, as configured in `LogAnalyzer.Benchmarks` |
| Corpus | Deterministic synthetic entries (seed 42), built in memory, no file load |

Corpus: `Rows` filtered entries; `DuplicatePercent` is the share of rows repeating an earlier
template. The first (100 - DuplicatePercent)% of rows are distinct word templates, the rest are
drawn from those templates with a Zipf distribution, so a few hot messages dominate. Each
occurrence carries varying numbers/ids (7 variants), so the similar/anyLogger keys must mask
them and the exact key keeps up to 7 groups per template. Levels and loggers vary by template.

Variants: `off` (no grouping, rows as-is), `similar` (level+logger+masked signature),
`exact` (level+logger+exact first line), `anyLogger` (level+masked signature), each sorted
`first` (first seen) or `count` (most frequent first). `off` measured 0.00-0.01 ms and
0 MB at every size: it is a trivial lower bound, so read grouping in absolute ms/MB, not as
a ratio against off. Allocated MB is temporary allocation during grouping (GC pressure),
which includes the group/occurrence structures kept while grouping stays on.

Re-run locally:

```powershell
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*Deduplication*"
```

## Warm grouping (signatures already materialised)

Repeat Explorer query / Live regroup: lazy signature and short-message caches are warm.
Median ms / allocated MB per grouping pass. Charts show the warm `similar-first`
series by rows and duplicate share (log scale, because the 1,000,000-row line would
flatten the others on a linear axis); grouping off measured ~0 ms / 0 MB.

![Duplicate grouping time by duplicate share](benchmarks/dedup-grouping-time.svg)

![Duplicate grouping allocations by duplicate share](benchmarks/dedup-grouping-allocations.svg)


### 10,000 rows

| Duplicates | similar-first | similar-count | exact-first | exact-count | anyLogger-first | anyLogger-count |
|---:|---:|---:|---:|---:|---:|---:|
| 0% | 7.4 ms / 3.57 MB | 9.1 ms / 3.80 MB | 8.3 ms / 3.57 MB | 9.9 ms / 3.80 MB | 7.0 ms / 3.57 MB | 8.8 ms / 3.80 MB |
| 50% | 6.5 ms / 1.83 MB | 7.5 ms / 1.95 MB | 7.5 ms / 2.22 MB | 8.7 ms / 2.38 MB | 5.7 ms / 1.83 MB | 6.9 ms / 1.95 MB |
| 90% | 4.6 ms / 0.54 MB | 4.8 ms / 0.56 MB | 6.2 ms / 1.13 MB | 6.9 ms / 1.21 MB | 4.6 ms / 0.54 MB | 4.7 ms / 0.56 MB |
| 99% | 4.0 ms / 0.24 MB | 4.2 ms / 0.25 MB | 5.4 ms / 0.43 MB | 5.2 ms / 0.44 MB | 3.9 ms / 0.24 MB | 3.8 ms / 0.25 MB |

### 100,000 rows

| Duplicates | similar-first | similar-count | exact-first | exact-count | anyLogger-first | anyLogger-count |
|---:|---:|---:|---:|---:|---:|---:|
| 0% | 75 ms / 33.7 MB | 82 ms / 36.0 MB | 93 ms / 33.7 MB | 99 ms / 36.0 MB | 74 ms / 33.7 MB | 104 ms / 36.0 MB |
| 50% | 68 ms / 17.4 MB | 86 ms / 18.6 MB | 78 ms / 21.6 MB | 86 ms / 23.2 MB | 65 ms / 17.4 MB | 70 ms / 18.6 MB |
| 90% | 51 ms / 5.4 MB | 56 ms / 5.6 MB | 64 ms / 10.4 MB | 79 ms / 11.1 MB | 52 ms / 5.4 MB | 55 ms / 5.6 MB |
| 99% | 47 ms / 2.5 MB | 44 ms / 2.6 MB | 56 ms / 3.9 MB | 60 ms / 4.1 MB | 43 ms / 2.5 MB | 42 ms / 2.6 MB |

### 1,000,000 rows

| Duplicates | similar-first | similar-count | exact-first | exact-count | anyLogger-first | anyLogger-count |
|---:|---:|---:|---:|---:|---:|---:|
| 0% | 1,102 ms / 319.8 MB | 1,252 ms / 342.7 MB | 1,168 ms / 319.8 MB | 1,249 ms / 342.7 MB | 1,088 ms / 319.8 MB | 1,143 ms / 342.7 MB |
| 50% | 769 ms / 166.3 MB | 793 ms / 177.7 MB | 804 ms / 201.8 MB | 907 ms / 216.9 MB | 669 ms / 166.3 MB | 769 ms / 177.7 MB |
| 90% | 581 ms / 52.0 MB | 564 ms / 54.3 MB | 772 ms / 100.4 MB | 804 ms / 106.6 MB | 577 ms / 52.0 MB | 663 ms / 54.3 MB |
| 99% | 376 ms / 25.6 MB | 409 ms / 25.9 MB | 575 ms / 38.2 MB | 653 ms / 39.7 MB | 351 ms / 25.6 MB | 358 ms / 25.9 MB |


## Cold first activation (signatures not yet materialised)

Entries rebuilt fresh before every iteration, so grouping pays the signature-masking pass,
as when grouping is turned on before Triage materialised signatures. First-seen sort.
Median ms / allocated MB. The 10,000-row cold signature points are noisy on this
quota-limited host (fixed costs dominate); read the 100,000/1,000,000 rows for the trend.

| Rows | Duplicates | similar | exact | anyLogger |
|---:|---:|---:|---:|---:|
| 10,000 | 0% | 64 ms / 8.6 MB | 10 ms / 6.0 MB | 99 ms / 8.6 MB |
| 10,000 | 90% | 62 ms / 5.5 MB | 8 ms / 3.5 MB | 61 ms / 5.5 MB |
| 100,000 | 0% | 150 ms / 84.1 MB | 124 ms / 58.2 MB | 140 ms / 84.1 MB |
| 100,000 | 90% | 118 ms / 55.5 MB | 82 ms / 34.5 MB | 113 ms / 55.5 MB |
| 1,000,000 | 0% | 2,722 ms / 830.8 MB | 1,816 ms / 563.9 MB | 2,666 ms / 830.8 MB |
| 1,000,000 | 90% | 2,177 ms / 553.9 MB | 1,412 ms / 342.0 MB | 2,093 ms / 553.9 MB |

## Reading

- **Grouping is not free at scale, and the duplicate share decides the allocation.**
  Warm similar grouping of 1,000,000 rows costs about 376 ms / 25.6 MB at 99% duplicates,
  581 ms / 52 MB at 90%, and 1,102 ms / 320 MB with no duplicates at all — the worst case,
  where every row becomes its own group and grouping gives no visual benefit. At 100,000
  rows the same span is 47 ms / 2.5 MB to 75 ms / 33.7 MB; at 10,000 rows it is 4-7 ms.
- **Exact is the expensive key when duplicates are high**, because varying numbers/ids keep
  up to 7 exact groups per template: at 1,000,000 rows / 99% duplicates exact-first is
  575 ms / 38.2 MB against similar-first 376 ms / 25.6 MB.
- **Sort by count adds allocation** (a second list of group references, about +23 MB at
  1,000,000 rows / 0% duplicates) and a variable time delta within host noise.
- **Cold activation roughly doubles-to-triples the first pass** at 1,000,000 rows
  (similar 0%: 2,722 ms / 831 MB cold against 1,102 ms / 320 MB warm): signature masking
  and its retained strings are the hidden cost. Once materialised, repeat passes are warm.
- **Live regroup is the repeated case**: a warm pass over a 100,000-row buffer costs
  roughly 43-104 ms depending on key/duplicates on this host, paid on every snapshot while
  grouping is on (off the UI thread, previous rows stay visible).
- Absolute ms are this quota-limited host's; compare deltas on the same machine. A desktop
  without a CPU quota should be faster, but that is not claimed from these numbers.
