# Performance benchmarks

How load time and memory grow with the size of the log, and what the anonymizer adds on top. All numbers come from the
[BenchmarkDotNet](https://benchmarkdotnet.org/) project `LogAnalyzer.Benchmarks` on synthetic JSON-lines logs (about
250 bytes per line, a realistic mix of plain messages, IPs, e-mails, hosts, user names and long exceptions).
For the anonymizer-specific breakdown (per message kind, parser) see [anonymizer-benchmarks.md](anonymizer-benchmarks.md).
For the before/after measurement of parallel single-file parsing against its base, same machine and corpus, see
[parallel-parsing-benchmarks-2026-12.md](parallel-parsing-benchmarks-2026-12.md).
For duplicate grouping with/without grouping, by rows, duplicate share, key, sort and warm/cold signatures, see
[deduplication-benchmarks-2026-12.md](deduplication-benchmarks-2026-12.md).

> Timings depend on the machine and are noisy on big files: read the ratios and the allocations rather than the absolute
> seconds. Allocated memory is *temporary* allocation during the operation (GC pressure), not the memory kept afterwards.

## Execution environment

All tables below were measured on 2027-01-02 on the same machine, in one session, with the corpus regenerated that day.

| Item | Value |
|---|---|
| Date | 2027-01-02 |
| Host | Lenovo 21SSS40S00 laptop (physical machine, not a VM) |
| CPU | Intel Core Ultra 7 265U, 12 physical / 14 logical cores, 2.10 GHz base |
| RAM | 32 GB installed (about 30.9 GiB visible) |
| OS | Windows 11 Enterprise, build 10.0.26200 (25H2) |
| SDK / runtime | .NET SDK 10.0.405, runtime 10.0.16, win-x64, X64 RyuJIT x86-64-v3 |
| Build | Release |
| Harness | BenchmarkDotNet 0.15.8, Monitoring, 1 warmup + 3 iterations, median, MemoryDiagnoser |
| GC | Non-concurrent workstation GC, as configured in `LogAnalyzer.Benchmarks` |
| Power | Plugged in (on AC, charge 99 % at the start of the suite). BenchmarkDotNet switches the power plan to High performance during a run and restores Balanced afterwards |
| Code | Commit `fe827a0`, the UI navigation changes included; the measured code paths (`LogStore`, parsing, grouping, anonymizer) are unchanged since `4bc594d` |
| Corpus | `LogGenerator`, seed 42, about 250 bytes/line, regenerated on 2027-01-02 in `%TEMP%\alyce-bench` and reused by every run of the day |

The historical tables from before 2027-01-02 were not recorded in detail (see the git history of this file);
they are replaced by this run and are not mixed into it. Absolute seconds are comparable only within one
run on one machine, never across machines or across days.

## Load by file size

`LogStore.LoadFromPathsAsync` on a single file, anonymizer off and on (example rules plus about 100 user names).
Load values are the mean of a dedicated BenchmarkDotNet run of `FileSizeLoadBenchmarks` on this branch. The full
suite has its own run of the same benchmark, and the comparison with the base commit is in the parallel-parsing
document; the three runs differ from each other by up to a factor of two in some rows, so read the trend.

![Load time by file size](benchmarks/size-load-time.svg)

![Load throughput by file size](benchmarks/size-load-throughput.svg)

![Memory allocated while loading](benchmarks/size-load-allocations.svg)

| File size | Time off (s) | Time on (s) | MB/s off | MB/s on | Allocated off (MB) | Allocated on (MB) |
|---:|---:|---:|---:|---:|---:|---:|
| 1 MB | 0.03 | 0.05 | 31 | 18 | 3 | 4 |
| 10 MB | 0.17 | 0.24 | 59 | 41 | 25 | 32 |
| 50 MB | 0.41 | 0.58 | 122 | 87 | 132 | 171 |
| 100 MB | 0.72 | 0.72 | 140 | 138 | 270 | 348 |
| 250 MB | 1.18 | 1.70 | 211 | 147 | 675 | 916 |
| 500 MB | 3.06 | 2.64 | 163 | 189 | 1386 | 1736 |

How to read the columns:

- **File size** — size of the synthetic JSON-lines log loaded in that row.
- **Off / on** — the same load measured twice: **off** with the anonymizer disabled, **on** with
  it enabled (example rules plus about 100 user names masking IPs, e-mails, hosts and names while
  parsing). Comparing the two sides of a row shows what anonymization costs.
- **Time off / Time on (s)** — wall-clock seconds for the whole load: reading, parsing and
  building the in-memory snapshot (lower is better).
- **MB/s off / MB/s on** — load throughput, file size divided by load time (higher is better). It
  is the same measurement as the time columns expressed as a rate, which makes different file
  sizes and machines easier to compare.
- **Allocated off / Allocated on (MB)** — total managed memory allocated *temporarily* during the
  load, as reported by BenchmarkDotNet: a measure of garbage-collector pressure, **not** the RAM
  the app keeps afterwards and not the size of the loaded snapshot. Most of it is short-lived
  parsing garbage that the GC reclaims; the resident memory after loading is much smaller and is
  bounded by the load guardrail. Lower is better, and the on/off gap is the anonymizer's extra
  allocation.

Reading: allocations grow linearly with the file size (about 2.7 MB allocated per MB of log without the anonymizer,
about +25–36 % with it). Time is noisy at the single-point level: in this run the anonymized load is slower than or
equal to the plain one in the 1–250 MB rows and faster at 500 MB (2.64 s against 3.06 s), which is not a stable pattern, so read
the allocations and the trend over the rows rather than single times. The same benchmark measured in the other runs
of the day differs by up to a factor of two in some rows, which is why the comparison document uses a range. Throughput at 250–500 MB settles at roughly 200 MB/s without the
anonymizer and 140–155 MB/s with it on this machine, about 1.3× to 2× the throughput of the earlier
historical tables; those historical numbers are not comparable with this run.

## Operations on a loaded log

Time (s) / allocated (MB) for each operation once the log is already in memory. Operations come from the first
`FileSizeOperationBenchmarks` run of the day on this branch.

![Operations by file size: time](benchmarks/size-ops-time.svg)

![Operations by file size: allocations](benchmarks/size-ops-allocations.svg)

| Operation | 1 MB | 10 MB | 50 MB | 100 MB | 250 MB | 500 MB |
|---|---:|---:|---:|---:|---:|---:|
| Query (level + text, parallel) | 0.00 / 0 | 0.01 / 1 | 0.01 / 6 | 0.02 / 12 | 0.05 / 32 | 0.04 / 64 |
| Triage (signature grouping) | 0.00 / 1 | 0.01 / 7 | 0.03 / 36 | 0.07 / 72 | 0.17 / 180 | 0.32 / 359 |
| Export CSV | 0.01 / 3 | 0.04 / 25 | 0.13 / 107 | 0.21 / 214 | 0.57 / 726 | 1.35 / 1452 |
| Export JSON lines | 0.01 / 3 | 0.08 / 45 | 0.15 / 193 | 0.37 / 387 | 0.76 / 836 | 1.61 / 1672 |

Reading: filtering stays well under a tenth of a second even at 500 MB (query 0.04 s) and triage stays under
0.35 s. Loading and exporting are the expensive operations. Exports build the whole file in memory, so they allocate
about 3× the log size. Per MB, the export times differ between rows by more than a factor of 1.5 in this run; compare the trend, not adjacent rows.

## Load by number of lines

Same measurement by line count (10k – 1M lines, anonymizer off/on): see the charts and table in
[anonymizer-benchmarks.md](anonymizer-benchmarks.md#load-time-and-memory-by-log-size).

## Duplicate grouping and parallel parsing

- Duplicate grouping (warm and cold, by rows and duplicate share): [deduplication-benchmarks-2026-12.md](deduplication-benchmarks-2026-12.md).
- Before/after for parallel single-file parsing against its base commit: [parallel-parsing-benchmarks-2026-12.md](parallel-parsing-benchmarks-2026-12.md).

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
# (about 2 minutes for the load runs on the 2027-01-02 laptop run, plugged in)
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSizeLoadBenchmarks*"

# Load plus query/triage/export operations by file size
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSize*"

# Everything, including line-count, anonymizer, parser and duplicate-grouping benchmarks
# (about 31 minutes for the full 162-benchmark run on the 2027-01-02 laptop, plugged in; your machine may differ a lot)
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*"
```

BenchmarkDotNet writes Markdown, HTML and JSON reports under `BenchmarkDotNet.Artifacts/results/`
(git-ignored). Copy or rename that folder after each run you want to keep, especially before running
another branch in the same checkout. Each new run overwrites the reports of the same benchmark class,
so keep the previous folder if you compare two runs of one branch.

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
Check that every file of the set has the same date before a comparison: a partly deleted folder keeps the
old files and mixes two generations.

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
  RAM, OS, storage, power state, .NET SDK/runtime from `dotnet --info`, and both commit SHAs. A quota such as
  1.5 CPUs on a host showing 4 logical CPUs caps parallel gains and must be named, because the
  program starts workers from `Environment.ProcessorCount`.
- Absolute seconds travel badly between machines. The portable claim is the before/after delta on
  the same machine, same corpus, same SDK and same benchmark command — as in
  [parallel-parsing-benchmarks-2026-12.md](parallel-parsing-benchmarks-2026-12.md).
