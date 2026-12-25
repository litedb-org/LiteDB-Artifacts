# Integration of the performance slices (step 1: slices 1, 2, 3; step 2: slices 4, 5; step 3: slices 7, 10, 6 and the speed harness)

- **Branch:** `v6/perf-sourcegen` on litedb-org/LiteDB, head `80d1dc0d610ac2b00e2db2e29d1671457d895cf8` (step 3; the commit table is there). Step 1 ended at `dd57fadd9`, step 2 at `15a85b0f4`; everything outside the two later sections is about step 1. First pushed as `6e4acc71a` (fast-forward from `ed0799232`), then replaced once with a lease after the review. See "Second push".
- **Base check:** `v6/phase6-aot` was still at `508928a7a` before I started and again right before the push. The target is based on it.
- **Evidence:** `/tmp/litedb-proto/phases/perf-integration-evidence/`.
- **New public API:** none (none in any of the three slices).

| Commit | Slice | Compared with the slice branch |
|---|---|---|
| `f62358569` | 1 | the original commit, unchanged |
| `4a5b8c04f` (first push: `8a6340cdf`) | 2 (`0fc4d7c98`) | merged without a conflict; review points added |
| `dd57fadd9` (first push: `6e4acc71a`) | 3 (`0c64936cb`) | adapted to slice 2, see conflict 1; test fixes added |
| `72cb33339` | 4 (`5abf878b9`) | ledger merged; one test limit lowered |
| `15a85b0f4` | 5 (`ff0582261`) | same patch |

The sections up to "Comparison with `ed0799232`" were measured on the first push, unless they say otherwise.

Author, commit messages and trailers are the slices' own.

## Conflicts and how I resolved them

1. **`SchemaCatalog.Select` has a new signature** (known; a compile error, not a git conflict). Resolved inside slice 3's commit:
   - `Snapshot.CompactPrecheck.cs` now passes `KeyValuePair` elements and a count.
   - The test helper `ShapeHash` in `CompactPrecheck_Tests.cs` does the same. No assertion or limit changed.
2. **`DataService.cs`, slices 1 and 2** (known). No overlap: slice 1 edits `Read` and `TryRead`, slice 2 edits `Insert`, `Update` and the helpers next to `ReadDocument`. I read the merged file; both parts are complete.
3. **`ObjectId.cs`, slices 1 and 2** (known). Slice 2 still edits it, but only makes `WriteBytes` internal. Slice 1 edits `CompareTo`. No overlap.

## Conflicts that git did not show

1. **The same rule written twice.** Slice 2's encoder has `CopyElements` (`_id` first, then dictionary order). Slice 3's precheck had its own loop for the same order. The precheck is only correct while it reports exactly the names the encoder would use.
   - **My decision:** the precheck now calls the encoder's `CopyElements`, which I made `internal`. The two can no longer drift apart.
   - Slice 3's `BufferWriter.WriteElements` has the same order too. It writes directly and has no array to share, so I left it.
2. **Slice 2's new signature would have cost part of slice 3's saving.** A `KeyValuePair` array is twice as large as the old name array.
   - **My decision:** the precheck rents the array from the pool, as the encoder does, and returns it cleared, also after an exception.
   - Bytes for an attempt that cannot succeed (test build; same on net8.0 and net10.0 unless noted):

     | Version | Bytes |
     |---|--:|
     | slices 1 and 2, no precheck (net8.0) | 992 |
     | precheck with a plain array (net8.0) | 240 |
     | **as integrated** | **152** |
     | slice 3 alone (its log) | 248 |
3. **Allocation limits that assume old code around them.** I removed one slice at a time and ran the allocation tests of all three. Each time exactly the tests of the removed slice failed, on net8.0 and net10.0, so no slice hides or undoes another's saving:

   | Removed | Failing tests |
   |---|--:|
   | slice 1 | 23, all from slice 1 |
   | slice 2 | 10, all from slice 2 |
   | slice 3 | 6, all from slice 3 |
4. **Moved checks.** Slice 2 reads blocks through `DataService.TryRead`, which slice 1 changed. Slice 1 raises the same exceptions at the same points, and slice 2 turns them into the same "corrupt document" error. The damaged-file comparison below covers both together.
5. **Coverage ledger.** Slice 2's entry still matches the only changed assertion. The checker prints its known warning that the entry matches no finding. Slice 2's log explains it; it is not a failure.

## Does the size rule still match the encoder?
Yes.
- **By reading:** the encoder writes 4 + 1 + 1 + 4 + 4 + 8 = 22 bytes, the presence bits, and per field one type byte and the value. It has no text or binary terminator and no Guid length. The acceptance rule is still "more than 8 bytes smaller". Scalar documents without a schema are still always refused.
- **By test:** `CompactPrecheck_Tests` encodes every candidate with slice 2's encoder and passes.
- **By breaking it** (net10.0, five single changes, all caught):

  | Change | Failing tests |
  |---|---|
  | bound one byte too strict | 4 in `CompactPrecheck_Tests` |
  | Guid extra 4 instead of 5 | 4 in `CompactPrecheck_Tests` |
  | wrong shape reported | 5 in `CompactPrecheck_Tests` |
  | encoder header one byte longer | 3 in `CompactEncoderParity_Tests` |
  | `_id` not first in `CopyElements` | 2 in `CompactEncoderParity_Tests` |
- **Against the base:** 6 seeded workloads of storage decisions, about 41,500 lines per framework. Decision, length, full payload hash, sampling state and shape table are identical to `ed0799232` on net8.0 and net10.0.

## Builds and tests per commit

- **Release build of the solution:** 0 errors on every commit. The set of 307 distinct warnings is identical to `ed0799232` for all three.
- **Production library** (`TestingEnabled=false`, all three frameworks): 0 errors, same warnings as `ed0799232`, no trim or AOT warnings.

| Commit | Focused tests, each on net8.0 and net10.0 | Result |
|---|---|---|
| 1 | slice 1's classes: 111; index, CRUD and query selections: 1,748 | all passed |
| 2 | classes of slices 1 and 2: 627; the same selections: 1,748 | all passed |
| 3 | all three slices plus index, CRUD, query, vector, values, disk, rebuild, encryption, upgrade: 3,858 distinct tests | all passed, 3 skipped by the tests' own attributes |

No session reached the 300 s limit. Tests with "Shared" in their name were left to hosted CI, except those that the slice-2 and slice-3 filters select.

- **Guards** against `508928a7a` and against each commit's parent: coverage, fault points, reachability, contracts and file size pass for all three commits. The regression-proof and net-proof ledgers were validated as well.
- **Native AOT, linux-x64:** all 21 new or changed test classes, 305 of 305 passed on net8.0 and on net10.0.
  - `dotnet publish` first ended with an error in two harness projects that are built beside the tests: `The target "GetVersion" does not exist`. It hit a different project each time, and the same command succeeded when repeated. The results above are from binaries of successful publishes. The IL warnings are in test code and `System.Configuration`, none in the library.

## Comparison with `ed0799232`
I reused the authors' and reviewers' programs. Two adaptations in the trace test: the payload is now a buffer object, and random Guids are seeded so that whole payloads can be compared.

| What | Amount | Result |
|---|---|---|
| Key order | 4,560,000 pairs, on each of 3 library builds | identical |
| Index operations on damaged pages | 4,000 indexes, 16,000 operations, 3 builds | identical, including page bytes and messages |
| Nodes at the end of the buffer | 3 builds | identical |
| Random engine workloads (3 storage modes, 8 collations, encrypted files) | 20 runs, 3 builds | all results and errors identical; in the 17 unencrypted files only the header page differs |
| Codec | 20,000 documents, 120,000 reads, 3 builds | identical |
| Queries | 11,200 per build | identical |
| Queries on damaged files | 6,000 on 500 files, 3 builds | same rows, values, exception types and codes; 71 messages differ, as in slice 2 alone |
| Paused queries during writes | 108 per build | identical |
| Index keys of generated expressions, insert and update | net8.0, net10.0 | identical, including node levels |
| Id sequences | 5,600 steps, net8.0, net10.0 | identical |
| Stored files, two workloads, 3 storage modes | net8.0, net10.0 | same length; only checksum, creation time and WAL salt differ, as between two base runs |
| Rented buffers | 400 writes, 42 failed | no document text left in the pool |

"3 builds" means the .NET 8, .NET 10 and .NET Standard 2.0 libraries.

**A first file comparison was invalid and I discarded it.** Index node heights come from one seeded generator per process, so a file depends on which tests ran before it. Two runs of the base differed from each other as well. The table shows the repeat with one test per process.

## Second push: `dd57fadd9`
Review: `r-perf-integration.md`. The only change in the library is one message text.

| Point | Change | Commit |
|---|---|---|
| x86 test failure | `A_started_sequence_allocates_only_the_id` measures the same updates on a plain dictionary and subtracts them. Limits unchanged. | slice 3 |
| Pooled arrays | One test for the encoder, one for the precheck: the array comes back, and it is cleared. | slices 2 and 3 |
| Decimal message | "Invalid decimal flags." for both formats. | slice 2 |
| Schema number | A query can reach the wrong state: one reader serves all rows of a scan. New test with a damaged header after intact rows. | slice 2 |

- **Cause of the x86 failure:** on 32-bit, `ConcurrentDictionary<string,long>` replaces its node on every update, because a `long` cannot be written atomically there. 5,600 bytes for 200 updates is 28 per update. This is reasoned, not run locally; I have no x86 runtime.
- **The test still finds the old code:** on `ed0799232` it measures 33,600 bytes against the limit of 3,200 (x64, net8.0 and net10.0).
- **Breaks, all caught by exactly the matching test, net8.0 and net10.0:** precheck array not cleared, precheck array not returned, encoder array not cleared, encoder array not returned, schema number not reset.
- **Builds:** 0 errors for both commits.
- **Tests, each on net8.0 and net10.0, all passed:** new classes 271 (slice 2) and 308 (slice 3); compact storage without Shared 417 and 429.
- **Guards:** pass for both commits against `508928a7a` and against their parent.
- **Native AOT linux-x64:** 308 of 308 on net8.0 and net10.0. The net10.0 publish returned 1 with `MSB4057: The target "GetVersion" does not exist`, in `LiteDB.Tests.HandleHarness`, the known build-order error. It did so in three parallel builds in a row, and net8.0 in two of three. A serial publish (`-m:1`) of net10.0 returned 0 and passes 308 of 308 as well, which fits a build-order race. No other error was logged.

## Hosted runs

| Run | Head | Result |
|---|---|---|
| Full CI `51258419708` | `6e4acc71a` | failed: 127 passed, 6 skipped, 7 failed. Six are the x86 jobs, each with only the test above. The seventh, "Safety evidence", fails because it requires those six to pass; it lists nothing else |
| Full CI `51274422607` | `dd57fadd9` | **green at the first attempt:** 134 passed, 6 skipped (optional jobs), 0 failed. All six x86 jobs pass. `Issue2814_Tests` did not fail in any job |
| Fuzz smoke `51258423526` | `6e4acc71a` | passed (18 jobs, 3 skipped) |
| Allocation report `51258427686` (JKamsker/LiteDB) | `6e4acc71a` | passed |
| Speed comparison `51258432050` | `6e4acc71a` | passed, report-only |

A dispatched CI run compares the safety checks with the previous commit only, so it covers slice 3. The local guard runs cover the whole branch.

## Speed
Full tables with milliseconds for 5.0.21, before and after: `perf-integration-evidence/speed/tables.md`.

- **Setup:** v6 with `DurableCommits=false`; before is `508928a7a`; all three versions in the same job; 6 rounds, 10 on macOS. Ratios are medians. The brackets are the most extreme quotients that single rounds allow, not confidence intervals. `~` means that they include 1, so the difference is within the noise.

After / before:

| Scenario | Linux net10.0 | Linux net8.0 | Windows net10.0 | Windows net8.0 | macOS net10.0 | macOS net8.0 |
|---|---|---|---|---|---|---|
| single_insert_5k_tx | 0.87 [0.84-0.89] | 0.86 [0.75-0.98] | 0.98 [0.87-1.03] ~ | 0.95 [0.89-2.98] ~ | 1.07 [0.59-1.72] ~ | 1.01 [0.49-1.81] ~ |
| bulk_insert_100k | 0.47 [0.46-0.49] | 0.45 [0.40-0.50] | 0.70 [0.64-0.78] | 0.57 [0.55-0.65] | 0.45 [0.33-0.62] | 0.46 [0.32-0.69] |
| full_scan_3x100k | 0.93 [0.91-0.99] | 0.86 [0.81-0.93] | 0.97 [0.84-1.11] ~ | 0.93 [0.93-1.08] ~ | 0.93 [0.68-1.37] ~ | 0.99 [0.55-1.51] ~ |
| selective_scan_3x100k | 0.84 [0.79-0.88] | 0.81 [0.77-0.88] | 0.95 [0.83-1.01] ~ | 0.88 [0.83-0.89] | 0.84 [0.63-1.50] ~ | 0.96 [0.61-1.49] ~ |
| count_scan_3x100k | 0.82 [0.78-0.84] | 0.79 [0.75-0.87] | 0.92 [0.80-1.00] ~ | 0.87 [0.84-0.91] | 1.01 [0.70-1.45] ~ | 0.93 [0.70-1.49] ~ |
| aggregate_scan_3x100k | 0.89 [0.87-0.93] | 0.87 [0.83-0.95] | 0.91 [0.85-0.98] | 0.90 [0.87-0.96] | 0.94 [0.69-1.29] ~ | 1.12 [0.67-1.88] ~ |
| update_10k_one_tx | 0.45 [0.44-0.46] | 0.35 [0.32-0.41] | 0.44 [0.43-0.49] | 0.40 [0.36-0.53] | 0.43 [0.22-0.83] | 0.41 [0.26-0.98] |
| delete_10k_one_tx | 0.50 [0.48-0.52] | 0.38 [0.34-0.50] | 0.50 [0.48-0.53] | 0.43 [0.41-0.48] | 0.53 [0.17-0.89] | 0.52 [0.30-1.14] ~ |
| indexed_point_10k | 0.98 [0.97-0.99] | 0.99 [0.94-1.03] ~ | 1.00 [0.95-1.05] ~ | 0.98 [0.97-1.00] ~ | 1.05 [0.53-1.88] ~ | 1.06 [0.55-1.54] ~ |

After / 5.0.21:

| Scenario | Linux net10.0 | Linux net8.0 | Windows net10.0 | Windows net8.0 | macOS net10.0 | macOS net8.0 |
|---|---|---|---|---|---|---|
| single_insert_5k_tx | 1.16 [1.12-1.22] | 1.14 [0.92-1.33] ~ | 2.42 [2.19-2.62] | 1.73 [0.96-5.43] ~ | 1.28 [0.61-1.89] ~ | 1.43 [0.83-2.21] ~ |
| bulk_insert_100k | 0.49 [0.47-0.51] | 0.47 [0.44-0.55] | 0.81 [0.63-0.88] | 0.62 [0.52-0.73] | 0.44 [0.31-0.66] | 0.50 [0.35-0.84] |
| full_scan_3x100k | 0.93 [0.90-0.96] | 0.89 [0.82-0.97] | 0.98 [0.88-1.12] ~ | 0.97 [0.91-1.13] ~ | 0.77 [0.56-1.32] ~ | 0.96 [0.63-1.41] ~ |
| selective_scan_3x100k | 0.47 [0.46-0.50] | 0.58 [0.53-0.66] | 0.64 [0.51-0.71] | 0.58 [0.53-0.59] | 0.44 [0.33-0.92] | 0.53 [0.32-0.79] |
| count_scan_3x100k | 0.39 [0.37-0.39] | 0.50 [0.46-0.55] | 0.47 [0.39-0.52] | 0.48 [0.46-0.50] | 0.45 [0.32-0.71] | 0.48 [0.28-0.75] |
| aggregate_scan_3x100k | 1.07 [1.04-1.12] | 1.13 [1.05-1.26] | 1.14 [0.91-1.25] ~ | 1.24 [1.18-1.34] | 1.08 [0.82-1.49] ~ | 1.26 [0.74-2.11] ~ |
| update_10k_one_tx | 0.41 [0.39-0.42] | 0.33 [0.31-0.38] | 0.42 [0.39-0.46] | 0.39 [0.35-0.51] | 0.35 [0.26-0.69] | 0.36 [0.22-0.84] |
| delete_10k_one_tx | 0.21 [0.19-0.22] | 0.16 [0.15-0.21] | 0.24 [0.21-0.26] | 0.21 [0.19-0.24] | 0.19 [0.14-0.35] | 0.20 [0.12-0.47] |
| indexed_point_10k | 1.00 [0.98-1.01] ~ | 0.92 [0.86-0.97] | 1.03 [0.91-1.09] ~ | 0.95 [0.85-0.97] | 0.93 [0.53-1.47] ~ | 1.00 [0.44-1.43] ~ |

- **Slower than before:** nothing beyond the noise.
- **Slower than 5.0.21 beyond the noise:** single inserts (Linux net10.0, Windows net10.0) and the aggregate scan (Linux on both frameworks, Windows net8.0). Both were already slower before the slices.
- **Not covered:**
  - Compact documents. The one document type has the fields `_id`, `Key`, `Value` and `Payload` (96 characters). By the size rule it saves 23 bytes and needs more than 26, so it stays BSON; the files are equally large for all three versions. Slice 2's reading and writing of compact documents is therefore not measured at all.
  - Medium and heavy documents, with or without filters, sorting or projection.
  - Find by `_id`, upsert, SQL lookups, encryption, Shared mode, concurrent access.

## Allocated bytes
Baseline `ed0799232`, `DurableCommits=false`, net8.0 and net10.0.

- 148 rows per framework (scenario, document size, API). **None went up.** The median is 0.36 of the baseline, the range 0.02 to 0.86.
- **Against 5.0.21:** 97 of 98 rows allocate less, with a median of 0.30. The exception is an empty transaction: 913 instead of 816 bytes.

**Combined result against the sum of the single slices** (net8.0, `BsonDocument` API; all rows in `allocation/alloc-sum.txt`):

| Scenario | Before | Sum predicts | Measured |
|---|--:|--:|--:|
| small, insert single | 30,904 | 8,937 | 9,873 |
| small, insert 1,000 | 19,346,400 | 654,296 | 714,200 |
| medium, insert single | 34,634 | 13,853 | 13,854 |
| heavy, insert 1,000 | 28,370,904 | 1,102,352 | 1,102,368 |
| small, find by `_id` | 31,209 | 10,342 | 10,341 |
| medium, filter 1 % of 10,000 | 37,221,886 | -796,238 | 1,975,218 |
| medium, count with filter | 43,301,798 | -983,606 | 1,816,122 |
| medium, sort, top 10 | 38,717,310 | 1,057,666 | 3,857,402 |
| medium, read all 10,000 | 34,102,644 | 17,267,932 | 17,267,940 |
| heavy, read all 10,000 | 108,997,340 | 60,466,332 | 57,426,340 |

- **Most rows match the sum closely**, so the slices do not undo each other.
- **Filters, counts and sorting over medium and heavy documents** save less than the sum, by about 280 bytes per document. The sum is even negative, so slices 1 and 2 must remove some of the same allocations.
- **Small writes** save 936 bytes per write less than the sum (60 per document in bulk). Slice 2 makes the failed compact attempt cheaper and slice 3 avoids it, so part of the saving is the same.
- **Reading all heavy documents** saves about 300 bytes per document more than the sum. I did not look for the cause.

## Step 2: slices 4 and 5
Pushed `dd57fadd9..15a85b0f4` as a fast-forward after Full CI `51274422607` had finished green. **No hosted Full CI has run on this head yet**, on instruction. Evidence: `perf-integration-evidence/slices-4-5/`.

**Conflict in git:** only `coverage-ledger.json`. Both entries are kept.

**Conflict that git did not show: one allocation limit no longer detected the old code.**
- `Opening_a_query_adds_no_wrappers_around_its_rows` had the limit 2,320, between 2,464 and 2,168 bytes. Slices 1-3 already save 256 bytes there (without slice 1 the test fails again), so it now measures 2,208 without slice 4 and 1,912 with it. The old code would have passed.
- **My decision:** limit lowered to 2,060, comment updated, in slice 4's commit. It is the only change to either slice besides the ledger.

**Checked, no change needed:**
- Slice 2's decoder keeps the field set it is given, and slice 4 now gives it the shared one. The decoder only calls `Contains`. It must never write to that set.
- Slice 4's index choice uses `Count` and `CopyTo` on slice 3's index collection; the order is the same.

**Removing one slice from the combined head** (net8.0 and net10.0; allocation tests, for 4 and 5 all changed classes):

| Without | Failing tests |
|---|---|
| 1 | its 23, plus the query-opening case above |
| 2 | its 10 |
| 3 | its 6 |
| 4 | its 8 allocation cases (7 before the limit was lowered) and its field inventory test |
| 5 | 28, all in its three test classes: 5 allocation cases; most others only because the cache counters are missing without it |

**Builds, tests, guards.** The full set ran on `a6e00d286` and `ac474b74c`. The pushed commits differ from them only in the limit and its comment; on them I repeated the Release build, all allocation tests and the guards.

| Check | Slice 4 | Slice 5 |
|---|---|---|
| Release build | 0 errors, no new warnings | 0 errors, no new warnings; library alone: 0 IL warnings |
| Classes of slices 1-3, per framework | 308 passed | 308 passed |
| New and changed classes, per framework | 52 passed | 92 passed |
| LINQ, expression, generated, cursor selection, per framework | 596 passed | 636 passed |
| Broad selections of step 1 | passed, 3 skipped by their own attributes | same |
| Allocation tests on the pushed commit, per framework | 275 passed | 299 passed |
| Guards against `508928a7a` and the parent | pass | pass |

- `LiteDB.AotTests`: 96 passed (net8.0; the project has no net10.0 target).
- **Native AOT linux-x64**, all changed classes of slices 1-5, on `ac474b74c`: 388 of 400 pass on net8.0 and net10.0. The 12 others are the `LinqCacheUnloading_Tests` cases, which load an assembly from a file and are listed in `known-aot-differences.tsv`. Both publishes returned 1 with only the known `GetVersion` error (MSB4057), this time also with `-m:1`. So a serial build does not avoid it reliably, as I suggested in step 1.

**Comparison with `ed0799232`:** no difference in results, errors or plans.
- 120,000 random queries with plans (15,041 of them errors), 60,000 over compact storage, cursor release traces, the field set program: net8.0 and net10.0.
- LINQ cache against direct translation: 300,000 calls per framework, 0 differences.
- The programs of step 1 (keys, damaged pages, codec, damaged files, paused queries, random engine runs): same result as in step 1, including the 71 changed messages.

**The change made after the review of slice 5 (plugin assemblies).** It works for ordinary plugin queries: they are not cached and the assembly unloads. Three limits, none of them blocking, nothing changed:
1. `Token.IsCollectible` checks a member's `DeclaringType` but not its `ReflectedType`. A hand-built tree with a static member looked up through a plugin's derived type is cached and keeps the plugin loaded. `|| Member?.ReflectedType?.IsCollectible == true` in `LinqQueryShape.cs` fixes it on net10.0; on net8.0 .NET itself keeps the assembly. I recommend this for slice 5's author.
2. The entity map of a runtime mapper can still hold a plugin type. This is older than the slice.
3. An application that runs entirely inside an unloadable context gets no LINQ caching, although it would be harmless there. It is as slow as before, not wrong.

**For the harness commit `b94eadfb6`:** its README does not name `WritebackHint` as the cause. Its `commit` row says that the differences between `one_sync` and `one_sync_lazy` "are the cost of getting the log to the disk". Slice 11 found no effect of the hint at equal syncs, so reword that sentence when the commit is taken.

## Step 3: slices 7, 10, 6 and the speed harness
Pushed `15a85b0f4` -> `5364fe718` with a lease (history rewritten from slice 1 on), then `80d1dc0d6` with a lease after the first Full CI. The two differ only in two test files. `5364fe718` was also pushed as a fast-forward to `v6/perf-sourcegen` on the fork, because the report workflows there need it; the fork stays there. `v6/phase6-aot` was still `508928a7a`. Evidence: `perf-integration-evidence/step3/`.

| Commit | Content | Compared with its source |
|---|---|---|
| `4cb07b5a3` | slice 1 | test fix for Debug builds |
| `8964be72e` | slice 2 | same patch |
| `2bbd8d6d1` | slice 3 | same patch |
| `170ae984c` | slice 4 | one test left out of Debug builds |
| `ffb9af977` | slice 5 | `ReflectedType` check and its tests; two allocation tests fixed, see "Hosted runs" |
| `89bc42cf5` | slice 7 (`e04bce2db`) | one limit of slice 4 lowered |
| `760c2b7ae` | slice 10 (`7ac7b7df3`) | ledger and field list merged |
| `ad2506dd9` | slice 6 (`65313afa2`) | same patch, except three allocation tests, see "Hosted runs" |
| `a66c6f2cb` | `IEquatable<PageAddress>` | mine |
| `80d1dc0d6` | speed harness (`b94eadfb6`) | see below |

**Conflicts in git:** only slice 10: `coverage-ledger.json` (both entries kept) and the field list in `ExpressionCacheControl_Tests` (`_function` and `_sharedFields` both listed).

**Conflicts git did not show:**
- **Allocation limit.** Slice 7 lowers the cost of every transaction, so `Opening_a_query_adds_no_wrappers_around_its_rows` measured 1,760 bytes without slice 4 and passed its limit of 2,060. Now 1,610, in slice 7's commit (1,464 with slice 4).
- **Shared index expressions (7), deferred comparisons (10), LINQ cache (5):** read, no problem found. A shared index expression is only read and run; it is bound under a lock, and a deferred comparison is published in one step.
- **Rows (6) with slice 4's opening, slice 7's snapshots and slice 10's rebuilt predicates:** a new random comparison (`pr-gen/`) runs generated collections, runtime mapping and `BsonDocument` over the same file with filters, indexes, sorting, `ForUpdate` and three storage modes: 30,000 queries, 180,613 rows, 0 differences on net8.0 and net10.0.

**Changes that are mine:**
- **`Token.IsCollectible`** also checks `ReflectedType`. The new case loads `Encoding.UTF8` through a plugin's derived type. Without the check 2 tests fail on net8.0 and 4 on net10.0. .NET 8 itself keeps the plugin's assembly, so the unloading case runs on net10.0 only; `known-aot-differences.tsv` has the new rows.
- **`PageAddress` implements `IEquatable<PageAddress>`** (internal type). It was still missing, and 200 set lookups and 300 comparisons allocated 7,200 bytes; now 0. I expect little effect on whole operations.
- **Harness:** `one_sync` note reworded as in `perf-s11.md`; `find_emulated_deferral` and its reflection on `_funcScalar` and `_right` removed; new scenario `filter_all`, a generated filter that every row passes, which is the worst case for slice 6's second read. The remaining reflection (`EarlyWriteback`, `ParseOnly`) works against 5.0.21, `508928a7a` and the head.

**Debug builds (question from the #3200 author).** The guess was right.
- `IndexKeyOrder_Tests` failed only in Debug, 14 cases: they store keys of 1,022 and 1,023 bytes on purpose, and `WriteIndexKey` has a Debug check for the engine's limit of 1,023 bytes including the header. Fixed in the test, in slice 1's commit. All 28 pass in Debug and Release.
- `Opening_a_query...` measures 2,360 bytes in Debug, because Debug writes the text of every query to the log. It is now under `#if !DEBUG`, with the reason, in slice 4's commit. I first used `Skip`; the coverage check wants a ledger entry for that.
- All other changed classes pass in Debug.

**Removing one slice from the combined head** (allocation tests, same result on net8.0 and net10.0):

| Without | Failing allocation tests |
|---|---|
| 1 | its 21, and 6 of slice 6 |
| 2 (and 6, which needs it) | its 10 |
| 3 | its 6, and 1 of slice 7 |
| 4 | its 7 (8 with the lowered limit) |
| 5 | 15 in its class, most because the counters are missing |
| 7 | its 7 |
| 10 | its 4 |
| 6 | its 9 |
| `PageAddress` | its 1 |

**Tests and checks**

| Check | Result |
|---|---|
| Release build of slices 5, 7, 10, 6, `PageAddress`, harness | 0 errors, the same 109 warnings by file and code each |
| Changed classes, per commit, net8.0 / net10.0 | 5: 402 / 404, 7: 445 / 447, 10: 550 / 552, head: 730 / 732 passed |
| Broad, LINQ and transaction groups for 7, 10 and the head, both frameworks | passed; two of my groups hit the 300 s session limit without a failure and were split and repeated |
| Shared-mode selections on the head (not asked for) | incomplete: 389 to 403 and 168 cases passed and none failed, but the sessions hit the 300 s limit. Full CI runs these tests completely, and passed them on x64 with the same library |
| Native AOT, all changed classes | 716 pass on each framework; 14 / 16 fail, all `LinqCacheUnloading_Tests`, listed in `known-aot-differences.tsv` |
| Generator end to end, regular, trimmed, Native AOT, whole library | identical transcripts, no diagnostics, both frameworks |
| `LiteDB.AotTests` / `LiteDB.Fuzz.Tests` | 104 / 146 passed |
| Guards for each commit against `508928a7a` and its parent | passed |

- The Native AOT publish again returned 1 with only the known `GetVersion` error.
- The parity script failed first because my clone's branch was called `dev`: GitVersion then builds a prerelease library that refuses to open a database without a call. On a branch named like the real one it passes.

**Comparison with `ed0799232`** (library of `711701fb3`; the final one differs only in `LiteTransaction.Query`):
- No difference on net8.0 and net10.0: 120,000 queries with plans, 60,000 over compact storage, cursor traces, field sets, keys, damaged pages, 300,000 LINQ calls, 570,000 deferred-expression queries.
- Slice 7's program: 140 of 140 runs that finished are equal. Seed 95 stops both builds with the same error (known, also on the parent).

**Hosted runs**

| Run | Head | Result |
|---|---|---|
| Full CI `51374942758` | `5364fe718` | failed: 127 passed, 6 skipped, 7 failed (six x86 jobs and "Safety evidence", which reports them) |
| Full CI `51396903056` | `80d1dc0d6` | **green at the first attempt:** 134 passed, 6 skipped, 0 failed |
| Fuzz smoke `51374948712` | `5364fe718` | passed |
| Allocation report `51374954775` (fork) | `5364fe718` | passed |
| Speed report `51374960587` (fork), against `508928a7a` and 5.0.21 | `5364fe718` | passed |
| Speed report `51374966982` (fork), against slice 10 | `5364fe718` | passed |

Two faults of tests, both fixed; no limit was raised:
- **All six x86 jobs:** `Cached_queries_do_not_expand_new_expression_trees` (slice 5) expected more than 28 bytes, half of a 56-byte list. In a 32-bit process the list has 28 bytes. The threshold now follows the pointer size and is the same on 64 bits.
- **One x86 job:** `Queries_the_cache_cannot_serve...` (slice 5) measured 769 bytes per call too many, once. **Likely cause, not proven for that run:** a background collection started by another test adds to a thread's counter. A small program shows such jumps, always upward, up to 17 KB per window (`background-gc-probe.cs`). The five tests that compare two amounts (slices 5 and 6) now take the least of ten windows, as two test classes already did. Without slice 6 its two `Find_by_id` cases still fail.

**Allocation** (148 rows per framework, `DurableCommits=false`): none went up. Median 0.245 of `508928a7a` (0.017 to 0.72) and 0.189 of 5.0.21 (98 rows, 0.008 to 0.85).

**Speed** (single operations, 584 cells over two systems and two frameworks): median 0.58 of `508928a7a`. 500 faster, 80 within the noise, 4 slower.
- The 4: `delete_single` small, Linux net8.0, +5 to 6 % for all three APIs (174 to 184 us; the other systems 0.87 to 1.02), and `filter_all` heavy on Windows net10.0.
- Against 5.0.21 (404 cells): median 0.54, 62 slower. These are single writes, and counts and projections of heavy documents. `508928a7a` is slower than 5.0.21 in the same rows.
- **Generated filters (slice 6 alone, run `51374966982`):**

  | | 1 % match | all match | no filter |
  |---|--:|--:|--:|
  | small | 0.96-0.97 | 0.85-0.93 | 0.43-0.49 |
  | medium | 0.92-0.97 | 0.84-0.92 | 0.51-0.55 |
  | heavy | 0.98-1.02 | **1.11-1.16** | 0.80-0.84 |

  So the second read costs 11 to 16 % only for heavy documents of which every row matches. Against `508928a7a` that case is 0.96 to 1.09.
- **Reads by many callers:** 1.44 to 3.28 times the rate of `508928a7a` in all 64 cells.
- **Inserts, `DurableCommits=false`:** median 0.95 to 1.08 per system, very noisy. **Durable:** 1.08 and 1.04 on Linux, 0.99 and 0.98 on Windows. 4 of 64 durable cells are slower (0.87 to 0.96), all on Windows with 256 or more pool callers. I did not look for a cause.

## Not done
- .NET Framework, Windows, macOS and ARM64 at runtime: left to Full CI.
- The decrypted bytes of encrypted files were not compared, only their contents and results.

## Fuzz `determinism` failure (run 51429504078, job 158918413290): harness fault, fixed

- Commit `57916166c` on `v6/perf-sourcegen` (parent `80d1dc0d6`). The fuzz budget files are identical on `dev`, so `dev` has the fault too.
- Cause: the check before an epoch (`FuzzArtifactBudget.Exhausted`) counted the bytes of running runs beyond their allowance. A shard
  that got its process slot while another run overflowed the root, before that run's next 2 s poll, was ended for good.
  The failing result proves this path: seed 2 (not 1000005) and the root as directory come only from a stop before the start.
- Same signature earlier: jobs 154887701938, 155142424157, 155429003173, 157176115609 (all recorded as "known flake" and re-run).
- Forced: a second shard started after the root had overflowed gives exactly the CI result; passes with the fix.
- Different and not fixed: job 155022356690 (run 50261885828), one sighting, line 94: the offender itself passed after 10 s. An
  offender in duration mode is judged only by polls while it runs; why none caught it is not proven.
- Full CI was not repeated on `57916166c`: no library, test-project or workflow change outside LiteDB.Fuzz*. PR runs: CI 51433780810, Fuzz 51433780816.

### Follow-up: `dev` PR and the second failure of the same test

- PR https://github.com/litedb-org/LiteDB/pull/3211 (draft, base `dev` 62c3914f8), head `446f5e68c`, two commits. Text: `fuzz-budget-pr-body.md`.
- `v6/perf-sourcegen` = `9bce86772` (same test change, README sentence, ledger entry moved to the place it has on `dev`).
- Job 155022356690 (offender passed): a time-bound run is judged only by polls while it runs. Forced on `dev` with 600 ms steps and, separately,
  with no poll before the end: both give the CI assertion. The offender is now bound by steps; both forced cases pass.
  Which stall happened in CI is not known.
- Trial merges of 3211 into v6/phase1..5, phase6-aot, phase7-storage and v6/perf-sourcegen (rerere off): all clean, ledger entry once each;
  merging into v6/perf-sourcegen changes nothing.
- Fuzz tests: `dev` branch 121, v6 branch 147, all pass on net8.0 and net10.0.

### Review follow-up on 3211 (2026-12-24, astra-pr-3211.md)

- New head of `fix/fuzz-budget-innocent-shard`: `c22d1bdf7982166693eab31e9e23c10a37a35f61`, two commits on top of `446f5e68c`. Both findings confirmed.
- Finding 1, `220093d3a`: `FuzzArtifactBudget.JudgeFinished` replaces the forced poll after the exit. It judges the run as if the other running
  runs had freed their excess, and removes a passing run from the active set in the same lock. stagger.py: worker 2 blamed, 531,208 bytes left (before 2,890,357).
- Finding 2, `c22d1bdf7`: `budget-live-selftest` and `A_run_over_the_budget_is_stopped_while_it_is_still_writing`; mutant.diff makes it fail on the marker file.
- Fuzz tests: 126 on net8.0 and net10.0. README and PR text corrected (budget is no hard disk limit).
- Green campaign after a budget stop in a later epoch: not intended (README, fuzz.yml), reproduced on dev, issue #3214.
- **Open: #3209 (`v6/perf-sourcegen`) needs the same two commits** (`220093d3a`, `c22d1bdf7`) once they are reviewed, before dev is merged into the stack. The picks apply cleanly; without them merging dev there conflicts (fuzz files), with them it is clean.

### Check of dev after the five merges (head fa712fb21, 2026-12-24)
- Tree identical to a fresh merge of the five heads; local guards, script tests, 231 + 126 tests on net8.0/net10.0 and the proofs of 3194/3197/3202 pass.
- Fuzz 51526533740 passed. Publish prerelease 51526533731 failed: two Windows .NET 10 jobs, fixture download from raw.githubusercontent.com refused (HTTP 429 and 503, no retry in ArtifactFixtures.Download), plus Safety evidence as a consequence. Not caused by the fixes.
- NuGet push fails with 403 (API key) since at least prerelease.378 (2026-12-19); last published is .355.
- Hosted Regression proof of 3194/3197 on dev was cancelled by the next push.

## Download retry (2026-12-24)
Issue #3219, draft PR #3220 -> dev, branch fix/fixture-download-retry, head 1c5d7540d (base fa712fb21). Body: download-retry-pr-body.md.
Left out: regression_proof.py / proof_provenance.py (still one attempt; a change re-proves all 41 entries).
Trial merges: v6/phase1..phase7-storage clean; v6/perf-sourcegen conflicts the same with dev alone.
Review fixes pushed: 9519c1608ccdecacda6bac85f1282b2427b3d3ea; PR out of draft; CodeRabbit comments pending.
CodeRabbit round 1 answered (4 fixed, 1 refused), head 84e29cbdfb4455263954851fd9dbd247672efefb
CodeRabbit round 2 (3 comments) refused, threads resolved, PR text names the PowerShell differences; head unchanged 84e29cbdf
Full CI 51602515267 on 84e29cbdf: success, 111/112 (1 skipped), no retry logged; PR text updated

2026-12-24: dev into v6 stack prepared locally, see v6-update-dev.md. dev CI d88022ca3 green except the NuGet push (403, prerelease.395).

