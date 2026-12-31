# Anonymizer cost: benchmarks

What the **Anonymize** option costs while loading, measured with [BenchmarkDotNet](https://benchmarkdotnet.org/)
(project `LogAnalyzer.Benchmarks`). The figures are indicative and the run-to-run spread is large for the bigger
logs, so compare the ratios rather than the absolute numbers. For load, filter, triage and export by file size
(1 – 500 MB) see [benchmarks.md](benchmarks.md).

## Execution environment

Historical run behind the tables below — only what was recorded at the time:

| Item | Recorded value |
|---|---|
| Host / CPU | One laptop, Intel Core Ultra 7 265U |
| SDK / runtime | .NET 10 (exact SDK and runtime versions not recorded) |
| Build | Release |
| Harness | BenchmarkDotNet (version and job settings not recorded) |
| Date, OS, RAM, core count, GC mode, storage | Not recorded — not reconstructed after the fact |

The anonymizer on/off load was re-measured on 2026-12-31 on a different, fully recorded host (shared Linux VM,
AMD EPYC 9D25, 4 logical CPUs visible with a 1.5-CPU quota, about 7.8 GiB RAM, Ubuntu 24.04.5 LTS,
.NET SDK 10.0.405 / runtime 10.0.16, Release, BenchmarkDotNet 0.15.8, non-concurrent workstation GC); those
numbers, corpus and method are in
[parallel-parsing-benchmarks-2026-12.md](parallel-parsing-benchmarks-2026-12.md#environment-and-corpus) and are
not mixed into the historical tables below.

## How the logs were built

`LogGenerator` writes deterministic JSON-lines logs of 10,000, 100,000, 500,000 and 1,000,000 lines (2 MB to 250 MB).
The messages are a realistic mix: about 45 % plain, the rest carrying an IP address, an e-mail, a host / database /
customer name, a user name, or a long exception. The rules are the documented example plus about 100 listed users.
The rules are built once before the measurement, so a run measures reading and anonymizing, not compiling the regexes.

## Load time and memory by log size

![Load time by log size](benchmarks/load-time.svg)

![Memory allocated while loading](benchmarks/load-allocations.svg)

| Lines | Time off (s) | Time on (s) | Time × | Allocated off (MB) | Allocated on (MB) | Allocated × |
|---:|---:|---:|---:|---:|---:|---:|
| 10,000 | 0.04 | 0.10 | 2.3× | 6 | 11 | 1.7× |
| 100,000 | 0.21 | 0.32 | 1.6× | 66 | 85 | 1.3× |
| 500,000 | 0.90 | 1.74 | 1.9× | 331 | 426 | 1.3× |
| 1,000,000 | 2.50 | 3.26 | 1.3× | 661 | 851 | 1.3× |

- Time and allocations grow linearly with the number of lines, with or without the anonymizer.
- Anonymizing adds roughly 1.3–2× to the load time and 1.3–1.7× to the memory allocated while loading. The extra
  allocations are temporary (the garbage collector reclaims them); the memory kept afterwards is about 10 % higher.
- A log in which every line contains an IP, an e-mail or a host costs more (up to about 2.5× the time and 3× the
  allocations in earlier measurements), because every line is rewritten; a log with few such values costs less.

## Cost of one text

![Time to anonymize one text](benchmarks/text-time.svg)

![Memory allocated per text](benchmarks/text-allocations.svg)

| Message | Time, empty rules (ns) | Time, example rules (ns) | Allocated, empty (B) | Allocated, example (B) |
|---|---:|---:|---:|---:|
| PlainMessage | 23 | 131 | 0 | 0 |
| MessageWithIp | 529 | 718 | 184 | 184 |
| MessageWithEmail | 543 | 531 | 144 | 144 |
| MessageWithHost | 148 | 630 | 0 | 552 |
| MessageWithUser | 425 | 1209 | 408 | 240 |
| LongException | 1417 | 1606 | 1232 | 1232 |
| RepeatedField | 6 | 5 | 0 | 0 |

- A message with nothing to hide costs tens of nanoseconds and allocates nothing: a pre-check skips the regexes.
- The cost is in the messages that do contain something: the new string, plus the work to find each match.
- Repeated short fields (logger, thread id, correlation id) are answered from a cache.

| Parsing one line | Time (ns) | Allocated (B) |
|---|---:|---:|
| Anonymize off | 2359 | 608 |
| Anonymize on | 3915 | 896 |

## Repeat the measurement

```powershell
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*"          # about 25 minutes
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*LoadScaling*"   # just the size scaling
dotnet run -c Release --project LogAnalyzer.Benchmarks -- charts                 # rebuild docs/benchmarks from the results
```

The generated logs are kept in `%TEMP%\alyce-bench` (about 400 MB; delete the folder when done). Close other
programs while measuring: a busy machine makes the timings noisy.
