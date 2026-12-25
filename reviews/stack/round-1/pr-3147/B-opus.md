# Review PR #3147, focus B (concurrency and lifetime), Opus

Head `5f71605a3`, base `d1492819f`, top `bce0a5431`, plus #3210 at `67b60845d`.
Tests are a small console harness against Release/net10.0 builds of the exact trees (public API only), Linux x64.
"Direct" = `Connection=Direct`, "Shared" = `Connection=Shared` with defaults (one-file).

Findings: critical 0, high 1, medium 3, low 1.

---

## 1. HIGH: A checkpoint tried inside a handle's callback stops the whole engine, for every connection to the file

**Where**
- `LiteDB/Engine/Services/TransactionGate.cs:140` (head, top, #3210), new in this PR:
  `if (TransactionContext.IsExecutingOwner(owner)) throw new TransactionWaitRefusedException(null);`
- `LiteDB/Engine/Services/LockService.cs:144` head and top, `:149` #3210 (`TryEnterExclusive`)
- `LiteDB/Engine/Services/WalIndexService.Checkpoint.cs:113-116` head, `:120-123` top and #3210 (`TryCheckpoint` catches every
  exception and calls `StopAfterCheckpointFailure`)

**Steps** (Direct, default settings)
1. `var t = db.BeginTransaction();`
2. `t.GetCollection("orders").Insert(Lazy())`, where the lazy input writes an audit row through the ordinary database for each
   document: `db.GetCollection("audit").Insert(...)`. This is an independent transaction on another collection. The product accepts it,
   and `TransactionHandleCooperativeWait_Tests` covers independent work in callbacks.
3. As soon as an audit insert brings the log over `CheckpointSize` (default 1000 pages), its commit starts the automatic checkpoint.

**What the code does.** The audit commit is already saved. `CheckpointAfterCommit` -> `TryAutoCheckpoint` -> `TryEnterExclusive` ->
`TransactionGate.TryEnterWriteLock` -> `Wait`. The executing handle's read lease is in `_readers`, so `Wait` throws. `TryEnterExclusive`
returns false for a lease of the thread's own legacy transaction (`IsReadLockHeld`), but has no such check for the executing handle.
The exception reaches the catch in `TryCheckpoint`, which stops the engine as if a checkpoint write had failed. Nothing had been written.

**Wrong result** (same output at head, top and #3210)
```
audit insert 191 failed: TransactionWaitRefusedException: Cannot wait for a transaction executing on this callback thread.
state Failed   audit acked 190
db read afterwards            LiteException(137): Engine closed after a transaction completion failure. Dispose and reopen ...
OTHER facade read afterwards  LiteException(137): ... same
other write                   LiteException(137): ... same
after reopen audit rows 191
```
- Every `LiteDatabase` of that file in the process fails for reads and writes until all are reopened.
- Insert 191 threw but its row is saved, so a retry gives a duplicate.
- With a second handle committed in the callback, `Commit()` throws although its `State` is `Committed`, and the engine is stopped too
  (run at head and #3210).
- An explicit `db.Checkpoint()` in the callback also stops the engine (run at #3210).

**Expected.** The automatic checkpoint is skipped and tried again by a later commit, as it is when the thread's own legacy transaction
holds the lease. An explicit `Checkpoint()` in a callback is refused without harm to the engine.

**Shared** is not affected: ordinary calls inside a handle's callback are refused before they reach the engine.

**Confidence:** reproduced at head, top and #3210.

**Fix.** In `LockService.TryEnterExclusive`, return false when an owner executing on this thread holds a read lease, next to the
`IsReadLockHeld` check. In addition, do not call `StopAfterCheckpointFailure` for a refusal raised before the checkpoint wrote anything.

---

## 2. MEDIUM: An ordinary read or begin inside a handle's callback fails at random when another thread's checkpoint is waiting

**Where:** `LiteDB/Engine/Services/TransactionGate.cs:140` through `TryEnterReadLock` (`:69`) and `LockService.EnterTransaction` (`:70`);
same throw at head, top and #3210.

**Steps** (Direct)
1. Thread A inserts through a handle, and the lazy input reads another collection through the ordinary database
   (`db.GetCollection("cfg").FindById(1)`).
2. Thread B does ordinary inserts, so automatic checkpoints run.
3. The nested read arrives while B's checkpoint waits for exclusive access (`_waitingWriters != 0`). The nested read is a new owner,
   so it must queue behind the waiting writer. The gate sees the executing handle among the readers and throws.

**Wrong result.** The read throws `TransactionWaitRefusedException`, which ends the handle and loses its uncommitted work.
```
#3210: handles ok=342 failed=4     top: handles ok=348 failed=3     (12 s each)
BeginTrans instead of a handle, #3210, 6 s: ok=293 failed=0
```
The stack ends in `FindById` -> `QueryExecutor` -> `LockService.EnterTransaction` -> `TryEnterReadLock` -> `Wait:140`.
The run used `CheckpointSize=20` to meet the window often. With the default 1000 and otherwise the same shape (15 s, #3210 and head) there
were 0 failures in about 1100 handles, so in practice it is rare and looks random.

**Expected.** The read succeeds. That waiter is a checkpoint whose wait is short and bounded, so the nested call is not in a real
deadlock. With `BeginTrans` the nested read joins the transaction and never reaches the gate.

**Confidence:** reproduced at #3210 and top; same code at head, not run there with the small `CheckpointSize`.

**Fix.** Admit a new reader past a *waiting* (not active) writer when an owner executing on this thread already holds a read lease; the
writer cannot enter before that lease ends anyway.

---

## 3. MEDIUM: Shared: ordinary reads also wait for an open handle, even on the handle's own thread, and end with 120; the docs name only writers

**Where**
- `LiteDB/Client/Shared/SharedEngine.CoordinatedReads.cs:137` (head, top, #3210):
  `if (!(this.UsesMappedTenure && pin.IsIdle)) return null;` A pin held by a handle is not idle, so the read takes the writer path.
- `docs/migration-v6.md`, "Migrate to transaction handles": "Ordinary database collections stay independent" and Q2 "Other writers wait
  according to `Timeout`". `docs/transaction-handles.md`: "Other writers wait according to TIMEOUT".

**Steps** (Shared, `Timeout` 2 s)
1. `using var t = db.BeginTransaction();` with nothing written yet.
2. On the same thread: `db.GetCollection("a").Count()`. Or the same read from a second `LiteDatabase` on the file.

**Wrong result** (same at head, top and #3210, also with reads done before the begin)
```
own read   LiteException(120): Database lock timeout when entering in Shared native writer mode after 00:00:02 [2001ms]
peer read  LiteException(120): ... [2002ms]
```
With the default `TIMEOUT` the read stops for 60 s, then fails. On the same thread it can never succeed, because the caller waits for
itself. This is easy to meet while migrating: under `BeginTrans`, a forgotten `db.GetCollection(...)` read on the same thread worked
(it joined the transaction; checked, still works). In Direct mode all these reads succeed.

**Expected.** Reserving the writer is the settled Q2 decision and is not questioned here. The docs must say that ordinary reads wait as
well, and a read that can only wait for its own thread should be refused at once with a clear message.

**Confidence:** reproduced.

**Fix.** Say in Q2 and in `transaction-handles.md` that ordinary reads wait too, with the advice to read through the handle. Better:
serve the read from the last committed snapshot when only an idle handle holds the pin, or refuse at once on the thread that began it.

---

## 4. MEDIUM: Shared: every ordinary call now fails with 120 after TIMEOUT where 5.0.21 waited, and the migration guide does not say so

**Where**
- `LiteDB/Client/Shared/SharedEngine.Calls.cs:71` head, `:73` top, `:75` #3210: `using var budget = new TransactionWaitBudget(SharedHandleTimeout);`
- `LiteDB/Client/Shared/SharedMutexOwner.cs:130` head and top, `:135` #3210. At the base this was
  `while (!_gate.Wait(Poll))` without limit, and `TransactionWaitBudget` did not exist.
- `docs/migration-v6.md:584` (#3210 tree) lists 120 for a held "Shared writer/handle", but no row says that such calls used to wait.

**Steps** (only 5.0.21 API). Connection A holds a `BeginTrans` for 5 s. Connection B, `Timeout` 2 s, inserts and then reads.

**Wrong result**
```
5.0.21:       insert ok 5013 ms    read ok 5030 ms    rows 3
v6 (#3210):   insert LiteException 120 at 2001 ms    read LiteException 120 at 2014 ms    rows 2
```
With the default `TIMEOUT` this needs a transaction, import or rebuild of more than 60 s in another connection or process. 5.0.21 then
waited and went on; after a recompile the insert throws, and a program without a retry loses that row.

**Expected.** A bounded wait is a reasonable choice, but it changes the behaviour of unchanged code and belongs in the migration table.
I searched `migration-v6.md`, `release-notes.md`, `shared-mode-safety.md`, `v6-decisions.md` and `transaction-handles*.md` and found no
statement of it.

**Confidence:** 5.0.21 against #3210 reproduced; that this PR introduced it is traced from the diff.

**Fix.** Add a "Breaking" row to `migration-v6.md` and a line to the release notes: Shared calls wait at most `TIMEOUT` (default 60 s) for
another connection's writer, then throw 120; raise `Timeout` or retry.

---

## 5. LOW: Shared: BeginTransaction inside the same connection's own running call waits the full TIMEOUT for itself

**Where:** `LiteDB/Client/Shared/SharedEngine.Handles.cs:36-58` (`BeginHandle`, same at head, top and #3210).
`ThrowIfCallerRetainsOwnership` checks this connection's handle lease and *other* connections of the thread, not a running operation or
open `ForUpdate` result of this connection. `StartPin` then waits for the native writer that this thread already owns.

**Steps** (Shared, `Timeout` 3 s): `db.GetCollection("a").Insert(Lazy())` whose lazy input calls `db.BeginTransaction()`; or open a
`ForUpdate` reader and call `db.BeginTransaction()` on that thread.

**Wrong result.** The call blocks for the full 3 s (60 s by default), then 120 "Shared native writer". All other writers of the file wait
meanwhile. Direct refuses the lazy-input case at once with 141, and so does Shared inside `BeginTrans`.

**Expected.** Refused at once. `docs/transaction-handles.md`: "Executing callbacks cannot wait for ownership on which they themselves
depend."

**Confidence:** reproduced at #3210; traced at head and top (same method).

**Fix.** In `BeginHandle`, throw the same-thread refusal when `RetainsOwnershipOnCurrentThread()` is true.

---

## Already gone at the top

None. All five are present at `bce0a5431` and in #3210.

## Checked and found in order

At #3210 unless noted:
- Mixed handles, `BeginTrans` and ordinary writes from several threads with a checker for lost updates: direct 6485 of 6485, shared 621 of
  621, no errors, longest call about 0.5 s; dispose afterwards at most 57 ms.
- Database disposed at random moments under 6 threads (handles, readers, writers), 25 s per mode: direct 605 rounds, shared 515 rounds. No
  thread stuck, dispose at most 71 ms, rows equal acknowledged commits exactly (8192 and 1547), only 137 or `ObjectDisposedException`.
- Handle used across `await` on other threads; thread interrupt; caller-owned engine disposed with an idle handle; leaked database and
  handle; database reference dropped while the handle is used.
- A pending Shared begin is cancelled by Dispose. A Direct handle call waiting for a collection lock lets Dispose return at 10 s and ends
  itself at `TIMEOUT` (D-10).
- Two handles on one thread: 120 after `TIMEOUT` as documented, the first handle still commits.

## What I read

`LiteDB/Client/Transactions/*`, `LiteDatabase*.cs`, `SharedEngine` (Handles, Transactions, Calls, Waiters, Readers, OneFile, Query,
CoordinatedReads, Coordination, Disposal, PinRelease, Parking, part of Linger), `SharedMutexOwner/Pin/Turnstile`,
`SharedLocalTransactionOwner`, `SharedConnectionLease`, `SharedWriterTenure`, `SharedCallFrames`, `TransactionHolderContext`,
`DirectProcessHost`, `DirectFacadeLifetime`, `TransactionContext`, `UnboundEngine`, `TransactionMonitor*`, `TransactionService*`,
`TransactionRegistry`, `TransactionLease`, `HandleCallLifetime`, `TransactionWaitBudget`, `CollectionLock`, `LockService`,
`TransactionGate`, `Engine/Transaction.cs`, `TransactionHandle`, `TransactionCompletionGuard`, `DisposeElection`, `LiteEngine.cs`,
`WalIndexService.Checkpoint.cs`, and the transaction parts of the docs. Mostly read in the #3210 tree; the cited lines were checked in all three.

## Not read

CI workflows and scripts, the safety-net JSON, `tools/TransactionHandleValidation`, most of the PR's test code (only
`TransactionHandleCooperativeWait_Tests` and `TransactionHandleMaintenanceProgress_Tests`), `SharedMutexScope`, `SharedWriterRequests` and
`WalCommitGroup` in detail.

## Could not check

Windows, macOS, ARM64, .NET Framework, AOT; several processes with handles (Shared was tested with several connections in one process);
process kill during a handle's commit; the two-file Shared protocol. The stress runs were done only at #3210, not at head or top.
