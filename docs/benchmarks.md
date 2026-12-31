# Performance benchmarks

How load time and memory grow with the size of the log, and what the anonymizer adds on top. All numbers come from the
[BenchmarkDotNet](https://benchmarkdotnet.org/) project `LogAnalyzer.Benchmarks` on synthetic JSON-lines logs (about
250 bytes per line, a realistic mix of plain messages, IPs, e-mails, hosts, user names and long exceptions).
For the anonymizer-specific breakdown (per message kind, parser) see [anonymizer-benchmarks.md](anonymizer-benchmarks.md).
For the before/after measurement of parallel single-file parsing against its base, same host and corpus, see
[parallel-parsing-benchmarks-2026-12.md](parallel-parsing-benchmarks-2026-12.md).
For duplicate grouping with/without grouping, by rows, duplicate share, key, sort and warm/cold signatures, see
[deduplication-benchmarks-2026-12.md](deduplication-benchmarks-2026-12.md).

> Timings depend on the machine and are noisy on big files: read the ratios and the allocations rather than the absolute
> seconds. Allocated memory is *temporary* allocation during the operation (GC pressure), not the memory kept afterwards.

## Execution environment

| Item | Historical tables in this document | Re-run on 2026-12-31 (parallel parsing) |
|---|---|---|
| Date | Not recorded | 2026-12-31 |
| Host | Not recorded in this document (the anonymizer breakdown records a laptop, Intel Core Ultra 7 265U; it is not assumed to be the same run) | Shared KVM virtual machine |
| CPU | Not recorded | AMD EPYC 9D25 (host model), 4 logical CPUs visible, **1.5-CPU quota**, 1 thread per core |
| RAM | Not recorded | About 7.8 GiB |
| OS / kernel | Not recorded | Ubuntu 24.04.5 LTS, Linux 7.0.0-58-generic, x86_64 |
| SDK / runtime | .NET 10 (exact SDK/runtime not recorded) | .NET SDK 10.0.405, runtime 10.0.16, X64 RyuJIT x86-64-v4 |
| Build | Release | Release |
| Benchmark harness | BenchmarkDotNet (version and job not recorded) | BenchmarkDotNet 0.15.8, Monitoring, 1 warmup + 3 iterations, median; plus an interleaved end-to-end harness, median of 5 |
| GC | Not recorded for the historical run | Non-concurrent workstation GC, as configured in `LogAnalyzer.Benchmarks` |
| Corpus | Synthetic JSON-lines, about 250 bytes/line | `LogGenerator.EnsureFileMb`, seed 42, about 250 bytes/line, 1–500 MB, generated once and reused by both sides |

Unknown means exactly that: it was not written down when the historical numbers were produced, so it is not
reconstructed here. Absolute seconds are therefore comparable only within one column, never across columns.
The full 2026-12-31 environment, corpus caveats and method are in
[parallel-parsing-benchmarks-2026-12.md](parallel-parsing-benchmarks-2026-12.md#environment-and-corpus).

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

## Run the benchmarks locally

The benchmarks need Git and the .NET SDK band pinned in [`global.json`](../global.json) (currently
10.0.405, with `rollForward: latestPatch`). They do **not** need Visual Studio, administrator rights or
the MAUI workload: `LogAnalyzer.Benchmarks` references only `LogAnalyzer.Core` and BenchmarkDotNet.
Always run them in `Release`; a Debug build measures a different program.

> **Safety:** building and running a repository executes its project, package and script code. Clone
> only a repository and commit you trust, check `git remote -v` and `git rev-parse HEAD`, and review
> any setup script before running it. Do not run benchmarks from an unknown fork or pull request on a
> machine with valuable credentials; use a disposable VM or container instead. The first restore also
> downloads NuGet packages, so it needs network access unless the packages are already cached.

### 1. Clone the repository

```powershell
git clone https://github.com/gianpaoloi/AlyCE_LogAnalyzer.git
Set-Location AlyCE_LogAnalyzer
git rev-parse HEAD
dotnet --list-sdks
```

The same commands work in bash/zsh, with `cd AlyCE_LogAnalyzer` instead of `Set-Location`. If
`dotnet --list-sdks` already shows an SDK in the band selected by `global.json`, skip the next step.

### 2. Install the pinned SDK without administrator rights (only if needed)

On Windows, Microsoft's installer can put the SDK in your user profile. Read `global.json` first and
use its `sdk.version` if it has moved on from 10.0.405:

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile "$env:TEMP\dotnet-install.ps1"
# Review the downloaded script before running it.
& "$env:TEMP\dotnet-install.ps1" -Version 10.0.405 -InstallDir "$env:USERPROFILE\.dotnet-alyce" -NoPath
$env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet-alyce"
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
dotnet --info
```

The repository's `eng/setup-local-dotnet.ps1` is the supported no-admin route for the desktop app; it
also installs the `maui-windows` workload, which the benchmarks do not need. On Linux/macOS the
equivalent SDK-only install is:

```bash
curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
# Review the downloaded script before running it.
bash /tmp/dotnet-install.sh --version 10.0.405 --install-dir "$HOME/.dotnet-alyce" --no-path
export DOTNET_ROOT="$HOME/.dotnet-alyce"
export PATH="$DOTNET_ROOT:$PATH"
dotnet --info
```

These environment variables apply to the current terminal only; set them again in each new terminal
that should use the user-local SDK.

### 3. Run the original benchmarks

Run from the repository root. The first run restores packages and generates the synthetic corpus, so
its wall-clock time is not a benchmark result. Corpus generation happens in BenchmarkDotNet setup,
outside the timed iterations.

```powershell
# Original load-by-file-size benchmark: 1-500 MB, anonymizer off/on
# (historically about 6 minutes for all FileSize benchmarks on the original machine)
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSizeLoadBenchmarks*"

# Load plus query/triage/export operations by file size
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSize*"

# Everything, including line-count, anonymizer and parser benchmarks
# (historically about 25 minutes; your machine may differ a lot)
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*"
```

BenchmarkDotNet writes Markdown, HTML and JSON reports under `BenchmarkDotNet.Artifacts/results/`
(git-ignored). Copy or rename that folder after each run you want to keep, especially before running
another branch in the same checkout.

Only regenerate the published charts when that is the goal; this command rewrites files under
`docs/benchmarks/`, so inspect `git diff` afterwards:

```powershell
dotnet run -c Release --project LogAnalyzer.Benchmarks -- charts
```

### 4. Corpus: what is generated and reused

`LogGenerator` creates deterministic-shaped synthetic JSON-lines logs (seed 42, about 250 bytes per
line) in `alyce-bench` under the operating system's temp directory — `%TEMP%\alyce-bench` on Windows,
typically `/tmp/alyce-bench` on Linux. Existing files such as `logs-100mb.log` are reused unchanged.
That reuse is what makes two branches comparable on one machine: **do not delete or regenerate the
corpus between the sides of a comparison**. The full 1-500 MB size set is about 911 MB on disk, so
check free space and RAM before the 500 MB cases.

If you deliberately want a fresh corpus, delete only that `alyce-bench` temp folder and generate it
again before measuring either side. A regenerated corpus has the same shape but is not byte-identical
to an older one (session ids use `Guid.NewGuid()`), so never compare absolute times across different
corpus generations or different machines; compare deltas measured back to back on the same files.

### 5. Compare `main` with a branch on the same machine

Use two worktrees so each side keeps its own build output and BenchmarkDotNet artifacts, while both
reuse the same temp corpus:

```powershell
git fetch origin
git worktree add ..\AlyCE_LogAnalyzer-main origin/main
git worktree add ..\AlyCE_LogAnalyzer-branch origin/feature/parsing-parallelo

Set-Location ..\AlyCE_LogAnalyzer-main
git rev-parse HEAD
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSizeLoadBenchmarks*"

Set-Location ..\AlyCE_LogAnalyzer-branch
git rev-parse HEAD
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSizeLoadBenchmarks*"
```

Replace the branch name with the branch or commit under test; recording both full commit SHAs is part
of the result. Keep the working trees clean (`git status --short`) so an uncommitted change cannot
silently become part of one side. For a result you intend to publish, repeat the pair in alternating
order (main, branch, branch, main, ...) at least three runs per side and compare medians; a single
sequential pair can be biased by host drift, thermals or another process. Close heavy applications,
plug in a laptop, and keep power/thermal conditions as constant as you can.

### 6. Read the result honestly

- Compare the same file size and anonymizer setting on both sides. Report the median (and the range
  or BenchmarkDotNet error), not the single fastest run.
- Delta percent is `(branch - main) / main * 100`; negative time is faster. If the ranges overlap or
  the delta is within run-to-run noise, say so instead of claiming a speedup or regression.
- `Allocated` is temporary allocation during the load (GC pressure), not memory retained afterwards.
  The benchmark project intentionally uses non-concurrent workstation GC; do not change GC settings
  on only one side of a comparison.
- Record the machine with the numbers: CPU model, logical CPUs **and any container/VM CPU quota**,
  RAM, OS, storage, .NET SDK/runtime from `dotnet --info`, and both commit SHAs. A quota such as
  1.5 CPUs on a host showing 4 logical CPUs caps parallel gains and must be named, because the
  program starts workers from `Environment.ProcessorCount`.
- Absolute seconds travel badly between machines. The portable claim is the before/after delta on
  the same machine, same corpus, same SDK and same benchmark command — as in
  [parallel-parsing-benchmarks-2026-12.md](parallel-parsing-benchmarks-2026-12.md).
