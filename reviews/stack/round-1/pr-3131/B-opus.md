# PR #3131, focus B (concurrency and lifetime): Opus reviewer

Base `d88022ca3`, head `6db558e2b`, top `67b60845d` (stack plus #3210). Runs on Linux x64, net8.0, Debug build of the top.

Findings: 0 critical, 0 high, 1 medium, 2 low.

## B-1 (medium): a writable open that races the last close of a read-only database runs without the exclusive lock

**Where.** Top: `LiteDB/Client/Direct/DirectProcessHost.cs:102` (used at line 110), with `LiteDB/Client/Shared/NativeAdmission.cs:130-149` and `NativeAdmission.Replacement.cs:15`.
Head: **not present**. There `NativeAdmission.Open` runs inside `lock (Gate)`. The defect came with `80d79558d` ("Shared linger S4: exclusive handoff to lingering peers"), a later PR of the stack. It is reported here because the file is in this focus area and the state at the top counts.

**What happens.**
1. Process A has the file open with `ReadOnly=true` (Direct). Its admission is a read-only descriptor with a *shared* Admission lock.
2. Thread 1 disposes that last read-only instance. Thread 2 opens the same file writable.
3. Thread 2 calls `OpenAdmission` before it takes the registry `Gate`. It finds the still registered entry and joins it. The match checks only `Shared`, `OneFile` and the path, not read-only against writable. `NeedsWritableLock` covers only `entry.Shared`.
4. Thread 1 finishes the close and removes the host. The entry survives, because thread 2 holds a reference.
5. Thread 2 gets `Gate`, finds no host and no opener, and builds a **writable** host on the read-only entry.

The writer then holds only the shared lock for its whole life. Every other process may open the file with `ReadOnly=true` next to it.

**Expected.** D-24: read-only Direct openers "are still refused while a writable Direct ... holds the file"; "writable Direct holds admission exclusively".

**Wrong result.** The other process reads a torn state without any error: one `FindAll()` returned documents of two different commits.

**Evidence, reproduced twice.**

*Two processes, public API only* (`B-opus-handoff-Program.cs.txt`, `B-opus-handoff.csproj.txt`, output in `B-opus-handoff-output.txt`). Each writer commit sets the same `v` in all 400 documents in one transaction, so a correct read has exactly one `v`.

    mode=control iterations=50 opened=50 first refusal: EX IOException: Database admission refused: another process holds ...
    iteration 69, writable open 67: another PROCESS opened ReadOnly next to the live writer
    child reads documents 1..100: OK
    writer committed v=1; child: (no read)
    writer committed v=2 + checkpoint; child: count=400 distinct v=2 [0..2] payload mismatch=0

Control (no racing close): the child was refused in 50 of 50 opens. With the race the child got in at writable open 85, 46 and 67 in three runs. In the first two runs the child had cached all pages before the checkpoint and showed only the old, consistent state. The torn read appears when a checkpoint falls between its page reads.

*In one process* (`B-opus-ReadOnlyAdmissionHandoff_Tests.cs`): after each successful writable open the test tries the lock that a read-only open of another process takes. It must be refused.

    iterations 2096, writable opened 1562, refused 534, writer without exclusive admission 141 (first at 0)

**Confidence.** Reproduced (lock state and torn read). Severity is medium because it needs a race inside one process and a read-only open from another process. It would be high if two processes hit the race at the same time: by the trace both would then write with a shared lock. I did not test that.

**Same cause, traced only.**
- A read-only open that joins a closing *writable* entry keeps the exclusive lock, so read-only opens of other processes are refused.
- An entry that becomes `Faulted` between line 102 and line 110 is not checked again.

**Fix.** In `Attach`, when neither a host nor an opener exists and `first` joined an existing entry, dispose it and call `NativeAdmission.Open` again inside `Gate`, as the head did. As a second guard, do not build a writable host on an admission whose file is read-only.

## B-2 (low): one database that was not disposed leaves a 20 ms timer running for the life of the process

**Where.** `LiteDB/Client/Direct/DirectFacadeLifetime.cs:13,21-26` at head, `:13,23-29` at top.
**What happens.** The first time the finalizer queues an abandoned `LiteDatabase`, the static `Reaper` timer is created with a period of 20 ms. Nothing ever stops it, so the process wakes 50 times a second until it exits, also when no database is open.
**Expected.** Work only while abandoned cleanup is pending.
**Confidence.** Traced, not measured.
**Fix.** Use a one-shot timer that the enqueue arms, and re-arm it only while `_pending` is not empty.

## B-3 (low): group-commit.md describes a lock order that the code does not have

**Where.** `docs/group-commit.md:17-18` at head, `:18` at top; code `WalCommitGroup.CaptureDependency` (`WalCommitGroup.cs:56` at head, `:59` at top).
**What happens.** The document says the capture "holds the index lock and then the WAL writer monitor, so the ticket covers every pending version". The code reads the ticket with `Interlocked.Read` and takes no writer monitor. The comment in the code gives the correct reason: `Append` returns before the version is confirmed under the index lock.
**Effect.** No runtime effect. The stated proof of a durability rule names a lock that is not held.
**Confidence.** Traced.
**Fix.** Put the reason from the code comment into the document.

## Already gone at the top

None found.

## Checked, no defect found

By reading, not by test, unless stated:
- Group commit: ticket and publication order, read version limit, failure of a group, stop after a failed sync, leader/follower hand-over, lock order of header, index, writer and group.
- Pending commits keep their admission, so a checkpoint cannot truncate the log under them. Progress of a checkpoint when syncs are slow.
- Transaction gate, leases (returned once only), call counting and cut-off by a close (#3210), explicit transaction handles and the bounded close.
- Direct host: several instances on one file, last close, failed open, recursive open, abandoned instances.
- Commit that fails because the last `Dispose` runs under it: this is the documented behaviour (D-38).

## Read

At the top, in full: `Client/Direct/*`; `NativeAdmission*` , `DatabaseFileLock`, `DatabasePathLock`, `DatabaseLockFile`, `DatabaseFileIdentity`, `ReadOnlyReplacementFence`, `SharedLockFile`, `SharedNamedMutexWait`; `LiteEngine`, `EngineState`, `DisposeElection`, `TransactionContext`; engine parts DirectHost, Transaction, TransactionCompletionGuard, TransactionHandle, Rebuild, Recovery, Query, Pragma, Sequence; `WalCommitGroup`, `TransactionService*`, `TransactionMonitor*`, `TransactionRegistry`, `TransactionGate`, `TransactionLease`, `HandleCallLifetime`, `CollectionLock`, `LockService`, `CheckpointBackoff`, `WalIndexService*`, `RebuildService`; `QueryExecutor`; the disk service and stream files; `TransactionHandles`, `NativeFileSync`.
In part: `SnapShot`, `SharedExclusiveRequest`, `LiteTransaction`, `TransactionWaitBudget`, `docs/group-commit.md`, `docs/direct-process-host.md`, `docs/v6-decisions.md`.
At the head: `DirectProcessHost` Attach/Release, `DirectFacadeLifetime`, `CheckpointBackoff`, `CaptureDependency`.

## Not read

`DatabaseVolumePolicy`, `DatabaseUnixNative`/`Bindings`, `AdmissionDirectory`, `HeaderJournal*`, WAL retirement and checksum details, `MemoryCache`/`PageFramePool`, the Shared engine, and most existing tests.

## Could not check

- Windows and macOS: B-1 was run on Linux only. The faulty code in `Attach` is not platform specific, but I did not check what the Windows locks do.
- `fork`, hard links, and renaming or replacing a live file: read only, no test.
- Power loss and failed syncs: read only, no test.
- The existing test suite was not run (review rules).
