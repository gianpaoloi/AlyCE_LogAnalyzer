# Anonymizer cost: benchmarks

What the **Anonymize** option costs while loading, measured with [BenchmarkDotNet](https://benchmarkdotnet.org/)
(project `LogAnalyzer.Benchmarks`). The figures are indicative and the run-to-run spread is large for the bigger
logs, so compare the ratios and the allocations rather than the absolute numbers. For load, filter, triage and
export by file size (1 – 500 MB) see [benchmarks.md](benchmarks.md).

## Execution environment

All tables below come from one run on 2027-01-02, on the same machine, with the corpus generated that day:

| Item | Value |
|---|---|
| Date | 2027-01-02 |
| Host | Lenovo 21SSS40S00 laptop (physical machine, not a VM) |
| CPU | Intel Core Ultra 7 265U, 12 physical / 14 logical cores |
| RAM | 32 GB installed (about 30.9 GiB visible) |
| OS | Windows 11 Enterprise, build 10.0.26200 (25H2) |
| SDK / runtime | .NET SDK 10.0.405, runtime 10.0.16, win-x64, Release |
| Harness | BenchmarkDotNet 0.15.8, Monitoring, 1 warmup + 3 iterations, median |
| GC | Non-concurrent workstation GC, as configured in `LogAnalyzer.Benchmarks` |
| Power | Plugged in (on AC, charge 99 % at the start of the suite) |

The earlier tables of this document came from a laptop with an Intel Core Ultra 7 265U whose date, OS and
settings were not recorded. They are replaced by this run and are not mixed with it.

## How the logs were built

`LogGenerator` writes deterministic JSON-lines logs of 10,000, 100,000, 500,000 and 1,000,000 lines (about
2.6 MB to 262 MB). The messages are a realistic mix: about 45 % plain, the rest carrying an IP address, an e-mail,
a host / database / customer name, a user name, or a long exception. The rules are the documented example plus
about 100 listed users. The rules are built once before the measurement, so a run measures reading and anonymizing,
not compiling the regexes.

## Load time and memory by log size

![Load time by log size](benchmarks/load-time.svg)

![Memory allocated while loading](benchmarks/load-allocations.svg)

| Lines | Time off (s) | Time on (s) | Time × | Allocated off (MB) | Allocated on (MB) | Allocated × |
|---:|---:|---:|---:|---:|---:|---:|
| 10,000 | 0.07 | 0.13 | 1.7× | 6 | 8 | 1.3× |
| 100,000 | 0.20 | 0.33 | 1.6× | 66 | 85 | 1.3× |
| 500,000 | 0.91 | 0.79 | 0.9× | 337 | 434 | 1.3× |
| 1,000,000 | 1.17 | 1.86 | 1.6× | 675 | 916 | 1.4× |

- Allocations grow linearly with the number of lines, with or without the anonymizer, and the anonymizer adds
  about 29–36 % to the memory allocated while loading in every row of this run.
- The time ratio is 0.9× to 1.7× here. The 500,000-line row shows the anonymized load faster than the plain one,
  which is noise on this laptop. Read the 100,000 and 1,000,000-line rows and the allocations, not any single time
  ratio.
- The extra allocations are temporary (the garbage collector reclaims them). This run measures allocation during the
  load, not the memory kept afterwards.
- A log in which every line contains an IP, an e-mail or a host costs more, because every line is rewritten; a log
  with few such values costs less. The corpus here is the mix described above.

## Cost of one text

![Time to anonymize one text](benchmarks/text-time.svg)

![Memory allocated per text](benchmarks/text-allocations.svg)

| Message | Time, empty rules (ns) | Time, example rules (ns) | Allocated, empty (B) | Allocated, example (B) |
|---|---:|---:|---:|---:|
| PlainMessage | 18 | 105 | 0 | 0 |
| MessageWithIp | 476 | 586 | 184 | 184 |
| MessageWithEmail | 310 | 576 | 144 | 144 |
| MessageWithHost | 66 | 518 | 0 | 552 |
| MessageWithUser | 197 | 889 | 408 | 240 |
| LongException | 1048 | 1681 | 1232 | 1232 |
| RepeatedField | 4 | 4 | 0 | 0 |

- A message with nothing to hide costs tens of nanoseconds and allocates nothing with empty rules. With the example
  rules the same plain message costs about 100 ns and still allocates nothing.
- The cost is in the messages that do contain something: the new string, plus the work to find each match.
- Repeated short fields (logger, thread id, correlation id) are answered from a cache.

| Parsing one line | Time (ns) | Allocated (B) |
|---|---:|---:|
| Anonymize off | 1475 | 608 |
| Anonymize on | 2256 | 896 |

## Repeat the measurement

```powershell
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*"          # about 31 minutes for all 162 benchmarks (2027-01-02 laptop, plugged in)
dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*LoadScaling*"   # just the size scaling
dotnet run -c Release --project LogAnalyzer.Benchmarks -- charts                 # rebuild docs/benchmarks from the results
```

The generated logs are kept in `%TEMP%\alyce-bench` (about 911 MB for the size set plus the line-count set; delete the
folder when done). Close other programs while measuring, plug the laptop in, and keep the same power state for both
sides of any comparison: a busy or battery-powered machine makes the timings noisy.
