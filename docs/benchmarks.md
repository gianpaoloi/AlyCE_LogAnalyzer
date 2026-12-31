# Performance benchmarks

How load time and memory grow with the size of the log, and what the anonymizer adds on top. All numbers come from the
[BenchmarkDotNet](https://benchmarkdotnet.org/) project `LogAnalyzer.Benchmarks` on synthetic JSON-lines logs (about
250 bytes per line, a realistic mix of plain messages, IPs, e-mails, hosts, user names and long exceptions).
For the anonymizer-specific breakdown (per message kind, parser) see [anonymizer-benchmarks.md](anonymizer-benchmarks.md).
For the before/after measurement of parallel single-file parsing against its base, same host and corpus, see
[parallel-parsing-benchmarks-2026-12.md](parallel-parsing-benchmarks-2026-12.md).

> Timings depend on the machine and are noisy on big files: read the ratios and the allocations rather than the absolute
> seconds. Allocated memory is *temporary* allocation during the operation (GC pressure), not the memory kept afterwards.

## Load by file size

`LogStore.LoadFromPathsAsync` on a single file, anonymizer off and on (example rules plus about 100 user names).

![Load time by file size](benchmarks/size-load-time.svg)

![Load throughput by file size](benchmarks/size-load-throughput.svg)

![Memory allocated while loading](benchmarks/size-load-allocations.svg)

| File size | Time off (s) | Time on (s) | MB/s off | MB/s on | Allocated off (MB) | Allocated on (MB) |
|---:|---:|---:|---:|---:|---:|---:|
| 1 MB | 0.03 | 0.05 | 40 | 21 | 3 | 4 |
| 10 MB | 0.17 | 0.23 | 57 | 43 | 25 | 32 |
| 50 MB | 0.43 | 0.58 | 115 | 87 | 132 | 170 |
| 100 MB | 0.77 | 1.24 | 130 | 81 | 265 | 341 |
| 250 MB | 2.04 | 3.08 | 122 | 81 | 661 | 851 |
| 500 MB | 4.55 | 8.07 | 110 | 62 | 1322 | 1701 |
Reading: load time and allocations grow linearly with the file size (about 2.6 MB of allocation per MB of log). Throughput settles at roughly 110–130 MB/s without the anonymizer and 60–90 MB/s with it, so the anonymizer costs about +30–75% time and +30% allocations on large files. The 1–10 MB points are dominated by fixed start-up cost, and the largest sizes are noisy (compare the ratios, not single points).

## Operations on a loaded log

Time (s) / allocated (MB) for each operation once the log is already in memory.

![Operations by file size: time](benchmarks/size-ops-time.svg)

![Operations by file size: allocations](benchmarks/size-ops-allocations.svg)

| Operation | 1 MB | 10 MB | 50 MB | 100 MB | 250 MB | 500 MB |
|---|---:|---:|---:|---:|---:|---:|
| Query (level + text, parallel) | 0.00 / 0 | 0.00 / 1 | 0.01 / 6 | 0.02 / 12 | 0.04 / 32 | 0.04 / 64 |
| Triage (signature grouping) | 0.00 / 1 | 0.01 / 7 | 0.02 / 36 | 0.05 / 72 | 0.15 / 180 | 0.25 / 359 |
| Export CSV | 0.01 / 3 | 0.04 / 25 | 0.15 / 107 | 0.20 / 214 | 0.47 / 726 | 1.33 / 1452 |
| Export JSON lines | 0.01 / 3 | 0.08 / 45 | 0.15 / 193 | 0.29 / 387 | 0.67 / 836 | 1.47 / 1672 |

Reading: filtering and triage stay well under half a second even at 500 MB; loading and exporting are the expensive
operations. Exports build the whole file in memory, so they allocate about 3× the log size.

## Load by number of lines

Same measurement by line count (10k – 1M lines, anonymizer off/on): see the charts and table in
[anonymizer-benchmarks.md](anonymizer-benchmarks.md#load-time-and-memory-by-log-size).

## Repeat the measurements

Run from the repository root (needs only the .NET 10 SDK; logs are generated in `%TEMP%\alyce-bench` and reused):

```powershell
# size-based benchmarks (about 6 minutes)
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSize*"

# everything, including line-count and per-message benchmarks (about 25 minutes)
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*"

# rebuild the SVG charts and the markdown tables in docs/benchmarks
dotnet run -c Release --project LogAnalyzer.Benchmarks -- charts
```

Close other heavy applications first. Raw tables are written to `docs/benchmarks/results.md` and
`docs/benchmarks/results-size.md`; BenchmarkDotNet's own output goes to `BenchmarkDotNet.Artifacts/` (git-ignored).
