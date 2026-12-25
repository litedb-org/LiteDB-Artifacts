# PR #3210, focus B (lease and call counting), reviewer Opus

Base `d178ff7d2`, head = top of the stack `15992ab07`, so every line number below is valid for both.
The merge of dev PR #3207 is left out.

Findings: 0 critical, 0 high, 2 medium, 1 low.

Tests: `B-opus-tests.cs.txt` next to this file (put it in `LiteDB.Tests/Issues/ReviewB_Tests.cs`).
net8.0, Debug, linux-x64. Every interrupt test has a control (`control: True`) with the same steps and the same
lock contention, but without `Thread.Interrupt`. All controls pass.

**How rare are B-1 and B-2?** `Monitor.Enter` and `ReaderWriterLockSlim` throw `ThreadInterruptedException` only
when they really have to wait. So the caller must be interrupted while another thread holds that lock. The tests
force this: another thread holds the lock for 200 ms. That is the method of the PR's own `Issue3208Interrupt_Tests`.
The locks themselves are mostly older than this PR. They are reported because `f4606634d` sets the rule for them
(`docs/rules/storage-ownership.md:50`, "A lock in a `finally` or in a close must not throw when the thread is
interrupted ...") and these places still break it.

---

## B-1 A Shared call whose thread is interrupted keeps an old engine open, and a later acknowledged write is lost; or it never gives the mutex back

- Severity: medium. The effect is loss of a committed document, but it needs an interrupt that hits a wait for a
  lock that is normally held very briefly. Raise it to high if an interrupted worker thread counts as realistic.
- Place: `LiteDB/Client/Shared/SharedEngine.cs:268` (`CloseDatabase`) and `:186` (`OpenDatabase`); same form as
  `:186` in `LiteDB/Client/Shared/SharedEngine.Query.cs:62`
- Confidence: reproduced for `:268` and `:186`; traced for `Query.cs:62`.
- Age: the locks are older than this PR. The PR added the `GiveBack` protection directly above `:186`, but the lock
  itself is outside it.

### a) Lost write (`:268`, path without a pin, tested with `SharedOneFile = false`)

Steps:
1. Connection `a` commits document 2. In the close of the call, the thread waits for `lock (_useLock)` and is interrupted.
2. The lock throws. The `finally` still gives the mutex back, but `_databaseUsers` stays 1 and `_engine` stays open.
3. Connection `b` inserts 100..109.
4. `a` inserts 200. It uses the old engine, whose WAL index and log position do not know the writes of `b`.

Expected: `a` sees the writes of `b`, and 200 is durable. Result (`SharedCommitStale(control: False)`):

```
a.Commit(2): ThreadInterruptedException
a engine open=True users=1
b sees 1,2,100,...,109,
a sees 1,2,                      <- stale
a.Insert(200): ok                <- acknowledged
b sees 1,2,100,...,109,          <- 200 missing
cold open sees 1,2,100,...,109,  <- 200 lost
```

Control: `a engine open=False users=0`, and the cold open sees 200.

### b) Mutex kept (`:186`)

Steps: `a.Insert` has taken the mutex and waits for `lock (_useLock)`; the thread is interrupted. The lock is after the
`try { ... } catch { this.GiveBack(tookTurn); throw; }` block, so nothing gives the mutex (and a write turn) back.

Expected: the call fails and other connections can write. Result (`SharedAdmission(control: False)`):

```
a.Insert(2): ThreadInterruptedException
another connection can write while that thread lives: False
```

Every connection in every process is locked out until that thread ends.

### Fix

Take `_useLock` with `UninterruptedLock.Enter` in `CloseDatabase`. In `OpenDatabase` and `Query.cs:62` do the same, or
move the lock into the block that gives the mutex and the turn back.

---

## B-2 An interrupted thread loses a snapshot pin, an admission lease or a handle call for good: the log never shrinks, Rebuild times out, or Dispose never frees the file

- Severity: medium. Limited to the open engine, no data lost, but only a restart of the process or a reopen helps.
- Confidence: reproduced for the three cases in the table; traced for the list below it.
- Age: older code, not covered by `f4606634d`.

In each case the state says "returned" (or the call has left) before the lock is taken. The lock throws, and nobody
tries again.

| Place | What happens | Test, output with interrupt | Control |
|---|---|---|---|
| `Services/WalIndexService.Checkpoint.cs:55` `UnpinSnapshot`, called from `Services/Snapshot.Lifetime.cs:14` after `_pinReleased` is set | The pin stays. Every later checkpoint is partial, so the log is not truncated until the engine is reopened. | `Pin`: `dispose: ThreadInterruptedException`, `pins=1`, log after checkpoint 6381568 bytes | `pins=0`, log 0 bytes |
| `Services/TransactionGate.cs:80` `ExitReadLock`, called from `Services/TransactionMonitor.Calls.cs:129-130` after `TryReturn` | The gate counts a reader that does not exist. | `Gate`: `leases=1`, `rebuild: Database lock timeout when entering in exclusive mode after 00:00:02` | `leases=0`, rebuild works |
| `Structures/HandleCallLifetime.cs:47` `HandleOperationRegistry.Exit`, called from `Client/Transactions/LiteTransaction.cs:143` | The call stays registered, and `ExitGuard()` is skipped. The close waits for a call that has ended. | `HandleExit`: `dispose returned=True after 10.0s`, then the file cannot be opened exclusively ("being used by another process") | dispose 0.1 s, file free |

(Paths are below `LiteDB/Engine/`, except the last caller, which is below `LiteDB/`.)

The first case has the longest real wait: a checkpoint holds `_indexLock` in write mode from
`WalIndexService.Checkpoint.cs:218` to `:329`, including its syncs. A reader that is disposed during a checkpoint
does wait there, so no artificial contention is needed for the interrupt to hit.
`TransactionPageCleanup.cs:46` calls `ReleaseSnapshotPin` without a `try`, so the release of the remaining snapshots,
of the collection lock and of the reader is skipped too.

Same form, traced only:
- `Services/CollectionLock.cs:71` (`finally` of `TryEnter`) and `:85` (`Exit`): the collection stays locked for writers.
- `Services/TransactionGate.cs` `ExitWriteLock`: the engine stays exclusive.
- `EngineState.cs:153` (`finally` of the close): `_closeFinished` is not set, and `:187` waits for it without a limit.

### Fix

Use `UninterruptedLock` for these releases, and an uninterrupted enter for `_indexLock` in `UnpinSnapshot`. In
`LiteTransaction.Exit` put `ExitGuard()` into its own `finally`. One test per release, as in `Issue3208Interrupt_Tests`.

---

## B-3 The last Dispose can close a file stream that an ending call has already returned to the pool, and the checkpoint of the close then fails

- Severity: low. The log file stays behind and the next open recovers it; no data is lost.
- Place: `LiteDB/Engine/Disk/DiskReader.cs:107-134` (`Dispose` and `Abandon`), called from
  `LiteDB/Engine/Services/TransactionMonitor.cs:365`
- Confidence: reproduced. The test stops the ending call at the right moment, so the order is real but forced.
- Age: new in this PR (`4bfcfce88`).

Steps:
1. A call ends its transaction. `DiskReader.Dispose` sees `_abandoned == false` and returns the streams to the pools.
   The call has not left yet.
2. The engine closes. `CutOff()` returns false because of the running call, so `AbandonReader` runs.
3. `Abandon` does not check `_disposed`. It closes the streams that are now in the pools.
4. The checkpoint of the close rents one of them.

Expected: the close checkpoints and removes the log. Result (`PooledStreamClosed`):

```
close errors: ObjectDisposedException: Cannot access a closed file.
   at ChecksummedWalStream.Read ... DiskService.ReadCheckpointPages (DiskService.Checkpoint.cs:65)
```

The log is left with 868352 bytes. This contradicts the comment on `Abandon` ("The streams never go back to their
pools, where the closing checkpoint could rent one").

Fix: decide between "return" and "close" once, with one `int` state and `Interlocked.CompareExchange`. `Abandon` must
do nothing when `Dispose` has already returned the streams. A stream opened after `Abandon` is still closed by `Dispose`.

---

## Already gone at the top

Nothing. Head and top of the stack are the same commit.

## Checked, no defect found

- End of a transaction through `TransactionService._calls` and `CUT_OFF`: exactly one side ends it, for success, error,
  cancel, foreign end, refused call and nested call.
- `TransactionLease.TryReturn` returns a lease at most once. Failure paths of the creation of a transaction give it back.
- Cursor calls: open, move, error and dispose, also from another thread.
- Shared `GiveBack(tookTurn)` for nested and refused writes and for an engine that fails to open.
- The wait of the Shared Dispose for running calls is limited to 10 s and leaves out the current thread.
- Lock order of `IsLogEmpty`, the wait for a sync and the wait for a file that is being opened: no circle found. Caller
  streams are left out of these waits.
- Memory ordering: the close and the publication of a transaction both use a full fence. New shared state is `int`, so
  there are no torn values on 32-bit.

## Read

- Full diff of `LiteDB/Client`, `LiteDB/Engine`, `LiteDB/Utils` and `docs`.
- Whole files for the transaction monitor, service, gate, lease and page cleanup, `CollectionLock`, `LockService`,
  `WalCommitGroup`, `StreamPool`, `DiskReader`, the WAL checkpoint and drain, `EngineState`, the close path of
  `LiteEngine`, the transaction handles, most of `SharedEngine*`, `SharedMutexOwner`, most of `SharedMemoryWriter`.
- `Issue3208Interrupt_Tests`.

## Not read, or only in part

- The other `Issue3208*` tests and the `Issue3212` tests, the 2586 repro, the CI workflows, the safety ledgers,
  the project file of `LiteDB.Fuzz`.
- `DirectProcessHost` only in lines 100-420. The dispose internals of the query pipeline.

## Could not check

- ARM64 and 32-bit: only reasoned from the code, not run.
- How often an interrupt meets one of these waits in a real program. The contention in the tests is made by hand.
- .NET Framework and Windows. All runs were on Linux with net8.0.
- The complete test suite was not run, as the rules ask.
