| Lines | Time off (s) | Time on (s) | Time × | Allocated off (MB) | Allocated on (MB) | Allocated × |
|---:|---:|---:|---:|---:|---:|---:|
| 10,000 | 0.04 | 0.10 | 2.3× | 6 | 11 | 1.7× |
| 100,000 | 0.21 | 0.32 | 1.6× | 66 | 85 | 1.3× |
| 500,000 | 0.90 | 1.74 | 1.9× | 331 | 426 | 1.3× |
| 1,000,000 | 2.50 | 3.26 | 1.3× | 661 | 851 | 1.3× |

| Message | Time, empty rules (ns) | Time, example rules (ns) | Allocated, empty (B) | Allocated, example (B) |
|---|---:|---:|---:|---:|
| PlainMessage | 23 | 131 | 0 | 0 |
| MessageWithIp | 529 | 718 | 184 | 184 |
| MessageWithEmail | 543 | 531 | 144 | 144 |
| MessageWithHost | 148 | 630 | 0 | 552 |
| MessageWithUser | 425 | 1209 | 408 | 240 |
| LongException | 1417 | 1606 | 1232 | 1232 |
| RepeatedField | 6 | 5 | 0 | 0 |

| Parsing one line | Time (ns) | Allocated (B) |
|---|---:|---:|
| Anonymize off | 2359 | 608 |
| Anonymize on | 3915 | 896 |
