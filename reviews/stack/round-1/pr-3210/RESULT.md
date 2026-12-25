# PR #3210, round 1: result of the lead

Base `d178ff7d2`, head = top of the stack = `15992ab07`. All positions are at that commit. The merge of dev #3207 is left out.
Paths without a prefix are below `LiteDB/`. "Interrupt" means `Thread.Interrupt`. My own tests, programs and logs are in `lead/`.

## 1. Verdict

**Highest severity: high. Valid findings: 0 critical, 3 high, 7 medium, 3 low.** All eight reviewers delivered. No finding was rejected; three
reports of the same problem are merged into finding 5. The PR is not clean by the rule "nothing above low".

Only the silent loss in finding 1, the proof gap in finding 10 and the low findings 11 to 13 (11 in part) come from this PR. The rest is older code that is still
there at the top of the stack.

| # | Severity | Finding | New in this PR? | Found by |
|---|---|---|---|---|
| 1 | high | Stream database: `Dispose` beside a running call loses acknowledged commits or leaves a stream that cannot be opened | the silent loss is new, the unusable stream is older | A-opus |
| 2 | high | Stream database: cannot be opened after a process kill if a result was open during commits | no, same on the base | A-opus |
| 3 | high | Shared: an interrupted call keeps an old engine, and a later acknowledged write is lost; or it keeps the mutex | no, older locks | B-opus |
| 4 | medium | An interrupt during a page load makes all other threads wait for that page without a limit | no, older | lead |
| 5 | medium | An interrupted release loses a pin, a lease or a handle call for the life of the engine | no, older locks | B-opus, B-sol, D-opus (as low) |
| 6 | medium | An interrupted open can make every later open of the file wait without a limit | no, older | lead (from the author's list) |
| 7 | medium | An interrupt before the snapshot is pinned leaves the collection locked for writes | no, older | lead |
| 8 | medium | An interrupted `Dispose` returns while another thread's teardown still runs, which deletes the next database's log | no, older | A-opus |
| 9 | medium | One interrupted commit or rollback stops the engine for all its users | no, older | lead |
| 10 | medium | A commit that the last `Dispose` overtakes reports "WAL durable flush failed" although the sync worked and the data is saved | the behaviour is older, the wrong documentation is new | C-opus |
| 11 | low | A checkpoint sync that fails after the close began is not recorded, and the close writes on | partly: the caller no longer gets the error | A-opus |
| 12 | low | `DiskReader.Abandon` can close a stream that is already back in the pool; the close checkpoint then fails | yes (`4bfcfce88`) | B-opus |
| 13 | low | The fault-point registry names the wrong test class | yes | D-opus |

Findings 3 to 9 need `Thread.Interrupt` to hit a thread that is really waiting for a lock. That is uncommon, but not only theory:
with one interrupt per millisecond and no lock held by the test, findings 4, 5 and 7 showed up within 20 seconds (`lead/run5.log`).
5.0.21 also breaks under interrupts (`lead/int.log`: "Maximum number of transactions reached" after 196 interrupted readers), so interrupts
in general are not a regression. I report them because `f4606634d` sets the rule in `docs/rules/storage-ownership.md:50`, and these places do not follow it.

## 2. Valid findings

### 1. Stream database: `Dispose` beside a running call loses commits, or the stream cannot be opened again
**High.** `Engine/Services/TransactionMonitor.cs:355-367`, `Engine/Services/WalIndexService.Checkpoint.cs:223-224,261`, `Engine/LiteEngine.cs:329`, `Engine/EngineSettings.cs:430`

- Steps: `new LiteDatabase(stream)` without a log stream. One thread runs an insert whose document sequence is waiting. Another thread inserts
  into a second collection; every insert returns. Then `db.Dispose()`, and open the stream again.
- Wrong: with 1 commit after the snapshot of the running call, that commit is gone without an error. With 50 commits, the open fails with
  `PageChecksumException: Checksum mismatch in Log file`. Expected: all commits are there.
- Cause: the running call keeps its pin, so the close checkpoint copies only up to that old version. The log is in memory and is dropped with
  the engine. A partial checkpoint can also write a retirement root into the stream that points into the dropped log.
- Evidence: run by me with Release builds without TESTING (`lead/run3.log`, `A-opus-repro/stream-close.cs`):

  | Build | 1 commit | 50 commits |
  |---|---|---|
  | 5.0.21 | 1 of 2 documents | 1 of 51 |
  | base | 2 of 2 | cannot be opened |
  | head | **1 of 2, no error** | cannot be opened |

  `RevCloseStream_Tests` (`lead/run7.log`): fails for `MemoryStream` and `FileStream`. A database opened by path is fine (50 of 50).
- Fix: when the log is engine-owned and in memory, the close checkpoint must go up to the current version whatever cut-off calls still pin,
  and must not write a retirement root. Test with `MemoryStream` and `FileStream`.

### 2. Stream database: cannot be opened after a process kill
**High, not caused by this PR.** `Engine/Services/WalIndexService.Checkpoint.cs:261-300`, `Engine/Disk/DiskService.Retirement.cs` (`CompletePartialCheckpoint`)

- Steps: `new LiteDatabase(new FileStream(...))`, insert 500 documents, keep one result open, update in a loop for some seconds, kill the process.
- Wrong: `PageChecksumException` on open, by stream and by path. Expected: it opens at its last checkpoint.
- Evidence: reproduced by me at the head and the base (`lead/run3.log`, `A-opus-repro/stream-kill.cs`). 5.0.21 also failed in my run, with a
  `NullReferenceException`; in A-opus' run it opened, but without the 500 documents. So this is no regression against 5.0.21.
- Fix: never retire frames while the log is engine-owned and in memory. This is the same root cause as finding 1.

### 3. Shared: an interrupted call keeps an old engine open, or keeps the mutex
**High because an acknowledged write is lost, but rare.** `Client/Shared/SharedEngine.cs:268` (`CloseDatabase`), `:186` (`OpenDatabase`), same form in `Client/Shared/SharedEngine.Query.cs:62`

- Steps (a): with two-file Shared, connection `a` commits and is interrupted while it waits for `_useLock` in the close of the call. Connection
  `b` writes. Then `a` writes document 200, which returns normally.
- Wrong (a): `a` still uses its old engine. It does not see the writes of `b`, and 200 is missing after a cold open. Expected: both are there.
- Steps and wrong (b): the interrupt hits `:186` after the mutex was taken. Nobody gives it back, and no other connection can write while that thread lives.
- Evidence: `lead/ZReviewB_Tests.cs`, `SharedCommitStale` and `SharedAdmission`, both reproduced by me; both controls without an interrupt pass
  (`lead/run4.log`). `Query.cs:62` is traced only.
- How rare: the tests hold `_useLock` for 200 ms. In 20 seconds without a held lock, 2,424 interrupts (two-file) and 2,518 (one-file)
  lost no acknowledged write (`lead/run5.log`). The two-file run ended early,
  after 18 seconds, because another thread waited 60 s for the writer mutex; that is #3218 or case (b), I did not tell them apart. By a strict reading of "realistic" this is medium; the effect decided it for me.
- Fix: `UninterruptedLock` for `_useLock` at all three places.

### 4. An interrupt during a page load makes other threads wait without a limit
**Medium** (the worst of the medium ones). `Engine/Disk/MemoryCache.cs:131` and `:116`; waiters at `MemoryCache.cs` `GetReadablePage` and `MemoryCache.Writable.cs:23`

- Steps: thread 1 has read a page and waits for the cache lock to publish it. It is interrupted there. The same happens if the read failed and the
  `catch` waits for that lock.
- Wrong: the page stays in state `Loading`. Every other thread that needs it, also one that was never interrupted, waits in `Monitor.Wait` without a
  limit; `TIMEOUT` does not apply. Only closing the engine ends it. Expected: only the interrupted call fails.
- Evidence: `ZLead_Tests.Page_load` and `Page_load_public` (`lead/run6.log`): `loading=1`, another query and another insert still wait after 10 s with
  a timeout of 2 s; the control passes. Without any lock held by the test, 7 threads got stuck there in both runs, among them the writer that nobody
  interrupted (`lead/run5.log`, "ZLEAD STUCK"). 5.0.21 had no such state (`ConcurrentDictionary.GetOrAdd`).
- Fix: take `_sync` with `UninterruptedLock` for the publication and in the `catch`.

### 5. An interrupted release loses a pin, a lease or a handle call
**Medium.** `Engine/Services/WalIndexService.Checkpoint.cs:55` (`UnpinSnapshot`), `Engine/Services/TransactionGate.cs:80` (`ExitReadLock`), `Engine/Structures/HandleCallLifetime.cs:47` (`HandleOperationRegistry.Exit`)

- Steps: dispose a reader, or end a handle call, while another thread holds the lock in question; interrupt the disposing thread.
- Wrong: the state already says "returned", so nobody tries again.
  - Pin: every later checkpoint is partial and the log no longer shrinks.
  - Lease: the gate counts a reader that is gone, and `Rebuild` times out.
  - Handle call: `LiteDatabase.Dispose` returns only after its limit of 10 s, and the file is still open afterwards. `LiteEngine.Dispose` has no limit
    here (`TransactionMonitor.DrainHandleCalls`) and does not return.
- Evidence: `ZReviewB_Tests` `Pin`, `Gate`, `HandleExit` with controls (`lead/run4.log`), my own `Reader_exit` and `Handle_exit` (`lead/zlead.log`), B-sol's test,
  and D-opus' tests P2 and P3 (`D-opus-repro.cs`; P3 is the `LiteEngine.Dispose` case, I checked it by trace only).
- Severity: D-opus says low because the locks are normally held for microseconds. I keep medium: a checkpoint holds the index lock through its syncs, so that wait is
  real, and leaked leases and pins also appeared without a held lock (`lead/run5.log`: 7 to 8 leases, 10 to 15 snapshots left).
- Same form, by reading only: `CollectionLock.cs:71,85`; `TransactionGate.ExitWriteLock`; `HandleCallLifetime.Exit`; `TransactionPageCleanup.cs:46`
  (skips the remaining releases); `DirectProcessHost.Maintain` (`_maintaining` stays true); `SharedEngine.EndAdmissions`; `LiteTransaction.Exit` (skips `ExitGuard`);
  `TryEnterTruncate` in `DiskService.Dispose` (the pools stay open).
- Fix: `UninterruptedLock` in each release, each release in its own `finally`, one test per release.

### 6. An interrupted open can make every later open of the file wait without a limit
**Medium.** `Client/Direct/DirectProcessHost.cs:180-187` (`Attach`, `Opening.Remove`)

- Steps: open 1 of a file fails (here: an injected I/O error) while open 2 of the same file already waits for it. Open 1 is interrupted as it waits for `Gate` in the `finally`.
- Wrong: `Opening` keeps the entry. Open 2 and a later open 3 still wait after 10 s. Expected: both open, as in the control.
- Evidence: `ZLead_Tests.Attach_exit_second_open_waits` (`lead/run8.log`). Without a waiting open 2 there is no harm, because the next open gets a new key (`Attach_exit`).
- Also: an interrupt at `lock (Gate)` in `:171` leaves the finished engine without an owner, with 2 open file handles (`Attach_publish`,
  `lead/run2.log`). The next open worked on Linux. On Windows it would probably be a sharing violation; not tested.
- Fix: `UninterruptedLock` for both, and close the engine if it could not be published.

### 7. An interrupt before the snapshot is pinned leaves the collection locked
**Medium.** `Engine/Services/SnapShot.cs:91-120` (constructor), `Engine/Services/Snapshot.Lifetime.cs:10`

- Steps: an insert waits for `PublicationLock` (or the index lock in `PinSnapshot`) and is interrupted.
- Wrong: the `catch` releases a pin that was never taken. That throws `KeyNotFoundException: The given key '0'`, which hides the real error and skips
  `ExitLock`. The collection stays locked: later inserts from other threads fail with "Collection 'rows' lock timeout". If version 0 is really pinned by
  another reader, that reader's pin is removed instead (by reading only).
- Evidence: `ZLead_Tests.Pin_never_taken` with control (`lead/run6.log`). The same exception appeared 8 times without a held lock (`lead/run5.log`).
- Fix: release the pin only if it was taken, and put `ExitLock` into a `finally`.

### 8. An interrupted `Dispose` returns while another thread's teardown still runs
**Medium.** `Engine/EngineState.cs:180-189` (`WaitForClose`), called at `:137`

- Steps: a read error makes thread T stop the engine. Another thread disposes the database and is interrupted while it waits for T. The application opens the file again and commits.
- Wrong: T then deletes the log by its path. After a crash, 1 of 2 documents is left. Expected: `Dispose` waits for the teardown.
- Evidence: `RevClose2_Tests.Interrupted_dispose_beside_a_failure_teardown` (`A-opus-repro/`), reproduced by me (`lead/run4.log`). It needs three rare
  conditions at once, so medium although a commit is lost. The deletion is a Unix problem; Windows was not run.
- By reading only: the `finally` in `RunClose` (`:153`) has the same weakness. `_closeFinished` is then never set, and a later `Dispose` waits without a limit.
- Fix: `UninterruptedLock`, repeat the wait after an interrupt and restore the interrupt at the end, as `StreamPool.WaitForOpens` does.

### 9. One interrupted commit or rollback stops the engine for all its users
**Medium.** `Engine/Services/TransactionService.cs:379-395` and the completion path behind it

- Steps: a commit waits for the header, the WAL writer or the sync of another commit and is interrupted. Also: a rollback at the gate, index or collection lock, or a checkpoint at `ExitExclusive`.
- Wrong: "Engine closed after a transaction completion failure" for every connection of the process, even if nothing was written yet. Expected: the interrupted call fails or finishes, the others go on.
- Evidence: `ZLead_Tests` `Rollback_exit`, `Exclusive_exit`, `Interrupted_commit` (`lead/zlead.log`). Without a held lock, the engine stopped after 4 interrupted writers (`lead/int.log`, TESTING build).
- Stopping is safe for the data, so this is about availability only.
- Fix: take the locks of a completion with `UninterruptedLock` and restore the interrupt afterwards.

### 10. A commit that the last `Dispose` overtakes reports a failed flush, but it is saved
**Medium.** `Engine/Disk/DiskService.CommitGroup.cs` (`FlushCommitGroup`, `_state.Validate()` after `FlushDevice`), `Engine/Services/WalCommitGroup.cs:170` (`AsWriteFailure`), `Engine/Engine/Transaction.cs:257`, `docs/migration-v6.md:503`

- Steps: one thread inserts in a loop into a database on a file; the main thread calls the last `Dispose()`. Open the file again.
- Wrong: the insert throws `IOException: WAL durable flush failed.` with `LiteException` 137 inside, but the device sync had succeeded and the document is saved.
  Expected: the commit reports success, or 137 with the message that a commit was running. `IOException` only for a real I/O error.
- Evidence: my program (`lead/commit-cut-off/`, `lead/run9.log`, Release builds): **120 of 120** rounds, autocommit and `BeginTrans`, on the head and on the base.
  Each time the error came from the check after the sync. No acknowledged write was lost.
- Why it is not covered by D-38(c): the decision allows the `IOException` of a *failed* sync, and `docs/direct-process-host.md` limits the unknown outcome to a commit that
  finds the engine gone *before* its sync. The changed row in the migration guide promises 137 and a rollback, so a `catch` for 137 misses this error, and a retry
  writes the data twice. If the owner reads D-38(c) more widely, only the wrong guide row is left (low).
- Test gap: the test for the 137 message reaches it only through an injected error in the log write, never through this ordinary case.
- Fix: after a successful sync, finish the commit also if the engine was closed by a `Dispose`. Before the sync, let the 137 through without the `IOException` and turn
  it into `CommitCutOff`. Correct the guide row.

### 11. A checkpoint sync that fails after the close began is not recorded
**Low** (harm only if the power also fails during that close). `Engine/EngineState.cs:277`, `Engine/Disk/DiskService.Checksums.cs:241`, `Engine/Engine/Transaction.cs:267`

- Steps: `DurableCommits = false`; the automatic checkpoint syncs the log while the last `Dispose` begins; the sync fails.
- Wrong: nothing records the failure. The close syncs the same handle again (4 syncs), writes 17 data pages and deletes the log; the insert reports success. Expected: write nothing more and keep the log.
- Evidence: `RevClose2_Tests.Close_does_not_go_on_after_a_failed_checkpoint_sync(logSync: true)` fails, `logSync: false` passes (`lead/run4.log`).
- Fix: record the `WriteFailure` before the writer lock is released, also when the engine is closing.

### 12. `DiskReader.Abandon` can close a stream that is already back in the pool
**Low, new in this PR.** `Engine/Disk/DiskReader.cs:107-134`, called from `Engine/Services/TransactionMonitor.cs:365`

- Steps: a call returns its streams to the pool but has not left yet. The close abandons its reader and closes those streams. The close checkpoint rents one.
- Wrong: "Cannot access a closed file", and the log stays behind (868,352 bytes). No loss; the next open recovers it.
- Evidence: `ZReviewB_Tests.PooledStreamClosed`, reproduced by me (`lead/run4.log`).
- Fix: one state with `CompareExchange` that decides once between "return" and "close".

### 13. The fault-point registry names the wrong test class
**Low.** `.github/safety/fault-points.json:2967` (`BeforeOpen`)

- Wrong: the entry says `Issue3208LateOpen_Tests` "interrupts the opening thread". No test there does. Expected: `Issue3208Interrupt_Tests.An_interrupted_open_does_not_keep_Dispose_waiting` is named.
- Evidence: I compared the entry with both classes. Fix: name that class for this part.


## 3. Questions for the lead

**The fixes for L1 and L2 (`f4606634d`, `15992ab07`)**
- The wait for a running log sync cannot form a circle, by trace: the holder of `_sync` needs only the WAL writer lock and leaves both before it stops the
  engine. A commit group exists only for file logs, so no caller's stream runs inside it. The closing thread takes `_sync` while it holds nothing of the writer.
- If that sync fails: the commit gets the `IOException` and no later sync starts. Its ticket stays pending, so the close neither truncates the log nor copies that commit.
  `RevClose2_Tests.Close_does_not_write_after_a_failed_sync` passes: 0 more syncs, 0 data pages.
- The author's tests detect a missing fix: D-sol removed the body of `WaitForSync`, then of `WaitForOpens`, and 4 tests failed each time.
- D-opus made 34 single product changes; 30 were caught by the matching test, 2 by other tests, and the last 2 change nothing because a second check gives the same result.
- What the new wait does not change: the commit in that sync is still reported as failed even if the sync succeeds (finding 10).
- The gap is that the rule about interrupts covers only the locks that this PR added. See findings 3 to 9.

**The older locks named by the author**

| Lock | Real? | Effect | Finding |
|---|---|---|---|
| `EngineState.RunClose` (`_closeGate`) | yes; the wait is reproduced, the `finally` is by reading | next database's log deleted; or endless wait | 8, medium |
| `TransactionGate.ExitReadLock` | yes, reproduced | lease lost, `Rebuild` times out | 5, medium |
| `DirectProcessHost.Attach` (`Opening.Remove`) | yes, reproduced, only if another open already waits | all later opens wait | 6, medium |
| `HandleCallLifetime`, `HandleOperationRegistry.Exit` | yes; the registry is reproduced, `HandleCallLifetime.Exit` is by reading | `Dispose` waits 10 s, file stays open | 5, medium |

**The author's failing Shared stress** ("Protected Shared storage validation timed out"): the cause is #3218. An interrupted waiter keeps the mutex. If all
connections are then disposed, the next open fails after 5 s with exactly this message; if one stays open, the next call fails after 60 s with "Database lock timeout when
entering in Shared native writer mode" (`ZLead_Tests.Shared_waiter`, `lead/zlead.log`). It is not a second defect.

**Windows Native AOT, `The_next_database_can_write_its_log_as_soon_as_Dispose_returned[1]`**: by reading, the test, not the product. `Thread.Interrupt()` always throws
`PlatformNotSupportedException` there (dotnet/runtime `release/10.0`, `Thread.NativeAot.Windows.cs:409`), so the test never reaches `engine.Dispose()`. The category
`runtime-thread-interrupt` in `LiteDB.AotTestHost/known-aot-differences.tsv` exists for this. `Issue3208Interrupt_Tests` calls it five times and needs the same treatment.
Not run on Windows.

## 4. Not findings
**Already gone at the top:** nothing, the head is the top.
**Known:** #3218, an interrupted Shared waiter keeps the mutex (see above).
**Rejected:** none. Changed severities: finding 3 raised from medium to high, D-opus' part of finding 5 raised from low to medium.
**No findings:** A-sol, C-sol and D-sol.

## 5. What nobody read or could not check
- Nothing ran on Windows, macOS, ARM64, 32-bit, .NET Framework or Native AOT. All runs were Linux x64, .NET 8 (some reviewers .NET 10).
- Not reproduced, only traced: the points marked "by reading" above.
- Finding 3 was not seen without a held lock.
- No full suite, benchmark or long stress, as ordered.
- D-opus' run of all `Issue3212` tests hit its time limit after 170 passes without a failure, so not each of them ran.
- Open, not reproduced (D-opus): `EnsureWriteAllowed` in `Checkpoint`, `Rebuild` and `Pragma` reads a thread slot that the close disposes. An `ObjectDisposedException` instead of 137 looks possible.
- Open, not reproduced (C-opus): a caller's own log stream whose `Write` disposes the database in the middle of a commit. The insert returned success, but the rows were missing in copies of the streams. Very contrived.
- `Issue3206_Tests.cs` belongs to dev #3207 and was not reviewed. The CI workflows, the safety registries and the fuzz changes were read by D-opus and D-sol, by most others only in part. ReproRunner and VectorCompatibility were read, not run.
