### 10,000 rows

| Duplicates | similar-first | similar-count | exact-first | exact-count | anyLogger-first | anyLogger-count |
|---:|---:|---:|---:|---:|---:|---:|
| 0% | 4.0 ms / 3.57 MB | 4.9 ms / 3.80 MB | 5.0 ms / 3.57 MB | 6.5 ms / 3.80 MB | 4.4 ms / 3.57 MB | 5.2 ms / 3.80 MB |
| 50% | 3.8 ms / 1.83 MB | 4.1 ms / 1.95 MB | 4.3 ms / 2.22 MB | 5.7 ms / 2.38 MB | 3.3 ms / 1.83 MB | 3.9 ms / 1.95 MB |
| 90% | 2.3 ms / 0.54 MB | 2.4 ms / 0.56 MB | 3.4 ms / 1.13 MB | 3.5 ms / 1.21 MB | 2.2 ms / 0.54 MB | 2.4 ms / 0.56 MB |
| 99% | 2.1 ms / 0.24 MB | 1.8 ms / 0.25 MB | 2.4 ms / 0.43 MB | 2.5 ms / 0.44 MB | 1.9 ms / 0.24 MB | 1.9 ms / 0.25 MB |

### 100,000 rows

| Duplicates | similar-first | similar-count | exact-first | exact-count | anyLogger-first | anyLogger-count |
|---:|---:|---:|---:|---:|---:|---:|
| 0% | 37 ms / 33.7 MB | 42 ms / 36.0 MB | 41 ms / 33.7 MB | 50 ms / 36.0 MB | 38 ms / 33.7 MB | 42 ms / 36.0 MB |
| 50% | 27 ms / 17.4 MB | 36 ms / 18.6 MB | 39 ms / 21.6 MB | 44 ms / 23.2 MB | 28 ms / 17.4 MB | 34 ms / 18.6 MB |
| 90% | 25 ms / 5.40 MB | 26 ms / 5.63 MB | 30 ms / 10.4 MB | 34 ms / 11.1 MB | 24 ms / 5.40 MB | 23 ms / 5.63 MB |
| 99% | 20 ms / 2.55 MB | 20 ms / 2.57 MB | 27 ms / 3.91 MB | 30 ms / 4.06 MB | 20 ms / 2.55 MB | 21 ms / 2.57 MB |

### 1,000,000 rows

| Duplicates | similar-first | similar-count | exact-first | exact-count | anyLogger-first | anyLogger-count |
|---:|---:|---:|---:|---:|---:|---:|
| 0% | 477 ms / 319.8 MB | 584 ms / 342.7 MB | 585 ms / 319.8 MB | 662 ms / 342.7 MB | 507 ms / 319.8 MB | 620 ms / 342.7 MB |
| 50% | 471 ms / 166.3 MB | 456 ms / 177.7 MB | 486 ms / 201.8 MB | 518 ms / 216.9 MB | 430 ms / 166.3 MB | 435 ms / 177.7 MB |
| 90% | 605 ms / 52.0 MB | 555 ms / 54.3 MB | 578 ms / 100.4 MB | 514 ms / 106.6 MB | 279 ms / 52.0 MB | 323 ms / 54.3 MB |
| 99% | 327 ms / 25.6 MB | 230 ms / 25.9 MB | 411 ms / 38.2 MB | 404 ms / 39.7 MB | 317 ms / 25.6 MB | 363 ms / 25.9 MB |

### Cold first activation

| Rows | Duplicates | similar | exact | anyLogger |
|---:|---:|---:|---:|---:|
| 10,000 | 0% | 44 ms / 8.60 MB | 8.6 ms / 6.01 MB | 62 ms / 8.60 MB |
| 10,000 | 90% | 44 ms / 5.55 MB | 5.6 ms / 3.53 MB | 44 ms / 5.55 MB |
| 100,000 | 0% | 88 ms / 84.1 MB | 57 ms / 58.2 MB | 83 ms / 84.1 MB |
| 100,000 | 90% | 68 ms / 55.5 MB | 42 ms / 34.5 MB | 73 ms / 55.5 MB |
| 1,000,000 | 0% | 2,050 ms / 830.8 MB | 931 ms / 563.9 MB | 1,679 ms / 830.8 MB |
| 1,000,000 | 90% | 1,342 ms / 553.9 MB | 811 ms / 342.0 MB | 1,655 ms / 553.9 MB |

