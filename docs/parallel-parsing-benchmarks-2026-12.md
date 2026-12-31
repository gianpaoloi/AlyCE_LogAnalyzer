# Parallel single-file parsing: before/after benchmarks (2026-12-31)

Before/after measurement for Phase 1 of [priority-changes-plan.md](priority-changes-plan.md): parsing one large
seekable file in line-aligned byte ranges (`feature/parsing-parallelo`, head `55631144`) against its base
(`main` at `dd0e06a`). Both sides were built in Release from the same tree apart from the Phase 1 change and run
on the same machine against the same corpus files, so the deltas below are the progression attributable to the
change on this host — not a promise for other hardware.

## Environment and corpus

Measured on 2026-12-31. Everything in this table was recorded for this run; fields that were not recorded are
marked as such instead of being reconstructed.

| Item | Value |
|---|---|
| Date | 2026-12-31 |
| Host | Shared KVM virtual machine (not dedicated hardware; other tenants can add noise) |
| CPU | AMD EPYC 9D25 126-Core Processor (host model), 4 logical CPUs visible, 1 thread per core, **1.5-CPU quota** |
| RAM | About 7.8 GiB (plus about 1.0 GiB swap) |
| OS / kernel | Ubuntu 24.04.5 LTS, Linux 7.0.0-58-generic, x86_64 |
| SDK / runtime | .NET SDK 10.0.405, runtime 10.0.16, X64 RyuJIT x86-64-v4 |
| Build | Release, both sides built from the same tree apart from the Phase 1 change |
| Harness | BenchmarkDotNet 0.15.8 (Monitoring, 1 warmup + 3 iterations, median) and an interleaved end-to-end harness (median of 5); process high priority was not available (permission denied) |
| GC | Non-concurrent workstation GC, as configured in `LogAnalyzer.Benchmarks` (`ConcurrentGarbageCollection=false`); no server GC |
| Corpus | `LogGenerator.EnsureFileMb` synthetic JSON-lines, seed 42, about 250 bytes/line, 1, 10, 50, 100, 250 and 500 MB, generated once and reused by both sides; anonymizer runs use the example rules plus about 100 user names |
| Storage, power/thermal state | Not recorded |

The parallel parser starts up to 4 workers (`Environment.ProcessorCount`), so on this host the workers contend
for roughly one and a half cores. Expect larger gains on an unthrottled multi-core machine and treat these
numbers as a lower bound, not the feature's ceiling.

One caveat versus the historical table in [benchmarks.md](benchmarks.md): the generator embeds
`Guid.NewGuid()` session ids, so a regenerated corpus is never byte-identical to the historical one, and the
historical timings came from a different, faster machine (about 110–130 MB/s sequential there versus about
49–61 MB/s here; the historical environment is only partly recorded, see
[benchmarks.md](benchmarks.md#execution-environment)). The allocated-memory figures match the historical ones
almost exactly (132.6 vs 132 MB at 50 MB, 661 vs 661 MB at 250 MB), which shows the corpus shape is the same;
compare only the before/after deltas measured here, not absolute seconds against the historical table.

## Method

Two measurements, because each controls a different bias:

1. **Original repository benchmarks**: `FileSizeLoadBenchmarks.Load` (BenchmarkDotNet 0.15.8, Monitoring,
   1 warmup + 3 iterations, MemoryDiagnoser, non-concurrent workstation GC as configured in the benchmarks
   project), run unchanged on `main` first and then on the branch, same corpus directory for both.
   BenchmarkDotNet runs the two sides sequentially, so slow host drift can favour the second side.
2. **Interleaved harness**: a small program calling `LogStore.LoadFromPathsAsync` end to end (parse, merge,
   stats/indexes — the load the user waits for), one warmup load plus one timed load per process, alternating
   main/branch processes for 5 pairs per configuration, default GC. Alternation cancels host drift; the
   median of 5 is reported. Entry counts and total message characters were checked identical between sides
   with the anonymizer off.

## Results: original benchmarks (BenchmarkDotNet, median of 3)

| File | Anonymizer | main (ms) | branch (ms) | Time delta | Allocated main → branch |
|---:|---|---:|---:|---:|---:|
| 1 MB | off | 25 | 26 | +1% | 2.7 → 2.7 MB |
| 1 MB | on | 79 | 48 | −40% (noise, sub-100 ms) | 4.5 → 4.5 MB |
| 10 MB | off | 173 | 413 | **+139%** | 24.9 → 25.5 MB (+2%) |
| 10 MB | on | 377 | 586 | **+55%** | 32.5 → 40.8 MB (+26%) |
| 50 MB | off | 888 | 810 | −9% | 132.6 → 135.2 MB (+2%) |
| 50 MB | on | 1,245 | 1,217 | −2% | 170.6 → 220.6 MB (+29%) |
| 100 MB | off | 1,631 | 1,444 | −11% | 264.7 → 272.6 MB (+3%) |
| 100 MB | on | 2,614 | 2,286 | −13% | 340.7 → 429.1 MB (+26%) |
| 250 MB | off | 4,606 | 4,090 | −11% | 661.4 → 680.8 MB (+3%) |
| 250 MB | on | 6,898 | 5,845 | −15% | 850.9 → 1,068.3 MB (+26%) |
| 500 MB | off | 10,278 | 8,956 | −13% | 1,322.3 → 1,400.7 MB (+6%) |
| 500 MB | on | 15,117 | 12,151 | −20% | 1,701.5 → 2,115.8 MB (+24%) |

## Results: interleaved harness (median of 5 alternating pairs)

| File | Anonymizer | main (ms) | branch (ms) | Time delta | Allocated main → branch |
|---:|---|---:|---:|---:|---:|
| 50 MB | off | 946 (877–1,009) | 1,121 (1,082–1,373) | **+19%** | 132.6 → 135.2 MB (+2%) |
| 100 MB | off | 2,042 (1,920–2,097) | 1,928 (1,823–2,183) | −6% | 264.7 → 268.8 MB (+2%) |
| 250 MB | off | 5,210 (5,113–5,682) | 5,066 (4,714–5,405) | −3% | 661.4 → 684.7 MB (+4%) |
| 100 MB | on | 3,116 (2,897–3,290) | 3,078 (2,894–3,222) | −1% | 356.5 → 431.5 MB (+21%) |

## Reading

- **Large files get faster, modestly on this host.** At 100–500 MB the original benchmarks show 9–20% less
  load time; the drift-controlled harness shows a smaller 1–6% at 100–250 MB. The truth on this
  quota-limited host is in that range; the gap between the two methods (GC mode, run order, 3 vs 5 samples)
  is itself a measure of the noise. Neither method supports claiming a multi-core speedup factor here.
- **Files just above the 8 MB threshold get slower.** At 10 MB the parallel path is 55–139% slower, and the
  harness still shows +19% at 50 MB: range setup, extra streams and the merge cost more than two-to-four
  contended workers save. It was not changed as part of this measurement; afterwards, on 2026-12-31,
  `ParallelParseMinBytes` was raised from 8 MB to 64 MB, so files under 64 MB keep the sequential path
  and only the sizes that gained here (100 MB and up) parse in parallel.
- **The anonymizer allocates about a quarter more in parallel** (+21–29% at every size, both methods).
  The anonymizer instance and its placeholder maps are shared by every worker, so the cause is not
  per-worker state: it is the shared `Regex` instances. A `Regex` caches a single runner, so contended
  workers allocate a fresh runner for almost every match. A microbenchmark of the e-mail/IP patterns
  over 200k synthetic messages measured about 112 MB allocated at degree 4 with shared instances versus
  ~0 with one instance per thread, which was also faster (275 vs 375 ms on this host); a capturing
  lambda passed to `ConcurrentDictionary.GetOrAdd` added about 61 B per placeholder lookup, hit or miss.
  Without the anonymizer the extra allocation is only +2–6% (per-worker intern pools, range lists and
  the merge copy). A side effect visible in the harness: with the anonymizer on, total message
  length differs slightly run to run on the branch (placeholder numbering depends on worker completion
  order), while entry counts stay identical; with it off, output is byte-for-byte equivalent.
- **Correctness held throughout**: identical entry counts on every run, identical message totals with the
  anonymizer off, no load errors, including the 500 MB / 2M-entry corpus.

## Reproduce locally

Follow [Run the benchmarks locally](benchmarks.md#run-the-benchmarks-locally) for the full procedure:
clone only a trusted repository/commit, install the SDK pinned in `global.json` without administrator
rights if needed (no MAUI workload), generate the corpus once, then run the original benchmark in two
worktrees — `main` and this branch — against the same reused temp corpus:

```powershell
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*FileSizeLoadBenchmarks*"
```

Record both commit SHAs, the SDK/runtime, CPU model, logical CPUs and any VM/container CPU quota, RAM
and OS with the numbers, alternate the sides for at least three runs each, and compare medians rather
than best runs. The interleaved harness used above is a throwaway program around
`LogStore.LoadFromPathsAsync` (warmup load, then one timed load, alternating processes); it is not
committed, since the BenchmarkDotNet suite is the repository's repeatable measurement. Re-run on an
unthrottled multi-core machine before publishing any speedup number in user-facing documentation.

## Regression follow-up (2026-12-31)

The regressions above were analyzed and the targeted fixes applied on the same branch:

- **Thread-local regex instances** in `LogAnonymizer` (e-mail, IP, literal/user needles, custom rules,
  keep-emails), while the placeholder maps stay shared, so the same value still gets the same stand-in
  on every thread. Patterns are still compiled once at configuration time so invalid rules are reported
  immediately; each thread compiles its own instance on first use.
- **Placeholder lookups** fast-path a hit and use a static `GetOrAdd` factory with state, removing the
  per-call delegate allocation.
- **Per-parser anonymized-field cache** for thread/cid/logger, so workers stop contending on the shared
  field cache three times per line; it resets when the anonymizer instance changes.
- **Lazy prefix merge**: completed ranges reach the publisher unmerged and are merged only when a
  partial publish actually happens, instead of copying the whole prefix on every range completion and
  discarding most of those copies to throttling.
- **More ranges than cores** (up to four per core, still at most `ProcessorCount` workers), so the
  slowest range no longer sets the load time on its own.

What remains, and why it is acceptable with the 64 MB threshold: below 64 MB the sequential path is
unchanged apart from the anonymizer allocation fixes, which also help sequential loads; at 64 MB and up
the measured parallel gain on this quota-limited host was already positive before these fixes, and the
fixes remove the main parallel-only allocation source rather than adding work. The residual +2–6%
allocation without the anonymizer is the price of range lists, per-worker intern pools and one merge
copy of the references. A before/after re-run of the tables above on an unthrottled multi-core machine
is still the measurement that decides any published speedup number.

### Re-run after the fixes (2026-12-31, same host and corpus)

Build and equivalence were verified in this environment after explicit maintainer confirmation:
Release build of Core and Tests succeeded (one pre-existing-style `CS9124` warning in `LogStore`),
and an in-process harness equivalent to `ParallelParsingTests` passed — mixed corpus 601 = 601,
equal/out-of-order timestamps 400 = 400, one enormous line 3 = 3, anonymized loads masked in both
paths, cancellation declared, default threshold 67,108,864 bytes. The xUnit suite itself could not
run here: `vstest` does not connect to its testhost in this environment, so CI or a Windows machine
remains its first real run.

Original `FileSizeLoadBenchmarks.Load` re-run on the fixed branch (head `507b63a`, threshold 64 MB),
same corpus directory, median of 3, against the `main` and pre-fix branch medians above:

| File | Anonymizer | main (ms) | pre-fix (ms) | after fixes (ms) | Allocated main → pre-fix → after |
|---:|---|---:|---:|---:|---:|
| 10 MB | off | 173 | 413 | 206 | 24.9 → 25.5 → 24.9 MB |
| 10 MB | on | 377 | 586 | 422 | 32.5 → 40.8 → 32.6 MB |
| 50 MB | off | 888 | 810 | 906 | 132.6 → 135.2 → 132.6 MB |
| 50 MB | on | 1,245 | 1,217 | 1,304 | 170.6 → 220.6 → 170.7 MB |
| 100 MB | off | 1,631 | 1,444 | 1,571 | 264.7 → 272.6 → 270.1 MB |
| 100 MB | on | 2,614 | 2,286 | 2,478 | 340.7 → 429.1 → 356.1 MB |
| 250 MB | off | 4,606 | 4,090 | 4,184 | 661.4 → 680.8 → 678.5 MB |
| 250 MB | on | 6,898 | 5,845 | 6,484 | 850.9 → 1,068.3 → 893.2 MB |
| 500 MB | off | 10,278 | 8,956 | 9,047 | 1,322.3 → 1,400.7 → 1,378.6 MB |
| 500 MB | on | 15,117 | 12,151 | 12,864 | 1,701.5 → 2,115.8 → 1,835.6 MB |

Interleaved harness, median of 5 alternating triples (main / pre-fix / after), same corpus:
50 MB off 1,047 / 1,225 / 1,012 ms; 100 MB off 2,080 / 1,738 / 1,997 ms;
250 MB off 4,974 / 4,800 / 4,824 ms; 100 MB on 3,091 / 3,045 / 3,362 ms
(allocated 356.5 / 431.9 / 372.0 MB); 250 MB on 8,033 / 7,676 / 7,794 ms
(allocated 875.2 / 1,085.4 / 912.0 MB). Entry counts identical everywhere; message totals
identical with the anonymizer off.

Reading: the anonymizer allocation regression is fixed — from +21–29% over `main` pre-fix to
about +4–8% after, in line with the non-anonymizer parallel overhead — and files under the
64 MB threshold allocate exactly like `main` again. Load time after the fixes stays below
`main` at 100–500 MB in the original benchmarks (−4% to −15% median) while giving back a
little of the pre-fix branch's time, which was bought with the extra allocations; the
interleaved harness is noisier and shows roughly parity at 250 MB. On this 1.5-CPU-quota host
none of this supports a published multi-core speedup factor; that still needs an unthrottled
machine.
