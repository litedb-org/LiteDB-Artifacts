# Review of slice 7: fixed cost of transactions and commits

Reviewed: `1b507fee17665441a0e73f92cb1072dd47ca17ec`, compared with its parent `6e4acc71a`.
Evidence: `/tmp/litedb-proto/phases/r-perf-s7-evidence/`.

## Verdict: approve, with two minor findings to fix during integration

Blocking 0, minor 2, nit 2. Existing defects, not caused by this slice: 2.

I found no difference in stored pages, commit order, recovery or buffer ownership, including when writes and buffer requests fail.

## Minor

### 1. An open `$snapshots` cursor now fails when a transaction commits or upgrades a snapshot

- **Where:** `LiteDB/Engine/Structures/TransactionSnapshots.cs`, `_version++` in `Retain` and `Clear`.
- **Cause:** on .NET Core, `Dictionary.Clear` and replacing a value do not invalidate a running enumeration. The new type
  invalidates it in both cases. `PageTable.Clear` and `PageTable.Remove` do the same, which only `$transactions` can notice.
- **Input A, one thread:** in an explicit transaction, read `c0`, open a cursor on `$snapshots`, read one row, update `c0`, read on.
  - Parent: returns the remaining rows.
  - Slice: `InvalidOperationException: The transaction's snapshots were changed during their enumeration.`
- **Input B, two threads:** a cursor on `$snapshots` has returned one row of another transaction, which then commits.
  - Parent: that transaction's rows end, the query goes on.
  - Slice: the same exception.
- **Impact:** only this diagnostic query fails. The engine keeps running and the data is not affected. The parent already throws when a
  snapshot is *added* during the enumeration. On .NET Framework I expect the parent to throw as well (from the known behaviour of
  its `Dictionary`, not run).
- **Reproduced:** `tests/Review_Snapshots.cs`, net8.0: 2 of the 3 deterministic cases fail on the slice, all pass on the parent.
- **Fix:** do not increase `_version` in `Retain` and `Clear`. `MoveNext` already compares with the current count. Do the same in
  `PageTable.Clear` and `Remove`. Add input A and B as tests.

### 2. Two changed code paths have no test that notices when they are wrong

I broke the code on purpose and ran the 32 new tests and about 1,180 existing ones (transactions, handles, checkpoints, MVCC, rollback,
free pages, WAL slots). Everything still passed for these two:

- **Buffer request before the header change** (`SnapShot.cs`, `NewPage`). With the two steps swapped, a failed request leaves
  `LastPageID` one too high, and the rollback writes that header to the log (56 instead of 55 in my trace). The slice itself is
  correct. This path is the stated reason for dropping the header copy, and the repository's data-safety rules ask for a test.
- **Timeout conversion** (`TransactionGate.cs`, `Wait`). Without the tick conversion, waits on Linux end about 100 times too early. The
  69 lock, ownership and timeout tests I added to the run (`Issue2814`, `Issue2991`, `OwnershipLease`, `Timeout`) also pass.
- **Fix:** a test hook that makes `MemoryCache.NewPage` fail, checking `LastPageID`, the free list and the pages after rollback
  (`buffer-failure-hook.patch` and `tests/Review_Diff.cs` show one way), and a test that a blocked gate waits about as long as its timeout.

## Nits

1. **Order of collections after a failed buffer request.** The parent reloaded the header from its copy, which also closed gaps left by
   dropped collections. The slice does not, so a collection created later can appear at another place in the header and in
   `GetCollectionNames`. Names and page IDs are the same. Seen in 21 of 1,536 seeds. Nothing to fix; the log's claim of identical
   bytes just does not cover this case.
2. **`PageTable` is more than is needed, but acceptable.** Nothing I ran depends on the page order. Only the confirming page must come
   last, and that does not depend on the table. With slot reuse switched off, the same 1,180 or so tests passed. Pages are removed in one
   place only (the `Snapshot` constructor), so the free list exists purely to keep log bytes comparable with the parent.
   - Saving per table: 72 B for 1 to 3 pages, 376 B for 4, 160 B for 6, 824 B for 8.
   - I would keep it: it is tested against `Dictionary`, and the comparison with the parent relies on it. The comment should say
     that the order is kept for comparability and is not required for recovery.

## Existing defects, also on the parent

1. **`$transactions` can stop the engine.** Querying it in a loop while other threads run transactions ends with "the snapshot is
   disposed". `GetWritablePages` treats that as a damaged file, so the engine stops and every later call fails. Reproduced on both
   versions with `Monitoring_under_load("$transactions")`. Worth its own fix, because a monitoring query takes the database down.
2. **`$snapshots` under load** throws `InvalidOperationException` or `NullReferenceException` in roughly a third of the queries on both
   versions. The engine survives.

## Checked and found correct

- **Comparison with the parent under failures.** My own harness (`tests/Review_Diff.cs`), not the author's: two threads, two
  transactions at once, safepoint sizes 1 to 1000, inserts, upserts, deletes, index changes, drops, checkpoints, commits, rollbacks. It
  compares every log page, the header after each step, exceptions, cache counters and the contents after reopening.

  | Run | Seeds | Log pages | Result |
  |---|---:|---:|---|
  | Buffer request fails at a random place, net8.0 (net10.0 also run) | 1,536 | 1,580,224 | identical except nit 1 |
  | The same plus 3,719 failed writes, net10.0 | 1,536 | 311,309 | identical |
  | The same with encryption and without durable commits, net10.0 | 384 | 79,886 | identical |

  The comparison ignores the order of collection names (nit 1). On net10.0 the first run was compared only before I added that; its
  first difference was the same as on net8.0.
- **`PageTable`:** growth, removal, reuse and clearing read line by line against `Dictionary`. Slot reuse is the same in .NET Framework,
  .NET 8 and .NET 10; only the invalidation differs (finding 1). No library code changes a table while it enumerates it.
- **`TransactionService.Persist.cs`:** same look-ahead, same point at which a buffer changes owner, same free-list link and
  confirmation. Collecting all pages before writing is noticed by the tests.
- **`NewPage`:** header, free list and rollback match the parent after a failed request, in the runs above.
- **Shared index expression:** nothing in the engine changes the instance; parameters stay empty and the collation is passed on each call.
  The cache key is the expression text, so recreating an index under the same name cannot return the old one. Tested with 8
  threads, 6 kinds of expression (scalar, multikey, filter, MAP, comparison), a vector index, two collations, 12 rounds of drop and create.
- **Slice 10 and slices 4 and 5:** no conflict in behaviour. Slice 10 stores the compiled function with one atomic write, which is safe
  on a shared instance. Slice 5's `Fields` copy is also safe there. Slices 4, 5, 7 and 10 combined: the library merges without conflicts and 113
  of 114 focused tests pass. The one failure is the field list in `ExpressionCacheControl_Tests`, which slice 10's log says to merge by hand.
- **`DiskReader`:** the first failure is remembered per file, disposal returns each stream once, use after disposal throws. A dispose that
  races with the first read can leave a stream open, equally often on the parent (712 and 654 of 3,000 forced races).
- **`WalRetirementReader`:** position, metadata and checksum are set anew for each frame, and callers do not keep the page. I damaged
  every frame at 16 offsets, with and without retired slots, and also overwrote each frame with the one before it. Result and message
  always equal those of a copy of the old reader.
- **`TransactionGate`, `TransactionPageCleanup`, `CollectionPage`, `WalIndexService`:** same order and errors, read line by line.
- **Claims:** all 7 allocation tests fail on the parent with the numbers in the log, and the 10 order tests pass there.
- **Mutations:** 14. The new tests caught 8, existing tests 3 more (M9, M10, M12). M3 and M8 are finding 2. M4 (header buffer not
  refreshed before a new page, which only `$dump` could show) also survived.

## Not checked

- .NET Framework, Windows, macOS and ARM64 at runtime.
- Shared mode and several processes: no harness of my own. Their code is unchanged. I relied on the existing handle tests, some of which
  use a second process, and on the author's hosted run.
- The allocation report: read in the author's log, not run again.
- `DeleteMany` with an open cursor, as instructed.
