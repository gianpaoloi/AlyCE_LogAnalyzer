# Parallel single-file parsing: before/after benchmarks (measured 2027-01-02)

Before/after measurement of parallel parsing of one large seekable file in line-aligned byte ranges
(Phase 1 of [priority-changes-plan.md](priority-changes-plan.md)). The "before" side is commit
`dd0e06a`, the `main` state before the parallel parser was merged (#71); the "after" side is the current
branch, which contains the parser, the 64 MB threshold and the regression fixes. Both sides were built in
Release and run with the same benchmark project on the same machine, against the same corpus files.

> The file name keeps the date of its first publication (2026-12) so existing links still work.
> The 2026-12-31 results on a shared KVM VM are superseded by this record; the previous version of this file
> is in the git history (`git show 886ef8a6e09f:docs/parallel-parsing-benchmarks-2026-12.md`).

## Environment and corpus

| Item | Value |
|---|---|
| Date | 2027-01-02 (two sessions: see Method) |
| Host | Lenovo 21SSS40S00 laptop (physical machine, not a VM) |
| CPU | Intel Core Ultra 7 265U, 12 physical / 14 logical cores, 2.10 GHz base |
| RAM | 32 GB installed (about 30.9 GiB visible) |
| OS | Windows 11 Enterprise, build 10.0.26200 (25H2) |
| SDK / runtime | .NET SDK 10.0.405, runtime 10.0.16, win-x64, X64 RyuJIT x86-64-v3, Release |
| Harness | BenchmarkDotNet 0.15.8, Monitoring, 1 warmup + 3 iterations, median, MemoryDiagnoser |
| GC | Non-concurrent workstation GC, as configured in `LogAnalyzer.Benchmarks` |
| Power | Plugged in for the whole session (status recorded at start: on AC, charge 99 %). BenchmarkDotNet switches the power plan to High performance during a run and restores Balanced afterwards |
| Corpus | `LogGenerator.EnsureFileMb` synthetic JSON-lines, seed 42, about 250 bytes/line, 1, 10, 50, 100, 250 and 500 MB, generated on 2027-01-02 in `%TEMP%\alyce-bench` and reused by every run |
| Code | Before: `dd0e06a`. After: the current branch (`fe827a0`), whose `LogStore` is the same as the measured parser (threshold 64 MB) |

The parallel parser starts up to `Environment.ProcessorCount` workers, so the number of cores matters: this
machine has 14 logical processors, the 2026-12-31 VM had 4 with a 1.5-CPU quota. The results are therefore not
comparable with that VM run, and are not a multi-core speedup factor for other hardware.

## Method

Three BenchmarkDotNet runs of `FileSizeLoadBenchmarks.Load`, each a median of 3 iterations:

1. **After, session A**: inside the full suite (`--filter "*"`), on the branch, with the laptop on battery.
2. **Before**: the same benchmark in a worktree of `dd0e06a`, plugged in, run right after session A.
3. **After, session B**: the same benchmark on the branch, plugged in, run after the "before" side.

The "before" side has one sample. The two "after" samples differ from each other by as much as the
difference to "before" in several rows, so the table below shows both, without averaging them.

## Results: `FileSizeLoadBenchmarks.Load` (mean, ms)

| File | Anonymizer | Before (`dd0e06a`) | After, A (full suite) | After, B (comparison) | Change A | Change B |
|---:|---|---:|---:|---:|---:|---:|
| 1 MB | off | 43 | 32 | 32 | −25 % | −25 % |
| 1 MB | on | 70 | 63 | 55 | −10 % | −21 % |
| 10 MB | off | 213 | 169 | 169 | −21 % | −20 % |
| 10 MB | on | 269 | 302 | 242 | +12 % | −10 % |
| 50 MB | off | 476 | 492 | 410 | +3 % | −14 % |
| 50 MB | on | 652 | 675 | 577 | +3 % | −12 % |
| 100 MB | off | 1,041 | 1,060 | 716 | +2 % | −31 % |
| 100 MB | on | 1,481 | 1,048 | 724 | −29 % | −51 % |
| 250 MB | off | 2,110 | 1,976 | 1,184 | −6 % | −44 % |
| 250 MB | on | 2,965 | 2,478 | 1,698 | −16 % | −43 % |
| 500 MB | off | 3,927 | 2,642 | 3,064 | −33 % | −22 % |
| 500 MB | on | 7,208 | 2,818 | 2,645 | −61 % | −63 % |

Allocated memory (temporary, MB), before → after A / after B:

| File | Anonymizer off | Anonymizer on |
|---:|---:|---:|
| 10 MB | 24.8 → 24.8 / 24.8 | 32.4 → 32.5 / 32.5 |
| 100 MB | 264.5 → 270.4 / 270.4 | 340.6 → 347.8 / 347.8 |
| 250 MB | 661.3 → 675.1 / 674.9 | 850.8 → 866.8 / 916.0 |
| 500 MB | 1,322.2 → 1,424.3 / 1,385.6 | 1,701.4 → 1,736.1 / 1,735.9 |

## Reading

- **The direction is consistent, the size is not.** The branch is faster than `dd0e06a` in most large-file rows
  of both sessions, and the gain with the anonymizer on at 500 MB is large and the same in both (−61 % and −63 %).
  The size of the gain at other sizes changes by a factor of several between sessions: at 250 MB without the
  anonymizer it is −6 % in session A and −44 % in session B. The earlier figure of 47–65 % from a single session
  is not reproduced, and it should not be quoted.
- **Below 100 MB the sessions disagree.** At 10 and 50 MB the two branch samples point in different directions
  (10 MB with the anonymizer: +12 % then −10 %), so those rows are noise, not an effect.
- **Allocation is the steady signal.** Without the anonymizer the parallel path allocates about +2 % more at
  250 MB and +5 to +8 % more at 500 MB against the sequential base; with the anonymizer on, +2 % at 500 MB, and
  +2 to +8 % at 250 MB depending on the session.
- **Limits.** One "before" sample; one machine; the two branch samples come from different contexts (A inside the
  full suite, B as a dedicated run), so the gap between them is the run-to-run noise of this laptop. Claims about
  multi-core scaling, or a precise speedup factor, need repeated runs on a dedicated machine with fixed power and
  CPU settings.

## Reproduce locally

Follow [Run the benchmarks locally](benchmarks.md#run-the-benchmarks-locally). Build the "before" side in a
worktree of the base commit, run the same benchmark on both sides against the same reused corpus, alternate the
sides at least three times and compare medians. Record both commit SHAs, the SDK and runtime, the CPU model,
the number of logical processors, RAM, OS and the power state.

```powershell
git worktree add --detach ..\base-before dd0e06a
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSizeLoadBenchmarks*"   # in each worktree
```
