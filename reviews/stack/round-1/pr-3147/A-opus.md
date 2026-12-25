# PR #3147 – focus A (data safety) – Opus

Head `5f71605a3`, top `bce0a5431`, #3210 `67b60845d`.

## 1. HIGH – A write nested in a handle's lazy input stops the whole Direct database when it reaches the CHECKPOINT threshold

- Where (head): `LiteDB/Engine/Services/TransactionGate.cs:140` (throw), reached from `LiteDB/Engine/Services/LockService.cs:144` (`TryEnterExclusive`), `LiteDB/Engine/Services/WalIndexService.Checkpoint.cs:165`; the stop is `WalIndexService.Checkpoint.cs:115`; the caller is `LiteDB/Engine/Engine/Transaction.cs:218`.
- Where (top): `TransactionGate.cs:140`, `LockService.cs:144`, `WalIndexService.Checkpoint.cs:172`, stop `:122`, `Transaction.cs:216`.
- Where (#3210): `TransactionGate.cs:140`, `LockService.cs:149`, `WalIndexService.Checkpoint.cs:172`, stop `:122`, `Transaction.cs:289`.
- Steps (Direct):
  1. `tx = db.BeginTransaction()`.
  2. `tx.GetCollection("rows").Insert(lazyDocs)`, where the iterator writes through the ordinary database (`db.GetCollection("audit").Insert(..)`) or through a second handle. Ordinary calls in a callback are supported: `UnboundEngine` exists for them.
  3. One of those nested commits takes the log over `CHECKPOINT` (default 1000 pages; the probe uses 20) and claims a waiting checkpoint attempt.
- Wrong result:
  - The nested commit is already durable, but the call throws `TransactionWaitRefusedException`. With a nested handle, `Commit()` throws while `State == Committed`. A caller that retries writes twice.
  - The checkpoint treats the refusal as a failed checkpoint and stops the engine. The outer handle fails, and **every later call of every thread and facade fails** until the database is disposed and reopened.
- Expected: an automatic checkpoint that cannot get exclusive access is skipped. The nested commit reports success and the outer handle goes on.
- Cause: the PR added the executing-owner check to the shared `TransactionGate.Wait`. The *try* path of the write lock (10–100 ms, result `false`) now throws. `TryCheckpoint` stops the engine on any exception.
- Evidence (probe p1; same result at head, top and #3210):

  ```
  [ordinary] outer insert: LiteException: Engine closed after a transaction completion failure. Dispose and reopen the database before retrying. Cannot wait for a transaction executing on this callback thread.
  nested ordinary insert audit 1: TransactionWaitRefusedException: Cannot wait for a transaction executing on this callback thread.
  outer state Failed
  rows: LiteException: Engine closed after a transaction completion failure. ...   (later, unrelated read)
  [handle] nested handle insert: state Committed, but Commit() threw TransactionWaitRefusedException
  ```
- With the **default** `CHECKPOINT` of 1000 (probe p6 C, top and #3210): one handle per transaction, each with one nested audit insert of 30 KB. Transaction 91 fails and the database is stopped for every later call.
- An explicit `db.Checkpoint()` inside the lazy input stops the database the same way at once (p6 B, top and #3210).
- Not affected: a nested write in the body of a `foreach` over a handle query (p6 A, no handle call is executing then). In Shared, the nested call is refused with a clear `InvalidOperationException` and the handle stays usable (p6 D).
- Confidence: reproduced.
- Fix: in `TryEnterWriteLock(int)` / `TryEnterExclusive`, return `false` when a reader of the gate is executing on this thread. Keep the refusal for the blocking `EnterExclusive`. As a second barrier, do not route `TransactionWaitRefusedException` to `StopAfterCheckpointFailure`, since nothing was written.

## 2. MEDIUM – An ordinary read nested in a handle callback is refused at random, and the handle rolled back, while another thread's checkpoint queues

- Where: `LiteDB/Engine/Services/TransactionGate.cs:67` and `:140` (same lines at head, top and #3210).
- Steps (Direct): thread 1 inserts through a handle, and its lazy input or mapper reads a lookup with `db.GetCollection("look").FindById(1)`. Thread 2 does normal autocommit writes, which now and then queue a checkpoint for 10–100 ms.
- Wrong result: `TryEnterReadLock` sees `_waitingWriters != 0`. The nested call begins under the thread as owner, which is not in `_readers`, so it goes to `Wait`. `Wait` finds the outer handle executing and throws at once. The insert fails and the handle is rolled back, although nothing conflicts and the queued checkpoint would have given up within 100 ms.
- Expected: the nested read is admitted. The outer handle's lease already keeps the writer out, so admission delays nothing further.
- Evidence (probe p2, 8 s, `CHECKPOINT` = 20):

  ```
  head   P2 ok 393 failed 1 first TransactionWaitRefusedException: Cannot wait for a transaction executing on this callback thread.
  top    P2 ok 337 failed 2 first TransactionWaitRefusedException: ...
  #3210  P2 ok 200 failed 3 first TransactionWaitRefusedException: ...
  ```
  The low `CHECKPOINT` makes it frequent; at the default it is rarer, but it is the same path.
- Confidence: reproduced.
- Fix: in `TryEnterReadLock`, skip the `_waitingWriters` queue when `_writer == null` and an owner in `_readers` is executing on this thread (`TransactionContext.IsExecutingOwner`).

## 3. LOW – The docs say only "other writers" wait for a Shared handle; plain reads wait and time out too

- Where: `docs/transaction-handles.md:106` and, at the top, also `docs/migration-v6.md:376`.
- Steps (Shared): `tx = db.BeginTransaction()`, keep it idle, then read with `db.GetCollection("rows").Count()`, `db.UserVersion` or `db.GetCollectionNames()`, or read from a second connection.
- Result: each read waits for the whole `TIMEOUT` (default 60 s) and fails with 120. On the handle's own thread this always fails, because the thread waits for itself. In Direct the same reads return committed data at once, so code that works in Direct stops for a minute per read in Shared.
- Evidence (probe p5 at top and #3210, `Timeout` = 1 s, with and without an earlier read on the connection): `same conn: LiteException: Database lock timeout when entering in Shared native writer mode after 00:00:01`; the same for the peer connection, `UserVersion` and collection names.
- The behaviour follows decision Q2 and matches how a peer read waits for `BeginTrans`; only the text is reported.
- Confidence: reproduced (top, #3210).
- Fix: write "every other call, reads included, on this or another connection waits", and tell the reader to read through the handle.

## Already gone at the top

None.

## Checked without a defect

- Kill test (my probe, `kill -9` at random points, 45 s per run, `CHECKPOINT` = 30, `TransactionPageLimit` = 5). Four threads per process mix handles, handoff to another thread, `BeginTrans`, autocommit, spilled pages, failed handles, `Rollback` and dispose. Shared runs use two processes. After each cycle in which every process is dead, every acknowledged commit must be present, each transaction whole across three collections, rolled-back work absent, and index counts equal to row counts. No violation and no unexpected exception:

  | Tree | Direct: cycles / acked / present | Shared: cycles / acked / present |
  |---|---|---|
  | top | 53 / 915 / 961 | 43 / 506 / 520 |
  | #3210 | 54 / 727 / 795 | 40 / 277 / 295 |

  "Present" is larger because a process can die between the commit and its acknowledgement.
- `InsertBulk` refused in the middle (p3, all three trees): the handle ends `Failed` and nothing of it is saved.
- Direct beside an idle handle (p4, top): the handle reads its own writes; ordinary and peer reads see committed data only; `BeginTrans`/`Commit` and writes to other collections go to their own transaction; checkpoint and rebuild with a second facade open are refused; dropping the locked collection times out; the handle then commits.
- Traced only: commit against dispose, group-commit dependencies, partial checkpoint against snapshot pins, page reservations of other owners.

## Read, not read, not checked

- Read, mostly in the #3210 version and compared with head and top at the reported lines: `Client/Transactions/*`, `LiteDatabase(.Transactions)`, `TransactionContext`, `UnboundEngine`; `Engine/Engine` for transactions, handles, completion guard, insert, update, upsert, collection, query, pragma and rebuild; `Services` for `TransactionMonitor`, `TransactionService`, registry, gate, `LockService`, `CollectionLock`, wait budget, `WalCommitGroup`, `WalIndexService` checkpoint/drain/reclamation/snapshot, page allocation and cleanup, snapshot lifetime; `DiskReader`, `StreamPool`, commit-group, WAL-slot and write-failure parts of `DiskService`; Direct process host; most of `Client/Shared/SharedEngine*` with leases and ownership; `docs/transaction-handles.md`, `docs/transaction-handles/lifetime.md`; the crash-safety, review-safety and harness tests.
- Only partly read: `SnapShot.cs`, `SharedEngine.Waiters`.
- Not read: `SharedWriterTenure`/linger/parking in detail, `SharedMemory*`, `SharedMutexTurnstile`, header and collection page services, vector code, most tests, CI, scripts and tools.
- Not checked: power loss (a kill keeps the OS cache), Windows, macOS, ARM64, .NET Framework, encrypted files, rebuild or drop during the kill test, disk-full or I/O errors during commit (read only). The kill test, p4, p5 and p6 did not run at head: top (all of them) and #3210 (all except p4) only.
