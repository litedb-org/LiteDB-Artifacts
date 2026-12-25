# v6 performance PR: speed by document size, API and callers

Harness: branch `v6/wip-perf-speed`, one commit `b94eadfb6` on `dd57fadd9`. Harness and docs only; `LiteDB/`, the gate
(`tools/Ab5021Benchmarks/*.cs`, `run.py`, `gate.json`) and `benchmark-gate.yml` are unchanged.
Libraries: 5.0.21 (NuGet), before = `508928a7a`, after = `dd57fadd9`.
Raw results: `perf-speed-evidence/`. Every job folder holds `report.md`, CSV files, `environment.json` and the raw rounds.

## Summary

- No slowdown against "before" that I can tie to the code. Reads and bulk writes are much faster in every size.
- Slower than 5.0.21: single inserts and deletes on a real disk, filtered counts and projections on heavy documents,
  and inserts by several callers at once. Literal index lookups are up to 12 % slower in places.
- An index lookup with a new literal value costs 390–440 µs because it compiles two dynamic methods. Deferring that
  compilation would bring it to about 11–21 µs.
- Parallel reads: the shared lock in `WalIndexService` costs 3–24 % on 4 processors while the log holds changes,
  and mostly less right after a checkpoint. It is not what stops the scaling on these machines.

## Runs

All on `JKamsker/LiteDB`, workflow `speed-report.yml`, because the upstream runner queue was backed up. The harness
commit changed between runs as I added sets; the measured libraries did not (except that the trial has no "before").

| Run | Harness | Sets | Folder | Result |
|---|---|---|---|---|
| 51279103198 | `8490ffcf6` | small, medium, heavy, lookup, commit, reads, inserts, inserts_durable | `full-51279103198` | 31 of 32 jobs green, one red (below) |
| 51281743261 | `08bb7cfb4` | commit with one sync, fields | `diagnosis-51281743261` | green |
| 51284110855 | `9e6ff08b0` | scaling | `scaling-51284110855` | green |
| 51284745352 | `2fd1bfd51` | commit without early writeback, commit and inserts on a RAM disk | `disk-51284745352` | green |
| 51292294730 | `b94eadfb6` | writers on disk and on a RAM disk | `writers-51292294730` | green |
| 51276251963 | `aeadb4d68` | trial without "before" | `trial-51276251963` | green |

- **The red job** is `inserts`, Linux, net8.0: a **5.0.21** process (16 collections, 256 threads, round 5) stopped with
  `LiteException: request page must be less or equals lastest page in data file`. 5.0.21 also threw two
  `IndexOutOfRangeException` in the same cell on net10.0. It is a finding, so I did not re-run the job. That cell has
  four instead of five rounds for 5.0.21. No v6 process failed, and no run showed a lost, duplicate or wrong document in v6.
- Run 51276087157 failed to build because of a mistake in my project setup and measured nothing. I cancelled the runs
  that my pushes triggered.
- Run 51284497214 (`lookup`, dispatched on this branch at 08:16 UTC) was not started by me. I left it alone and did not use it.

## Method

- Linux (ubuntu-24.04) and Windows (2025), net8.0 and net10.0, 4 processors. Below: L10, L8, W10, W8.
- 10 rounds in rotating order, one process per library, API and round. Three timed loops after a warmup, garbage
  collection before each timer, tiered compilation off. Most loops take 26 ms or more; some in `lookup` take 17–40 ms.
  Each report lists the shortest one.
- v6 runs with `DurableCommits=false`, except in `inserts_durable`. Same data, seeds and settings for all three.
- Marks on a ratio: none = the ranges of the rounds do not overlap. `*` = they overlap, but all rounds, compared
  pairwise, agree on the direction. `~` = within the noise. Below 1 means faster.
- The longest job took 30 minutes; no limit was raised.

## Results by document size

Microseconds per operation. Bulk operations are per document; filter, count, sort, projection and read_all are per
call. For `generated` the last column compares with runtime mapping on 5.0.21. All platforms with ranges: the reports in
`full-51279103198`.

### Small

| API | operation | L10 µs: 5.0.21 / before / after | after ÷ before (L10 L8 W10 W8) | after ÷ 5.0.21 (L10 L8 W10 W8) |
|---|---|--:|---|---|
| BsonDocument | find_by_id | 20.9 / 14.4 / 9.58 | 0.66 0.66 0.68 0.68 | 0.46 0.47 0.48 0.47 |
| BsonDocument | index_query_eq | 324 / 336 / 327 | 0.97~ 0.98~ 0.98~ 0.99~ | 1.01~ 1.05* 1.04* 0.99~ |
| BsonDocument | index_parameter | 23 / 13.1 / 9.8 | 0.75 0.75 0.76 0.79 | 0.43 0.43 0.44 0.45 |
| BsonDocument | filter_1pct | 9,063 / 5,502 / 4,413 | 0.80 0.86* 0.83 0.89 | 0.49 0.54 0.55 0.63 |
| BsonDocument | count_filter | 9,534 / 5,379 / 4,353 | 0.81 0.83* 0.85 0.88 | 0.46 0.46 0.45 0.52 |
| BsonDocument | sort_top10 | 18,941 / 11,898 / 8,969 | 0.75 0.78 0.76 0.77 | 0.47 0.54 0.54 0.59 |
| BsonDocument | projection | 10,443 / 8,903 / 7,888 | 0.89 0.88 0.88 0.88~ | 0.76 0.65 0.63 0.70* |
| BsonDocument | read_all | 9,717 / 8,526 / 7,934 | 0.93 0.87 0.86* 0.92~ | 0.82 0.81 0.83 0.91~ |
| BsonDocument | insert_single | 47.9 / 61.8 / 52.7 | 0.85 0.99~ 0.97~ 1.01~ | 1.10 2.31 2.25 2.33* |
| BsonDocument | update_single | 26.3 / 25.7 / 18.6 | 0.72~ 0.89* 0.94 0.91~ | 0.71~ 1.02~ 1.59~ 1.19~ |
| BsonDocument | delete_single | 37 / 173 / 180 | 1.04 0.98~ 0.96~ 1.08~ | 4.86 2.75 2.34 2.41 |
| BsonDocument | insert_bulk | 9.27 / 11.3 / 3.56 | 0.31 0.41 0.43 0.43 | 0.38 0.48 0.48 0.50 |
| BsonDocument | update_bulk | 8.55 / 8.94 / 2.54 | 0.28 0.36 0.38 0.40 | 0.30 0.39 0.41 0.43 |
| mapped | find_by_id | 21.4 / 15.7 / 10.1 | 0.64 0.68 0.70 0.70 | 0.47 0.49 0.50 0.49 |
| mapped | index_query_eq | 328 / 341 / 331 | 0.97~ 0.97~ 0.98~ 0.99* | 1.01~ 1.09~ 1.04~ 0.99~ |
| mapped | index_parameter | 23.5 / 13.6 / 10.4 | 0.76 0.79 0.78 0.80 | 0.44 0.46 0.46 0.46 |
| mapped | index_linq | 22.2 / 15.2 / 12.1 | 0.80 0.78 0.82 0.82 | 0.55 0.54 0.57 0.56 |
| mapped | filter_1pct | 9,085 / 5,956 / 4,811 | 0.81 0.85~ 0.86 0.90 | 0.53 0.55 0.56 0.67 |
| mapped | count_filter | 9,790 / 5,721 / 4,666 | 0.82 0.84~ 0.83~ 0.87 | 0.48 0.47 0.47 0.55 |
| mapped | sort_top10 | 18,735 / 11,883 / 8,989 | 0.76 0.82 0.81 0.78 | 0.48 0.57 0.56 0.61 |
| mapped | projection | 11,273 / 10,218 / 9,276 | 0.91 0.89~ 0.88 0.90 | 0.82 0.72 0.68 0.78 |
| mapped | read_all | 14,049 / 13,587 / 12,755 | 0.94 0.91 0.92* 0.95 | 0.91 0.90 0.92* 0.98~ |
| mapped | insert_single | 48.4 / 62.3 / 52.9 | 0.85 1.04~ 0.99~ 0.99~ | 1.09 2.35 2.21 2.35 |
| mapped | update_single | 27.2 / 26.4 / 19.1 | 0.72~ 1.01~ 0.95~ 0.86~ | 0.70~ 1.01~ 1.64 1.11~ |
| mapped | delete_single | 36.6 / 173 / 181 | 1.05 0.98~ 1.02~ 1.07~ | 4.93 2.72 2.36 2.49 |
| mapped | insert_bulk | 9.84 / 9.79 / 4.06 | 0.41 0.43 0.46 0.47 | 0.41 0.46 0.48 0.52 |
| mapped | update_bulk | 8.86 / 8.29 / 3.02 | 0.36 0.38 0.43 0.41 | 0.34 0.37 0.42 0.41 |
| generated | find_by_id | – / 14 / 9.61 | 0.69 0.67 0.67 0.69 | 0.45 0.45 0.46 0.45 |
| generated | index_query_eq | – / 336 / 328 | 0.98~ 1.00~ 1.00~ 0.99~ | 1.00~ 1.07* 1.04* 0.99* |
| generated | index_parameter | – / 13.4 / 9.97 | 0.74 0.79 0.79 0.80 | 0.42 0.43 0.45 0.44 |
| generated | index_linq | – / 17.3 / 13.9 | 0.80 0.83* 0.81 0.84 | 0.63 0.63 0.64 0.66 |
| generated | filter_1pct | – / 5,866 / 4,722 | 0.80 0.86 0.88 0.87 | 0.52 0.54 0.56 0.65 |
| generated | count_filter | – / 5,825 / 4,616 | 0.79 0.86 0.86 0.87 | 0.47 0.47 0.47 0.54 |
| generated | sort_top10 | – / 11,873 / 8,831 | 0.74 0.80 0.79 0.78 | 0.47 0.56 0.54 0.59 |
| generated | projection | – / 10,144 / 9,214 | 0.91 0.90 0.87 0.90 | 0.82 0.72 0.66 0.76 |
| generated | read_all | – / 9,248 / 8,449 | 0.91 0.90 0.92* 0.94 | 0.60 0.56 0.58 0.60 |
| generated | insert_single | – / 62.1 / 52.6 | 0.85 1.05~ 0.98~ 1.12~ | 1.09 2.36 2.21 2.38 |
| generated | update_single | – / 25.9 / 18.9 | 0.73 0.92~ 0.97~ 0.80~ | 0.70 0.97~ 1.69 1.15~ |
| generated | delete_single | – / 177 / 179 | 1.01 0.96~ 1.01~ 0.98~ | 4.90 2.64 2.34 2.31 |
| generated | insert_bulk | – / 9.78 / 3.88 | 0.40 0.42 0.45 0.45 | 0.39 0.44 0.46 0.48 |
| generated | update_bulk | – / 8.15 / 2.94 | 0.36 0.37 0.40 0.40 | 0.33 0.35 0.39 0.39 |

### Medium

| API | operation | L10 µs: 5.0.21 / before / after | after ÷ before (L10 L8 W10 W8) | after ÷ 5.0.21 (L10 L8 W10 W8) |
|---|---|--:|---|---|
| BsonDocument | find_by_id | 17.4 / 12.2 / 8.66 | 0.71 0.70 0.69 0.62 | 0.50 0.49 0.50 0.45 |
| BsonDocument | index_query_eq | 285 / 306 / 301 | 0.98~ 0.99~ 0.97~ 0.98~ | 1.06* 1.02 1.01~ 1.01~ |
| BsonDocument | index_parameter | 18.5 / 10.9 / 8.79 | 0.80 0.80 0.78 0.73 | 0.47 0.46 0.49 0.43 |
| BsonDocument | filter_1pct | 15,329 / 14,511 / 6,529 | 0.45 0.47 0.46 0.52 | 0.43 0.47 0.48 0.52 |
| BsonDocument | count_filter | 8,548 / 22,019 / 6,450 | 0.29 0.30 0.28 0.32 | 0.75 0.83 0.82 1.01~ |
| BsonDocument | sort_top10 | 21,551 / 19,792 / 10,600 | 0.54 0.50 0.53 0.45 | 0.49 0.49 0.53 0.46 |
| BsonDocument | projection | 9,871 / 23,903 / 9,249 | 0.39 0.40 0.36 0.37 | 0.94~ 1.03~ 1.03~ 1.16 |
| BsonDocument | read_all | 16,670 / 15,410 / 14,679 | 0.95* 0.92 0.92* 0.94~ | 0.88 0.89 0.93* 0.89 |
| BsonDocument | insert_single | 63.4 / 160 / 159 | 1.00~ 0.95~ 0.90~ 0.98~ | 2.51 1.98 1.77~ 2.21 |
| BsonDocument | update_single | 25.6 / 35.6 / 34 | 0.96~ 0.96~ 0.87~ 0.94~ | 1.33 1.00~ 1.10~ 1.34 |
| BsonDocument | delete_single | 54.5 / 159 / 160 | 1.01~ 1.01~ 0.82~ 1.00~ | 2.94 2.49 1.70~ 2.25 |
| BsonDocument | insert_bulk | 11.7 / 10.2 / 4.17 | 0.41 0.41 0.41 0.39 | 0.36 0.40 0.24 0.26 |
| BsonDocument | update_bulk | 7.51 / 8.78 / 3.36 | 0.38 0.39 0.40 0.37 | 0.45 0.43 0.47 0.39 |
| mapped | find_by_id | 18.2 / 13 / 9.66 | 0.74 0.74 0.74 0.66 | 0.53 0.53 0.54 0.49 |
| mapped | index_query_eq | 287 / 311 / 308 | 0.99~ 0.99~ 1.01~ 0.99~ | 1.08~ 1.02* 1.00~ 1.02* |
| mapped | index_parameter | 19.8 / 11.8 / 9.73 | 0.82 0.82 0.83 0.75 | 0.49 0.50 0.53 0.47 |
| mapped | index_linq | 18.5 / 13 / 10.8 | 0.83 0.85 0.85* 0.81 | 0.58 0.61 0.62 0.58 |
| mapped | filter_1pct | 15,284 / 14,927 / 7,068 | 0.47 0.49 0.50 0.53 | 0.46 0.50 0.51 0.53 |
| mapped | count_filter | 8,642 / 22,029 / 6,720 | 0.31 0.31 0.31 0.32 | 0.78 0.83 0.86* 1.01~ |
| mapped | sort_top10 | 21,826 / 19,606 / 10,523 | 0.54 0.50 0.55 0.45 | 0.48 0.48 0.53 0.46 |
| mapped | projection | 10,815 / 25,163 / 10,654 | 0.42 0.43 0.41 0.38 | 0.99~ 1.03~ 1.02~ 1.19 |
| mapped | read_all | 28,313 / 26,770 / 25,975 | 0.97* 0.95 0.95* 0.95 | 0.92 0.95 0.94~ 0.96 |
| mapped | insert_single | 64.2 / 160 / 160 | 1.00~ 0.95~ 0.92~ 0.96 | 2.50 1.92~ 1.58* 2.14 |
| mapped | update_single | 26.2 / 34.2 / 33.8 | 0.99~ 0.87* 0.92~ 0.94 | 1.29 0.88~ 1.15~ 1.32~ |
| mapped | delete_single | 53.6 / 160 / 160 | 1.00~ 1.02~ 1.09~ 0.98~ | 2.98 2.37~ 2.00~ 2.20 |
| mapped | insert_bulk | 12.4 / 9.64 / 4.98 | 0.52 0.55 0.53 0.48 | 0.40 0.47 0.28 0.31 |
| mapped | update_bulk | 8.31 / 8.21 / 4.12 | 0.50 0.52 0.51 0.45 | 0.50 0.51 0.48 0.44 |
| generated | find_by_id | – / 12.3 / 8.66 | 0.70 0.71 0.72 0.63 | 0.48 0.46 0.50 0.43 |
| generated | index_query_eq | – / 308 / 307 | 1.00~ 0.99~ 1.00~ 0.98~ | 1.07* 1.01~ 1.00~ 1.00~ |
| generated | index_parameter | – / 10.9 / 8.98 | 0.82 0.80 0.80~ 0.75 | 0.45 0.45 0.50 0.42 |
| generated | index_linq | – / 13.6 / 11.4 | 0.84~ 0.88 0.85* 0.78 | 0.62 0.67 0.70 0.60 |
| generated | filter_1pct | – / 14,375 / 6,996 | 0.49 0.49 0.50 0.53 | 0.46 0.49 0.52 0.53 |
| generated | count_filter | – / 21,367 / 6,712 | 0.31 0.32 0.30 0.33 | 0.78 0.85 0.86* 1.02~ |
| generated | sort_top10 | – / 19,853 / 10,360 | 0.52 0.50 0.56 0.45 | 0.47 0.48 0.56 0.46 |
| generated | projection | – / 24,941 / 10,889 | 0.44 0.44 0.40 0.39 | 1.01~ 1.05* 1.05~ 1.19 |
| generated | read_all | – / 18,919 / 18,038 | 0.95~ 0.92 0.92~ 0.93~ | 0.64 0.60 0.63 0.62 |
| generated | insert_single | – / 160 / 160 | 1.00~ 1.03~ 0.94~ 0.97~ | 2.50 1.97~ 2.05 2.15 |
| generated | update_single | – / 36.7 / 32.8 | 0.89~ 0.85~ 0.95~ 0.92 | 1.25 0.86~ 1.32~ 1.30~ |
| generated | delete_single | – / 160 / 159 | 0.99~ 1.00~ 1.21~ 0.97~ | 2.96 2.37~ 2.20* 2.19 |
| generated | insert_bulk | – / 9.48 / 4.62 | 0.49 0.50 0.50 0.46 | 0.37 0.41 0.26 0.28 |
| generated | update_bulk | – / 7.81 / 3.8 | 0.49 0.47 0.47 0.42 | 0.46 0.44 0.44 0.41 |

### Heavy

| API | operation | L10 µs: 5.0.21 / before / after | after ÷ before (L10 L8 W10 W8) | after ÷ 5.0.21 (L10 L8 W10 W8) |
|---|---|--:|---|---|
| BsonDocument | find_by_id | 23.6 / 17.7 / 12.7 | 0.72 0.65 0.79 0.73 | 0.54 0.49 0.60 0.56 |
| BsonDocument | index_query_eq | 349 / 386 / 381 | 0.99~ 0.99~ 0.98* 0.97* | 1.09 1.05 1.00~ 1.04~ |
| BsonDocument | index_parameter | 24.7 / 15.6 / 12.5 | 0.80 0.73 0.84 0.81 | 0.51 0.45 0.57 0.50 |
| BsonDocument | filter_1pct | 40,286 / 38,060 / 16,453 | 0.43 0.40 0.44 0.50 | 0.41 0.41 0.43 0.47 |
| BsonDocument | count_filter | 12,737 / 44,810 / 16,489 | 0.37 0.33 0.35 0.41 | 1.29 1.53 1.33 1.62 |
| BsonDocument | sort_top10 | 47,569 / 44,487 / 21,730 | 0.49 0.32 0.48 0.52 | 0.46 0.33 0.47 0.51 |
| BsonDocument | projection | 14,558 / 47,656 / 20,163 | 0.42 0.37 0.43 0.45 | 1.38 1.64 1.59 1.66 |
| BsonDocument | read_all | 41,863 / 40,319 / 34,352 | 0.85 0.84 0.92 0.94~ | 0.82 0.83 0.90 0.92~ |
| BsonDocument | insert_single | 91.9 / 206 / 204 | 0.99~ 0.95~ 0.96~ 0.98~ | 2.22 1.35 1.71 2.19~ |
| BsonDocument | update_single | 35.8 / 45.7 / 37.8 | 0.83 0.82 0.91 0.87~ | 1.06~ 0.89~ 1.19~ 1.33~ |
| BsonDocument | delete_single | 80.1 / 196 / 193 | 0.99~ 0.98~ 1.01~ 1.02~ | 2.42 1.52 1.74 2.25~ |
| BsonDocument | insert_bulk | 13.5 / 20.4 / 8.92 | 0.44 0.48 0.50 0.50 | 0.66 0.64 0.68 0.67* |
| BsonDocument | update_bulk | 13.1 / 18.8 / 8.22 | 0.44 0.47 0.49 0.46 | 0.63 0.58 0.63 0.63 |
| mapped | find_by_id | 27.9 / 22.1 / 17.2 | 0.78 0.72 0.85 0.77 | 0.62 0.61 0.72 0.64 |
| mapped | index_query_eq | 365 / 403 / 399 | 0.99~ 0.98~ 0.99~ 0.97~ | 1.09* 1.06 1.01~ 1.06* |
| mapped | index_parameter | 29.3 / 20 / 17.2 | 0.86 0.79 0.90 0.84 | 0.59 0.57 0.70 0.59 |
| mapped | index_linq | 27.9 / 21.4 / 18.5 | 0.86 0.82 0.93 0.86 | 0.66 0.68 0.82 0.66 |
| mapped | filter_1pct | 41,476 / 37,968 / 17,428 | 0.46 0.39 0.47 0.51 | 0.42 0.42 0.45 0.49 |
| mapped | count_filter | 12,973 / 44,311 / 16,793 | 0.38 0.32 0.37 0.41 | 1.29 1.49 1.37 1.62 |
| mapped | sort_top10 | 47,147 / 44,117 / 21,577 | 0.49 0.35 0.48 0.53 | 0.46 0.33 0.48 0.51 |
| mapped | projection | 16,506 / 48,760 / 21,952 | 0.45 0.37 0.45 0.48 | 1.33 1.54 1.57 1.63 |
| mapped | read_all | 84,749 / 86,100 / 80,625 | 0.94* 0.91 0.96 0.96~ | 0.95* 0.99~ 1.04~ 0.99~ |
| mapped | insert_single | 97 / 201 / 201 | 1.00~ 0.86* 1.01~ 1.03~ | 2.07 1.13* 1.80 2.11 |
| mapped | update_single | 40.6 / 48.7 / 38.2 | 0.78 0.79 0.93~ 0.92* | 0.94~ 0.82~ 1.21 1.38 |
| mapped | delete_single | 77.1 / 200 / 191 | 0.96~ 0.94~ 0.97~ 1.00~ | 2.48 1.29 1.79 2.29 |
| mapped | insert_bulk | 19.2 / 22.8 / 13.9 | 0.61 0.55 0.63 0.62 | 0.72 0.74 0.77 0.74 |
| mapped | update_bulk | 19.1 / 20.7 / 11.6 | 0.56 0.54 0.60 0.59 | 0.61 0.69 0.70 0.67 |
| generated | find_by_id | – / 19 / 13.5 | 0.71 0.70 0.81 0.74 | 0.48 0.45 0.50 0.49 |
| generated | index_query_eq | – / 390 / 385 | 0.99~ 0.99~ 0.98~ 0.97~ | 1.06~ 1.00~ 0.98~ 1.03~ |
| generated | index_parameter | – / 16.9 / 13.7 | 0.81 0.77 0.87 0.83 | 0.47 0.44 0.50 0.47 |
| generated | index_linq | – / 20.3 / 17 | 0.84 0.84 0.91 0.87 | 0.61 0.62 0.76 0.61 |
| generated | filter_1pct | – / 37,504 / 17,273 | 0.46 0.40 0.47 0.51 | 0.42 0.42 0.45 0.48 |
| generated | count_filter | – / 45,169 / 17,025 | 0.38 0.33 0.36 0.41 | 1.31 1.55 1.36 1.63 |
| generated | sort_top10 | – / 44,313 / 21,504 | 0.49 0.38 0.47 0.52 | 0.46 0.34 0.47 0.50 |
| generated | projection | – / 48,353 / 21,945 | 0.45 0.37 0.46 0.48 | 1.33 1.58 1.59 1.62 |
| generated | read_all | – / 51,749 / 47,306 | 0.91 0.86 0.96~ 0.95~ | 0.56 0.56 0.59 0.57 |
| generated | insert_single | – / 203 / 199 | 0.98~ 0.92~ 0.97~ 0.99~ | 2.05 1.09~ 1.70 2.03 |
| generated | update_single | – / 45.2 / 38.8 | 0.86* 0.82 0.93~ 0.93~ | 0.96~ 0.75* 1.13* 1.34* |
| generated | delete_single | – / 195 / 195 | 1.00~ 0.96~ 0.96~ 0.97~ | 2.53 1.33 1.78 2.21 |
| generated | insert_bulk | – / 16.9 / 11.1 | 0.66 0.54 0.65 0.66 | 0.58 0.59 0.59 0.60 |
| generated | update_bulk | – / 15.3 / 9.16 | 0.60 0.51 0.62 0.61 | 0.48 0.53 0.51 0.54 |

## Slower than before

| What | Where | Ratio | Assessment |
|---|---|---|---|
| Single delete, small | L10 | 1.04 [1.02–1.06] | Disk-bound (~180 µs against 37 µs in 5.0.21). On the RAM disk 0.87 |
| Insert without checkpoint | L8 | 1.03 [1.00–1.04] | Disk-bound. On the RAM disk 0.79 |
| Checkpoint after 2,000 inserts | L8 | 1.20 [1.05–1.33] | Not confirmed: 1.44~ and 1.02~ in the two later runs |
| Building a LINQ expression | W8 | 1.02 * | Too small to pursue |
| Non-durable inserts, 1 caller | L10, L8 | 0.87–0.88 of the rate | Both sit at the disk's throughput limit. On the RAM disk "after" does 1.16–1.26 times the rate |
| Durable inserts on the pool, 16 to 1,000 callers | W8, W10 | 0.81–0.99 of the rate, `*` or `~` | Ranges overlap; not confirmed. No code that writes the log changed between the versions |

## Slower than 5.0.21

### 1. Single inserts and deletes, non-durable

Insert 1.1–2.5 times, delete 1.3–4.9 times, on every platform and size. Single updates are slower in some cells
(up to 1.69). The cause is getting the log to the disk, not processor time. Both versions write about the same log
(42 KB per insert, 43 KB per delete, 8 KB per update).

- **Windows: the checkpoint.** v6 syncs the whole log before it overwrites data, also without durable commits.
  A checkpoint after 2,000 inserts (84 MB) takes about 500–570 ms, in 5.0.21 66–88 ms. With checkpoint mode 1
  (`one_sync`, for diagnosis only) it takes 66–79 ms, and inserts are at 0.88–1.03 of 5.0.21.
- **CORRECTION (slice 11, `perf-s11.md`): the next point is wrong.** With equal syncs the hint makes no difference to the
  total (0.99–1.01). The comparison below also changed the number of syncs. The Linux limit is the disk's write rate.
- **Linux: early writeback.** After every 4 MB of log v6 asks Linux to start writing it out (`WritebackHint`,
  called from `ChecksummedWalStream.WriteFrame`). When the disk is at its limit, that call blocks the insert.
  L8 of run 51284745352: 188 µs per insert, 52 µs in 5.0.21, 41 µs with one sync and without the hint.
- **Control.** On a RAM disk v6 is faster: insert 0.81–0.82, delete 0.86–0.87, update 0.57–0.63.

5.0.21 leaves these bytes in the page cache of the operating system. Part of its lead is work it does not do.

### 2. Filtered count and projection on heavy documents

Count 1.29–1.62 times, projection 1.33–1.66 times; projection on medium documents 1.16–1.19 times on W8.
5.0.21 stops reading a document once it has the fields. v6 reads and checks the document to its end, on purpose
(comment in `BorrowedDocumentReader.Compact.cs`). With the same field stored last (`fields`, run 51281743261) the ratio
falls from 1.33–1.58 to 0.95–1.21 for the count and from 1.34–1.71 to 1.09–1.32 for the projection. The rest is
probably the check of each value (inference). "After" is already 2.2 to 3 times as fast as "before" here.

### 3. Index lookup with a literal value

`Query.EQ`, text, `BETWEEN` and `IN`: 1.02–1.12 in some cells, faster in others. Compilation takes almost all of the
time, see part 3.

### 4. Several callers that insert at once

On the RAM disk one caller is faster in v6 (1.19–1.30 times the rate), but with 16 collections and 16 threads v6 reaches
0.58 of 5.0.21 (17.6k against 30.3k/s on L8, 12.6k against 21.7k/s on L10). "Before" shows the same, so the slices did not cause it.

- Checkpoints explain little. With a tenfold checkpoint size v6 gains 7–10 % there and 5.0.21 does not change.
- v6 keeps 1.6 processors busy, 5.0.21 2.1. More of the work in v6 runs one caller at a time.
- Both versions write the log under one lock. In v6 the frame copy and checksum, the 4 MB file reservations and the
  writeback request also run inside it. The reservations would fit the 1 % of inserts that take 0.5–1 ms (one per 97 inserts).
  **This is code reading. I did not measure the parts of the lock separately, so the cause is not proven.**

### 5. Generated mapping against runtime mapping

`index_linq` is 1.05–1.19 times slower with generated mapping on small and medium documents, though still faster than
5.0.21. `GetGeneratedExpression` translates each lambda again, without the cache that runtime mapping uses. Slice 5 of the plan covers it.

## Part 3: why index lookups are slow

Confirmed. Microseconds per lookup, 5.0.21 / before / after:

| Spelling | L10 | L8 | W10 | W8 |
|---|--:|--:|--:|--:|
| `Query.EQ`, new value each time | 400 / 421 / 415 | 418 / 444 / 441 | 378 / 387 / 387 | 410 / 406 / 404 |
| Expression with a parameter | 24.6 / 14.2 / 11.5 | 33.0 / 18.6 / 13.2 | 16.6 / 9.82 / 7.56 | 24.4 / 14.0 / 11.2 |
| LINQ | 24.9 / 16.9 / 14.3 | 31.4 / 21.3 / 16.0 | 15.3 / 10.6 / 8.44 | 25.3 / 16.8 / 13.9 |
| `Query.EQ` built beforehand | 16.3 / 13.5 / 11.2 | 20.8 / 17.7 / 12.8 | 10.7 / 9.22 / 7.05 | 16.0 / 12.7 / 10.1 |
| **`Query.EQ` with deferral, emulated** | **17.7** | **21.3** | **11.0** | **18.3** |

Each new literal has a new source text, misses the expression cache and compiles two dynamic methods: one for the
constant and one for the comparison. An index lookup runs the constant once and the comparison never.

**Expected gain: 21 to 35 times (387–441 µs to about 11–21 µs).** This is an emulation in the harness, not the change itself.

**Smallest safe change**, in `CompileScalarWhenNeeded` (`BsonExpression.DeferredCompilation.cs`):

1. A constant returns its value from a closure. No compilation, no cache entry.
2. A comparison uses the `Lazy` that `AND`/`OR` already use and compiles on first execution. The `Lazy` captures the
   tree, the context and the source text, not the `BsonExpression`.

- `Source` and `Parameters` stay as they are. Parse errors still come at parse time. `Lazy` gives the thread safety. The cache limits
  stay, with fewer entries used. No new field, so `BindCore` copies nothing new.
- It also helps `Find(string)` and SQL text with literals. `IN` and `BETWEEN` still compile their value array, one method instead of two.
- Risks: compilation moves to the first execution, inside the read transaction. Scans that run the compiled comparison
  pay one more delegate call per document (not measured). `CompiledExpressionCount` falls, and tests may
  count it. Native AOT needs its own suite to confirm it.
- The `Lazy` must not keep the caller's parameter document alive. A cached `AND`/`OR` that never ran does that today.
- `Query.EQ` does not turn into parameters. Slices 4 and 5 do not touch these files.

## Part 4: throughput

Operations per second, medians of 5 rounds of 5 seconds, one process per cell. `threads`: a dedicated thread per caller.
`pool`: a work item per operation on the default thread pool, like a `Task.Run` loop that yields after every operation.
Refused = share of attempts that failed, lowest and highest platform. Latency is for "after".

### Existing numbers for durable writers

Small inserts from the gate, median (spread). Run 50708266227 measured `11d20d0f4`, run 50646094455 `c64609d02`.
Neither is before or after.

| Run | Platform | 1 thread | 4 threads | 8 threads |
|---|---|--:|--:|--:|
| 50708266227 | Linux net10.0 | 1,965 (98%) | 2,309 (283%) | 3,447 (243%) |
| | Linux net8.0 | 2,383 (11%) | 4,414 (13%) | 5,085 (9%) |
| | Windows net10.0 | 193 (47%) | 398 (21%) | 549 (67%) |
| | Windows net8.0 | 284 (211%) | 496 (122%) | 805 (27%) |
| 50646094455 | Linux net10.0 | 3,887 (23%) | 7,601 (24%) | 8,267 (15%) |
| | Linux net8.0 | 2,267 (3%) | 3,863 (7%) | 4,080 (10%) |
| | Windows net10.0 | 179 (5%) | 300 (77%) | 542 (279%) |
| | Windows net8.0 | 263 (233%) | 430 (134%) | 728 (41%) |

### Find by `_id`, data in cache (5.0.21 / before / after)

| workload | callers | L10 ops/s | L8 ops/s | W10 ops/s | W8 ops/s | after: median / p99 ms (L10; W10) | after: threads | after: refused |
|---|--:|--:|--:|--:|--:|--:|--:|--:|
| find_checkpointed | 1 threads | 43.7k / 60.4k / 93.3k | 55.6k / 79.0k / 116k | 62.9k / 87.0k / 124k | 35.2k / 48.5k / 78.5k | 0.01 / 0.03; 0.01 / 0.01 | 10 | 0 |
| find_checkpointed | 1 pool | 41.6k / 57.2k / 85.9k | 55.4k / 75.3k / 112k | 49.8k / 79.4k / 122k | 16.9k / 22.2k / 28.8k | 0.01 / 0.03; 0.01 / 0.01 | 15 | 0 |
| find_checkpointed | 16 threads | 95.8k / 131k / 184k | 112k / 153k / 253k | 128k / 184k / 285k | 75.7k / 107k / 153k | 0.02 / 0.23; 0.01 / 0.03 | 25 | 0 |
| find_checkpointed | 16 pool | 98.8k / 131k / 175k | 128k / 176k / 257k | 142k / 191k / 273k | 76.5k / 106k / 146k | 0.08 / 0.13; 0.05 / 0.29 | 15 | 0 |
| find_checkpointed | 256 threads | 63.3k / 108k / 149k | 43.9k / 89.9k / 174k | 83.9k / 117k / 217k | 57.9k / 83.2k / 123k | 0.02 / 11.2; 0.01 / 0.03 | 265 | 0%–7% |
| find_checkpointed | 256 pool | 99.1k / 130k / 172k | 129k / 178k / 267k | 148k / 196k / 293k | 76.5k / 106k / 146k | 1.4 / 2.3; 0.81 / 1.4 | 15 | 0 |
| find_checkpointed | 1000 threads | 12.7k / 77.2k / 113k | 4.6k / 47.4k / 105k | 39.5k / 72.6k / 139k | 27.0k / 52.2k / 66.1k | 0.02 / 32.3; 0.01 / 0.03 | 1009 | 1%–27% |
| find_checkpointed | 1000 pool | 97.2k / 130k / 171k | 125k / 168k / 254k | 140k / 190k / 284k | 76.2k / 106k / 144k | 5.7 / 7.6; 3.4 / 5.1 | 15 | 0 |
| find_with_log | 1 threads | 42.5k / 58.4k / 87.9k | 55.3k / 75.9k / 111k | 61.4k / 83.4k / 118k | 34.7k / 46.9k / 74.5k | 0.01 / 0.03; 0.01 / 0.01 | 10 | 0 |
| find_with_log | 1 pool | 41.1k / 55.7k / 82.5k | 56.8k / 76.7k / 112k | 49.0k / 83.3k / 116k | 16.6k / 21.9k / 26.9k | 0.01 / 0.03; 0.01 / 0.02 | 14 | 0 |
| find_with_log | 16 threads | 89.7k / 117k / 156k | 108k / 144k / 208k | 130k / 166k / 234k | 72.5k / 96.3k / 129k | 0.02 / 2.7; 0.01 / 0.82 | 25 | 0 |
| find_with_log | 16 pool | 92.6k / 115k / 152k | 118k / 161k / 222k | 151k / 183k / 244k | 74.2k / 95.2k / 127k | 0.10 / 0.15; 0.06 / 0.31 | 15 | 0 |
| find_with_log | 256 threads | 59.9k / 74.1k / 84.0k | 42.2k / 83.6k / 126k | 81.1k / 105k / 177k | 56.4k / 69.5k / 98.6k | 0.02 / 65.8; 0.01 / 11.1 | 265 | 5%–38% |
| find_with_log | 256 pool | 92.9k / 115k / 152k | 126k / 158k / 216k | 141k / 186k / 241k | 74.0k / 93.9k / 128k | 1.6 / 2.5; 0.99 / 1.6 | 17 | 0 |
| find_with_log | 1000 threads | 12.6k / 48.6k / 53.3k | 5.0k / 40.3k / 89.0k | 40.3k / 57.2k / 112k | 27.9k / 28.5k / 37.7k | 0.02 / 177; 0.01 / 89.6 | 1009 | 5%–50% |
| find_with_log | 1000 pool | 92.6k / 115k / 152k | 125k / 160k / 221k | 142k / 181k / 239k | 73.4k / 93.7k / 127k | 6.4 / 8.5; 4.1 / 5.8 | 15 | 0 |

### Does the lock in `WalIndexService` limit parallel reads?

Partly, and not mainly on these machines. Run 51284110855, "after", rate on one shared database as a share of the rate
with one database per thread:

| | L10 | L8 | W10 | W8 |
|---|--:|--:|--:|--:|
| 4 threads, right after a checkpoint | 1.00 | 0.96 | 0.87 | 0.96 |
| 4 threads, changes in the log | 0.94 | 0.91 | 0.78 | 0.91 |
| 16 threads, changes in the log | 0.97 | 0.95 | 0.76 | 0.91 |

- With changes in the log, sharing costs about 3–9 %, on W10 22–24 %. After a checkpoint it costs 0–4 %, on W10 13 % (4 threads).
- Separate databases also gain only 2.0–2.2 times from 1 to 4 threads. The machine is the main limit, probably 2 cores with two threads each (inference).
- The comparison covers everything that is shared: that lock, the transaction gate, and the pinning of snapshots, which takes the
  same lock for writing. It does not separate them.
- More cores could make the lock matter more. These numbers cannot show that.

### Single inserts, not durable (5.0.21 / before / after)

| workload | callers | L10 ops/s | L8 ops/s | W10 ops/s | W8 ops/s | after: median / p99 ms (L10; W10) | after: threads | after: refused |
|---|--:|--:|--:|--:|--:|--:|--:|--:|
| insert_1_collection | 1 threads | 19.8k / 6.5k / 5.7k | 18.7k / 6.5k / 5.7k | 4.9k / 2.4k / 2.4k | 5.9k / 3.3k / 3.6k | 0.03 / 0.49; 0.05 / 0.33 | 9 | 0 |
| insert_1_collection | 1 pool | 18.8k / 6.5k / 5.7k | 16.5k / 6.5k / 5.7k | 5.0k / 2.5k / 2.7k | 5.2k / 2.9k / 3.2k | 0.03 / 0.50; 0.06 / 0.36 | 13 | 0 |
| insert_1_collection | 16 threads | 15.2k / 5.3k / 5.0k | 13.8k / 5.3k / 5.0k | 6.6k / 1.4k / 1.5k | 5.1k / 2.0k / 2.1k | 1.3 / 28.4; 1.7 / 170 | 24 | 0 |
| insert_1_collection | 16 pool | 13.4k / 5.3k / 4.9k | 12.4k / 5.2k / 4.9k | 6.3k / 1.4k / 1.5k | 5.2k / 2.0k / 2.0k | 1.3 / 27.3; 1.7 / 141 | 20 | 0 |
| insert_1_collection | 256 threads | 4.2k / 2.4k / 2.2k | 5.0k / 663 / 909 | 4.8k / 634 / 589 | 3.8k / 750 / 852 | 36.6 / 134; 121 / 688 | 265 | 89%–98% |
| insert_1_collection | 256 pool | 10.2k / 3.4k / 3.2k | 9.5k / 3.4k / 3.2k | 3.7k / 775 / 894 | 4.1k / 1.3k / 1.3k | 86.3 / 121; 240 / 802 | 20 | 0 |
| insert_1_collection | 1000 threads | 3.7k / 1.1k / 1.2k | 4.0k / 282 / 337 | 3.1k / 483 / 477 | 2.7k / 408 / 420 | 91.0 / 434; 180 / 899 | 1009 | 98%–99% |
| insert_1_collection | 1000 pool | 10.7k / 3.7k / 3.5k | 10.1k / 3.7k / 3.5k | 5.5k / 1.3k / 1.3k | 4.3k / 1.7k / 1.8k | 330 / 369; 800 / 1682 | 20 | 0 |
| insert_16_collections | 1 threads | 19.5k / 6.5k / 5.7k | 18.4k / 6.5k / 5.7k | 4.5k / 2.2k / 1.9k | 6.1k / 3.2k / 3.4k | 0.03 / 0.49; 0.05 / 0.33 | 9 | 0 |
| insert_16_collections | 1 pool | 18.4k / 6.5k / 5.7k | 16.7k / 6.5k / 5.7k | 4.1k / 2.1k / 2.5k | 5.3k / 3.0k / 3.1k | 0.03 / 0.51; 0.06 / 0.35 | 13 | 0 |
| insert_16_collections | 16 threads | 18.8k / 5.7k / 5.4k | 18.9k / 5.7k / 5.3k | 9.6k / 1.7k / 1.7k | 9.7k / 2.4k / 2.4k | 0.73 / 36.6; 1.1 / 175 | 24 | 0 |
| insert_16_collections | 16 pool | 18.6k / 5.7k / 5.4k | 18.5k / 5.7k / 5.3k | 8.8k / 1.6k / 1.8k | 8.9k / 2.5k / 2.6k | 0.70 / 35.2; 1.1 / 162 | 22 | 0 |
| insert_16_collections | 256 threads | 11.3k / 4.6k / 4.3k | 13.8k / 3.3k / 3.6k | 8.3k / 1.4k / 1.5k | 6.8k / 1.3k / 1.4k | 15.7 / 104; 10.5 / 514 | 265 | 65%–93% |
| insert_16_collections | 256 pool | 16.7k / 5.1k / 4.8k | 16.6k / 5.1k / 4.8k | 7.6k / 1.4k / 1.4k | 8.1k / 2.3k / 2.3k | 48.3 / 89.2; 128 / 546 | 22 | 0 |
| insert_16_collections | 1000 threads | 9.8k / 1.7k / 1.5k | 4.6k / 459 / 535 | 5.5k / 554 / 720 | 4.6k / 519 / 584 | 57.6 / 543; 124 / 624 | 1009 | 98%–98% |
| insert_16_collections | 1000 pool | 13.9k / 4.4k / 4.1k | 14.0k / 4.3k / 4.1k | 7.0k / 1.2k / 1.5k | 7.6k / 2.1k / 2.1k | 277 / 368; 563 / 1302 | 24 | 0 |

At one caller the typical insert is faster in v6 (28 against 37 µs), but rare waits for the disk of up to hundreds of milliseconds
take most of the time. Causes: see "Slower than 5.0.21", 1 and 4.

### Single inserts, not durable, on a RAM disk (5.0.21 / before / after)

| workload | callers | L10 ops/s | L8 ops/s | after: median / p99 ms (L10) | after: threads | after: refused |
|---|--:|--:|--:|--:|--:|--:|
| insert_1_collection | 1 threads | 17.0k / 17.5k / 20.3k | 12.6k / 14.1k / 16.4k | 0.02 / 1.0 | 8 | 0 |
| insert_1_collection | 1 pool | 17.4k / 17.6k / 20.1k | 12.5k / 13.5k / 15.8k | 0.02 / 1.0 | 12 | 0 |
| insert_1_collection | 16 threads | 16.8k / 9.9k / 11.5k | 11.2k / 7.0k / 8.3k | 0.70 / 7.3 | 23 | 0 |
| insert_1_collection | 16 pool | 15.4k / 10.6k / 11.7k | 10.6k / 7.0k / 8.1k | 0.70 / 7.0 | 15 | 0 |
| insert_1_collection | 256 threads | 5.7k / 3.5k / 4.1k | 4.5k / 808 / 947 | 22.8 / 54.1 | 264 | 94%–98% |
| insert_1_collection | 256 pool | 10.8k / 7.6k / 8.0k | 8.2k / 5.5k / 6.1k | 31.4 / 41.8 | 15 | 0 |
| insert_1_collection | 1000 threads | 4.6k / 1.6k / 1.7k | 3.1k / 475 / 468 | 61.3 / 449 | 1008 | 97%–99% |
| insert_1_collection | 1000 pool | 12.1k / 8.2k / 8.9k | 8.7k / 6.0k / 6.6k | 115 / 130 | 16 | 0 |
| insert_16_collections | 1 threads | 16.7k / 17.0k / 20.2k | 12.0k / 14.0k / 16.1k | 0.02 / 1.0 | 8 | 0 |
| insert_16_collections | 1 pool | 16.0k / 16.3k / 19.4k | 11.6k / 13.4k / 15.4k | 0.02 / 1.0 | 12 | 0 |
| insert_16_collections | 16 threads | 31.1k / 16.1k / 15.3k | 21.7k / 12.1k / 12.0k | 0.45 / 7.2 | 23 | 0 |
| insert_16_collections | 16 pool | 32.2k / 16.8k / 16.3k | 21.8k / 12.4k / 12.5k | 0.41 / 6.7 | 14 | 0 |
| insert_16_collections | 256 threads | 10.9k / 6.9k / 7.5k | 11.0k / 2.3k / 2.5k | 12.5 / 48.2 | 264 | 86%–93% |
| insert_16_collections | 256 pool | 25.6k / 14.1k / 14.4k | 18.2k / 10.6k / 11.0k | 16.5 / 24.2 | 17 | 0 |
| insert_16_collections | 1000 threads | 9.1k / 2.7k / 2.8k | 3.5k / 874 / 821 | 43.0 / 473 | 1008 | 94%–97% |
| insert_16_collections | 1000 pool | 23.4k / 12.1k / 12.5k | 16.5k / 9.3k / 9.5k | 82.6 / 95.1 | 17 | 0 |

### Single inserts, durable (before / after)

| workload | callers | L10 ops/s | L8 ops/s | W10 ops/s | W8 ops/s | after: median / p99 ms (L10; W10) | after: threads | after: refused |
|---|--:|--:|--:|--:|--:|--:|--:|--:|
| insert_1_collection | 1 threads | 2.9k / 3.0k | 4.0k / 4.0k | 213 / 223 | 194 / 196 | 0.29 / 0.86; 3.9 / 13.1 | 15 | 0 |
| insert_1_collection | 1 pool | 2.8k / 2.9k | 4.0k / 4.0k | 216 / 217 | 184 / 183 | 0.30 / 0.83; 4.0 / 12.8 | 15 | 0 |
| insert_1_collection | 16 threads | 4.4k / 4.5k | 4.2k / 4.4k | 716 / 701 | 692 / 694 | 2.7 / 12.4; 15.5 / 143 | 31 | 0 |
| insert_1_collection | 16 pool | 4.2k / 4.3k | 3.9k / 4.1k | 509 / 412 | 426 / 371 | 2.7 / 11.1; 31.5 / 106 | 20 | 0 |
| insert_1_collection | 256 threads | 1.7k / 1.6k | 449 / 545 | 407 / 416 | 550 / 588 | 60.5 / 159; 188 / 674 | 273 | 93%–99% |
| insert_1_collection | 256 pool | 2.9k / 3.0k | 2.9k / 2.8k | 429 / 375 | 390 / 386 | 84.5 / 110; 647 / 919 | 34 | 0 |
| insert_1_collection | 1000 threads | 762 / 817 | 175 / 308 | 260 / 280 | 344 / 333 | 147 / 435; 329 / 895 | 1018 | 99%–99% |
| insert_1_collection | 1000 pool | 3.2k / 3.3k | 3.3k / 3.1k | 526 / 488 | 451 / 399 | 318 / 344; 1963 / 2778 | 34 | 0 |
| insert_16_collections | 1 threads | 2.9k / 3.0k | 4.0k / 4.0k | 218 / 221 | 193 / 190 | 0.29 / 0.80; 3.9 / 13.3 | 14 | 0 |
| insert_16_collections | 1 pool | 2.7k / 2.8k | 4.0k / 4.0k | 218 / 222 | 192 / 197 | 0.31 / 0.91; 3.9 / 13.0 | 14 | 0 |
| insert_16_collections | 16 threads | 5.2k / 5.3k | 4.9k / 4.9k | 829 / 832 | 759 / 759 | 1.9 / 11.6; 14.1 / 91.7 | 31 | 0 |
| insert_16_collections | 16 pool | 4.9k / 5.0k | 4.6k / 4.6k | 520 / 497 | 442 / 427 | 2.4 / 10.6; 29.7 / 85.5 | 29 | 0 |
| insert_16_collections | 256 threads | 2.7k / 3.0k | 1.1k / 1.1k | 768 / 760 | 843 / 881 | 28.6 / 108; 88.4 / 526 | 279 | 92%–98% |
| insert_16_collections | 256 pool | 4.5k / 4.5k | 4.4k / 4.2k | 526 / 497 | 488 / 475 | 56.5 / 80.7; 494 / 599 | 19 | 0 |
| insert_16_collections | 1000 threads | 1.1k / 1.2k | 287 / 302 | 383 / 348 | 430 / 444 | 102 / 408; 257 / 617 | 1027 | 98%–99% |
| insert_16_collections | 1000 pool | 4.0k / 4.0k | 3.9k / 3.7k | 520 / 497 | 506 / 445 | 259 / 309; 1946 / 2107 | 19 | 0 |

Before and after are level on Linux. Group commit gives 1.1–1.8 times the rate from 1 to 16 threads on Linux and 3.1–4.0 times on Windows.

### Limits

- **More than 100 open transactions are refused**, in 5.0.21 and in v6 (`MAX_OPEN_TRANSACTIONS`). With 256 or 1,000
  dedicated threads most insert attempts fail with `Maximum number of transactions reached`, and some callers never succeed.
  Those rates mostly show retries. No lock timeout occurred. The pool never exceeds the limit, since few threads run at once.
- Highest thread count: 1,027 with dedicated threads, 34 with the pool.
- Runners have 4 processors. Do not extrapolate to large machines.
- Flush of 8 KB, median: Linux 0.12–0.52 ms, Windows 2.2–4.4 ms, RAM disk 2–6 µs. This decides the durable numbers.
- Hosted disks differ between jobs, and Linux disks hit a throughput or operation limit (several cells repeat the same rate). Compare within a
  job, not between jobs.
- Hosted machines are shared. Small differences on Windows writes are not reliable.

## Options, none built

1. Defer the compilation (part 3). Largest gain for the smallest change.
2. Send the early writeback request only with durable commits. Removes the blocking on Linux; checkpoints then write more at once.
3. Reconsider the log sync at checkpoints without durable commits (`docs/checkpoint-modes.md`), or a larger default
   checkpoint size. The first trades safety after a power failure for speed. That is the owner's decision.
4. Stop reading a document early in filters and projections. This gives up the check of the full document. Also the owner's decision.
5. Measure the parts of the commit lock before changing anything for concurrent writers.

## Decisions I made

- Separate workflow without thresholds; a wrong result or a stopped process still turns the job red.
- Loop sizes, 10 rounds, 5 rounds of 5 seconds for throughput; the meaning of `pool` above.
- A caller waits 1 ms after a failed operation, so refused callers do not only spin.
- Extra sets for diagnosis: `commit`, `fields`, `scaling`, `writers`, and the RAM disk.
- Measurements on the fork.

## Checks

- Smoke run of every scenario on net8.0 and net10.0 with both libraries: passed. This is a functional check, not a measurement.
- `.github/scripts` tests: 248 passed. Coverage, fault-point, contract and reachability guards and the C# size check against
  `dd57fadd9`: passed.
- No benchmark ran on the workstation.
