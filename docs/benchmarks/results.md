| Lines | Time off (s) | Time on (s) | Time × | Allocated off (MB) | Allocated on (MB) | Allocated × |
|---:|---:|---:|---:|---:|---:|---:|
| 10,000 | 0.07 | 0.13 | 1.7× | 6 | 8 | 1.3× |
| 100,000 | 0.20 | 0.33 | 1.6× | 66 | 85 | 1.3× |
| 500,000 | 0.91 | 0.79 | 0.9× | 337 | 434 | 1.3× |
| 1,000,000 | 1.17 | 1.86 | 1.6× | 675 | 916 | 1.4× |

| Message | Time, empty rules (ns) | Time, example rules (ns) | Allocated, empty (B) | Allocated, example (B) |
|---|---:|---:|---:|---:|
| PlainMessage | 18 | 105 | 0 | 0 |
| MessageWithIp | 476 | 586 | 184 | 184 |
| MessageWithEmail | 310 | 576 | 144 | 144 |
| MessageWithHost | 66 | 518 | 0 | 552 |
| MessageWithUser | 197 | 889 | 408 | 240 |
| LongException | 1048 | 1681 | 1232 | 1232 |
| RepeatedField | 4 | 4 | 0 | 0 |

| Parsing one line | Time (ns) | Allocated (B) |
|---|---:|---:|
| Anonymize off | 1475 | 608 |
| Anonymize on | 2256 | 896 |
