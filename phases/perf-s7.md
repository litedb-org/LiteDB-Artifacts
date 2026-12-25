# Slice 7: lower fixed allocation cost of transactions and commits

Branch `v6/wip-perf-s7`, one commit `e04bce2db7fb8ac652e5308c414752ef34e23eb3` on `6e4acc71a`. The review (`r-perf-s7.md`)
read the earlier `1b507fee1`; the changes since then are under "After the review".
Evidence: `/tmp/litedb-proto/phases/perf-s7-evidence/`.

## What changed and why it is safe

- **Pages of a transaction** (`PageTable`, new). It replaces the dictionaries for a snapshot's pages, the written WAL
  positions and the rollback positions. The order in which these are enumerated is the page order in the log, so the table
  reproduces `Dictionary` exactly, including the reuse of removed slots. Recovery does not need this order; it is kept so
  that the log stays comparable with the parent. A seeded test compares the table with `Dictionary`.
- **Snapshots of a transaction** (`TransactionSnapshots`, new): an array in creation order instead of a dictionary.
- **Writing the dirty pages** (`TransactionService.Persist.cs`). One iterator is kept on purpose. The disk writes a page
  before the next one is prepared, so a failed write leaves the later buffers with their snapshots, as before. Only the
  nested iterators, LINQ and closures around it are gone.
- **New page.** The 8 KB copy of the header, taken in case the buffer request fails, is gone. The buffer is requested first
  and the header is changed afterwards, so a failure leaves the header untouched.
- **Index expressions.** Each transaction parses its collection page again. A recurring index definition now uses one
  shared expression instead of a new copy per page. It is only read and executed.
- **Disk reader.** Plain fields instead of `Lazy<Stream>`, and one read delegate instead of two. A failure to rent a stream
  is still remembered and reported again.
- **Checkpoint verification** reuses one page object for all WAL frames. All verification steps are the same.
- **Smaller:** no `Stopwatch` object per gate entry, no dictionary for pages without vector indexes, loops instead of LINQ
  in the WAL index and page cleanup.

Outside the plan's slice files: `CollectionIndex.cs`, `BsonExpression.IndexKey.cs`, `ParsedExpressionCache.cs`,
`DiskReader.cs`, `WalRetirementReader.cs`, `HeaderJournal.Checkpoint.cs`, `TransactionPageCleanup.cs`, `TransactionGate.cs`,
`CollectionService.cs`, `TransactionPages.cs`. Nothing in `Engine/Query/**`.

## Comparison with the parent

Harness in `parent-comparison/`. The same program is built against both versions, one process per workload. It compares
raw log and data bytes, results, exceptions, engine state, the order of crash points and write hooks, cache counters, and
the contents after reopening. Only checksums, salts and creation times are masked.

- **140 of 140 identical**: 1,093,098 lines and 139,333 log frames, on `1b507fee1` and again on the final code.
- **Not covered, and different:** a new page whose buffer request fails. The parent then reloaded the header from its copy, which
  also closed gaps left by dropped collections. This slice does not, so a collection created later can stand at another place
  in the header and in `GetCollectionNames`. Names and page IDs are the same (review, nit 1). So the log bytes are not identical in
  that case.
- 96 seeded workloads: 16 safepoint sizes from 1 to 1000, three storage modes, durable and not. They cover inserts, updates,
  deletes, dropped collections, index changes, rollbacks, several collections per transaction, handles, open cursors, checkpoints.
- 44 failure cases: a failure at each page of a multi-page commit, for plain, fresh, free-list, drop and rollback commits,
  as `IOException`, other exception, crash point and read failure, with and without safepoints.

## Tests

- `TransactionAllocation_Tests` (7): all fail on the parent and pass here, on net8.0 and net10.0 with the same numbers.
- `TransactionPersistOrder_Tests` (10): log order, confirmation, free-list links, buffer ownership after a failure. They pass on
  the parent too, which shows that behaviour is unchanged.
- `PageTable_Tests`, `TransactionReuse_Tests`: order against `Dictionary`, and nothing reachable from finished transactions.

| Bytes | Parent | Here |
|---|---:|---:|
| Empty transaction | 784 | 568 |
| Commit of an update | 2,616 | 1,208 |
| Write snapshot | 1,888 | 1,384 |
| Index expressions of a page | 816 | 0 |
| New page | 8,564 | 239 (151 without the marker of the new test hook) |
| First read of both files | 496 | 168 |
| WAL frame verified before a checkpoint | 278 | 54 |

## Checks

- Release build of the solution, all frameworks: 0 errors, 998 warnings, the same per code and file as the parent.
- Focused local suites (transactions, handles, checkpoints, MVCC, power loss, crash, WAL, allocation, vector, compact,
  snapshots): 4,278 passed on net8.0 and on net10.0, none failed (tests matching two groups are counted twice).
- The handles and WAL groups first hit my own 295 s limit per session because they were too large; the WAL group does so on
  the parent too. I ran them in smaller groups and raised no limit.
- As a Native AOT binary (local, net8.0 and net10.0): the 32 new tests passed. Its warnings come only from files I did not touch.
- Coverage, fault points, reachability, contracts and size against the parent: passed (size: warnings only).

## After the review

- **Open `$snapshots` cursor (minor 1).** Only an addition ends a running enumeration with an exception now, as with `Dictionary` on
  .NET Core. Removing a page, clearing a table and keeping a replaced snapshot do not.
  - An enumerator returns a copy of the entry, so a removal cannot change what it already returned. Removed slots are skipped. Only an
    addition can use a slot again, and that ends the enumeration.
  - The review's inputs A and B are `TransactionSnapshotsQuery_Tests`. They pass on the parent and here; 3 of the 4 cases fail on `1b507fee1`.
  - `PageTable_Tests` compares 1,200 seeded enumerations with `Dictionary` while entries are removed, added, replaced and cleared.
  - Cost: 16 B more per commit, for that copy. The allocation report below was not repeated.
- **Failed buffer request (minor 2a).** `NewPageFailure_Tests` compares header, free list, pages and rollback with a run without the
  request, after 0, 1 and 3 new pages. All 3 cases fail with the review's mutation M3. They pass on the parent.
  They need a new test hook, `MemoryCache.SimulateNewPageFail`, compiled only into test builds and registered in `fault-points.json`.
- **Blocked gate (minor 2b).** `TransactionGateTimeout_Tests` keeps waking a waiter and expects it to wait out its second. Only a lower
  bound, so a slow machine cannot break it. With mutation M8 it ends after 15 ms and fails. On Windows M8 changes nothing, because the
  clock there already counts in ticks.
- **Comment on `PageTable` (nit 2)** and the claim about identical bytes above (nit 1) are corrected.
- Extra finding, not changed: `f-transactions-query.md`.

Checks on the final head `e04bce2db`:
- Focused suites: 4,289 passed on net8.0 and on net10.0, none failed (tests matching two groups are counted twice).
- Native AOT on both frameworks: all 43 tests of this slice pass.
- Solution build: 0 errors, the same 998 warnings by code. Coverage, fault points, reachability, contracts and size: passed.
- No hosted run on this head; the Full CI for all slices together follows the integration.

## Allocation report

`JKamsker/LiteDB` 51265075237 (success), baseline `6e4acc71a`, candidate `1b507fee1`. On both frameworks **all 148 rows are
lower and none is higher**. `BsonDocument` rows, bytes per operation:

| Row | net8.0 | net10.0 |
|---|---:|---:|
| small insert_single | 9,873 -> 5,195 | 9,872 -> 5,194 |
| small update_single | 7,784 -> 4,610 | 7,785 -> 4,611 |
| small upsert_single | 8,000 -> 4,826 | 8,001 -> 4,827 |
| small delete_single | 8,161 -> 4,688 | 8,160 -> 4,688 |
| small find_by_id | 10,341 -> 9,250 | 10,221 -> 9,130 |
| small tx_empty | 913 -> 697 | 913 -> 697 |
| medium insert_single | 13,854 -> 9,243 | 13,749 -> 9,139 |
| medium update_single | 11,539 -> 8,268 | 11,436 -> 8,164 |
| heavy insert_single | 17,953 -> 11,239 | 17,848 -> 11,134 |
| heavy update_single | 13,373 -> 10,303 | 13,269 -> 10,200 |

All rows: `rows-net8.0.txt` and `rows-net10.0.txt`.

## Hosted runs on `1b507fee1`

- **Full CI 51268910382: red, 127 jobs passed, 7 failed, 6 skipped.** All seven failures have one cause, in the base commit:
  - The six Windows x86 test jobs (.NET 8, 9 and 10 on two Windows versions) each fail exactly one test, slice 3's
    `WritePathAllocation_Tests.A_started_sequence_allocates_only_the_id`.
  - `Safety evidence` fails only because it requires those six jobs to pass.
  - `v6/perf-sourcegen` at `dd57fadd9` already changes that test. A green run needs the rebase and a new dispatch.
  - The 32 new tests of this slice pass on x86. Checked in the result files of the .NET 10 job on `windows-latest`.
- **Fuzz smoke 51268154659: success** (18 jobs).
- CI 51268149858 (pull-request tier): cancelled by me, because Full CI covers it and adds the x86 jobs.
- `dd57fadd9` also changes one exception text in `BufferReader.Compact.cs`, so the library is not quite identical to
  `6e4acc71a`. This commit merges onto it without conflicts (checked with `git merge-tree`; not rebased).

## Public API

None added or removed.

## Decisions (mine, not the owner's)

- Two small table types of our own instead of pooled dictionaries. Pooling would let a finished transaction's tables be
  reached by a later one.
- The final page iterator stays, for the ownership after a failure described above.

## Left out

- Sharing parsed collection pages between snapshots: not proven safe (rule 5).
- Pooling page tables or disk readers between transactions (rule 6).
- WAL-index version lists (about 190 to 320 B per write): risk of keeping memory alive for longer.
- Larger growth steps in `PageTable`: about 90 to 240 B less on some rows, but up to 128 B more for 5 to 8 pages.
- Page objects per visited index page, and closures in `DataService` and the query executor: other slices' code.
- Checkpoint attempts when none is due: there are none. The checkpoint cost seen in the report is real verification work.
- The rollback path and lazily created lists in a transaction: small or rarely used.

## Findings, not changed

- Seed 95 stops the engine on the parent and here in the same way: "invalid segment position in index footer". A cursor is
  open on a collection in an explicit transaction while `DeleteMany` in the same transaction removes its index nodes.
