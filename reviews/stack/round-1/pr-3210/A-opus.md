# PR 3210, focus A (a close while work runs), Opus

Base d178ff7d2. Head = top of the stack = 15992ab07, so every head position is also the top position.
Merge of dev #3207 left out. Repro sources: `A-opus-repro/` next to this file.

| # | Severity | Finding | Confidence |
|---|---|---|---|
| 1 | high | `new LiteDatabase(stream)`: Dispose beside a running call loses acknowledged commits, or leaves a stream that cannot be opened again | reproduced |
| 2 | high (not caused by this PR) | The same stream database cannot be opened after a process kill if a result was open while commits checkpointed | reproduced |
| 3 | medium | An interrupted `Dispose` leaves while another thread's failure teardown still runs; that teardown deletes the next database's log | reproduced |
| 4 | low | A checkpoint sync that fails after the close began is not recorded; the close syncs and writes again on the failed handles and deletes the log | reproduced |

## 1. LiteDatabase(Stream): Dispose beside a running call loses acknowledged commits, or makes the stream unusable

**Severity: high. Confidence: reproduced with the public API only.**

Where: `LiteDB/Engine/Services/TransactionMonitor.cs:355-367` (Dispose leaves a running call its snapshot pin),
`LiteDB/Engine/Services/WalIndexService.Checkpoint.cs:223-224` and `:261` (target and obsolete frames follow the pins),
`LiteDB/Engine/LiteEngine.cs:329` (close checkpoint), `LiteDB/Engine/EngineSettings.cs:430` (engine-owned in-memory log).

Steps:
1. `var db = new LiteDatabase(stream)` with no log stream. The WAL is then in memory and belongs to the engine.
2. Thread T runs a call that lasts more than 10 ms after the Dispose without reading a page. Example:
   `col("c").Insert(lazyDocuments)` whose sequence waits for its next document (network, parser, slow callback).
3. The main thread inserts into another collection. Each `Insert` returns.
4. The main thread calls `db.Dispose()`. It returns without an error. Open the same stream again.

Trace: `TransactionMonitor.Dispose` now only cuts T off, so T keeps its lease and its snapshot pin. The close checkpoint
waits 10 ms for exclusive access, does not get it, and does a partial checkpoint up to T's old snapshot only. For a file
that is fine, because the log stays. For a stream database the log is dropped with the engine, and with it every commit
after T's snapshot. If the log held superseded frames, the partial checkpoint also writes a retirement root into page 0 of
the caller's stream (`CompletePartialCheckpoint`). That root points into the dropped log, so the next open throws.

Result (`stream-close.cs`, 1 or 50 acknowledged inserts after T's snapshot, plus 1 document from before):

| Build | 1 commit | 50 commits |
|---|---|---|
| base | 2 of 2 documents | `PageChecksumException: Checksum mismatch in Log file at position 827392` on open |
| **head** | **1 of 2: the acknowledged commit is gone, no error** | same exception on open |
| 5.0.21 | 1 of 2 | opens, 1 of 51 |

- The silent loss is new in this PR: the base released the pins of running calls before the checkpoint.
- The unusable stream is older than the PR, but the PR and D-38 say that such a Dispose harms only the running call.
- `RevCloseStream_Tests.cs` shows the unusable stream also for a `FileStream`, and shows that a database opened by path is fine
  (50 of 50, from the log).
- A short call beside the Dispose does no harm: it ends within the 10 ms. A loop of 9502 closes beside single inserts lost
  nothing at the head (base: 1188 of 1418 streams could not be opened).

Expected: every commit acknowledged before `Dispose` is in the stream, and the stream opens.

Proposed fix: when the engine closes and its log is engine-owned and volatile, checkpoint up to the current version
whatever local snapshots are pinned, and write no retirement root. The calls that hold those pins are cut off and their
readers abandoned, so nobody reads an old version any more. Add the test for `MemoryStream` and `FileStream`.

## 2. LiteDatabase(Stream): not openable after a process kill if a result was open during commits

**Severity: high. Confidence: reproduced. Not caused by this PR (same at the base); reported because it exists at the top and shares
the cause of finding 1.**

Where: `LiteDB/Engine/Services/WalIndexService.Checkpoint.cs:261-300`, `LiteDB/Engine/Disk/DiskService.Retirement.cs` (`CompletePartialCheckpoint`).

Steps (`stream-kill.cs`): open `new LiteDatabase(new FileStream(...))`, insert 500 documents, keep one `ExecuteReader()` result open,
update 5 documents in a loop for 6 seconds on another thread, kill the process. Every commit checkpoints into the
stream (`CheckpointEachCommit`); with the open result those are partial checkpoints, which publish the retirement root of
the in-memory log.

Result at head and base: `PageChecksumException: Checksum mismatch in Log file at position 415039488`, both by stream and by path. 5.0.21 opens the
file, but without the 500 documents. A run with only 200 updates opened at the head: the back-off had not yet allowed a second waiting checkpoint.
A copy of a `MemoryStream` taken in the same state (`CheckpointSize = 5`) also cannot be opened.

Expected: without a log, the stream opens at its last checkpoint.

Proposed fix: never retire frames (no `PrepareRetirement`) while the log is engine-owned and volatile; or free the slots in memory only,
since recovery never reads such a log.

## 3. An interrupted Dispose returns while another thread's failure teardown still runs

**Severity: medium (acknowledged commits lost, but several rare conditions must meet). Confidence: reproduced with test hooks.
The code is older than the PR; the PR's rule in `docs/rules/storage-ownership.md` (a lock in a close must not throw when interrupted) misses it.**

Where: `LiteDB/Engine/EngineState.cs:180-189` (`WaitForClose`), called from `RunClose` at `:137`; `LiteDB/Client/Direct/DirectProcessHost.cs`, `CloseFinal`.

Steps:
1. A read fails with an I/O error on thread T. T stops the engine and runs the teardown. The log is empty, so T has decided to delete it.
2. Another thread with a pending `Thread.Interrupt` disposes the database. `RunClose` finds T's teardown and waits in `Monitor.Wait(_closeGate)`,
   which throws `ThreadInterruptedException`.
3. The `finally` of `CloseFinal` removes the host and releases the file admission, although T still owns the files.
4. The application opens the file again and commits. T then deletes the log by its path.

Test `RevClose2_Tests.Interrupted_dispose_beside_a_failure_teardown`, output:
```
Dispose returned while teardown runs: True, ThreadInterruptedException
log after the next database's commit: True 24576
log after the old teardown ended: False
rows after a crash: 1 of 2
```
The commit is lost if the process ends before the next checkpoint. The window for the deletion is short. It is a
Unix problem: the open log cannot be deleted on Windows (not run there); there the next database can instead meet the old writer.

Expected: `Dispose` waits for the teardown and restores the interrupt afterwards, as `StreamPool.WaitForOpens` does.

Proposed fix: take `_closeGate` with `UninterruptedLock` and repeat `Monitor.Wait` after an interrupt, then restore it.

## 4. A checkpoint sync that fails after the close began is not recorded, and the close goes on

**Severity: low (harm only if the power also fails during that close). Confidence: reproduced. Same mechanism at the base; there the
committing caller at least got the error.**

Where: `LiteDB/Engine/EngineState.cs:277` (`BeginStop` declines on a disposed engine), `LiteDB/Engine/Disk/DiskService.Checksums.cs:241` (`BeginCheckpointStop`
records nothing), `LiteDB/Engine/Engine/Transaction.cs:267` (the error is now swallowed), `LiteDB/Engine/LiteEngine.cs:322-329` (the check that finds no failure).

Steps: with `DurableCommits = false`, a commit starts the automatic checkpoint. Its WAL sync is running when another thread begins the last `Dispose`. The sync fails (EIO).
The failure is recorded nowhere, so `CloseOwned` starts its own checkpoint: it syncs the same handle again, overwrites the data file and deletes the log.

Test `RevClose2_Tests.Close_does_not_go_on_after_a_failed_checkpoint_sync(logSync: true)`, output:
```
insert: ok; recorded: ; after the failed sync: syncs 4, data pages 17, log exists False
```
After a failed fsync, Linux can report the next one as successful although the log frames never reached the device. A power loss while the data
file is overwritten then has no valid redo. The comment in `CloseOwned` and `docs/storage-stack-safety.md` promise that nothing is written or synced after a failure.
A failed sync of the data file in the same place did not go on (same test, `logSync: false`), and neither did a failed commit sync that had already returned to its caller.

Expected: the close writes nothing more and keeps the log.

Proposed fix: let `BeginCheckpointStop` (and `WalCommitGroup.BeginStop`, `WriteLogDisk`) record the `WriteFailure` before the writer lock is
released also when the engine is already closing. `CloseOwned` and `RequireNoWriteFailure` then refuse by themselves.

## Already gone at the top
Nothing: the head is the top.

## Checked and found correct
- Empty-log deletion against a commit that passed its last check: `IsLogEmpty` waits for the writer, and later batches are refused.
- Group commit against the close: no acknowledgement after the close began without a sync that covers it; followers get an `IOException`;
  `WaitForSync` cannot deadlock with the writer, header or index lock on the paths I followed.
- Late opens of the data file, the log and the sort file; the writer published while the pool closes.
- Database opened by path, last Dispose beside a running call: the partial close checkpoint keeps the log and the next open has everything.
- Messages: "rolled back" is never said for a commit that had begun; 137 from the check at the start of a batch is only thrown when nothing was confirmed.
- `Checkpoint` and `Rebuild` overtaken by a Dispose, and the election of the final close.

## Read
Full diff of `LiteDB/Engine/{Disk,Engine,Services,Structures,Query}`, `EngineState`, `LiteEngine`, `LiteDatabase`, `Client/Direct`, `Client/Transactions`,
`Client/Shared`, the docs, and the Issue3208 LastClose, LateOpen, Maintenance, Model, Endings and Interrupt tests; with them the
checkpoint, WAL write, group commit, retirement and header journal code around it.

## Not read
The `SystemCollections` diff, the CI, fuzz, repro and stress project changes, `Issue3212_Tests`, `Issue3208SharedWrite_Tests`, `Issue3208SystemQuery_Tests`, `Issue3208_Tests.cs`.
Shared mode only as far as its Dispose reaches the engine close.

## Could not check
Windows and macOS behaviour (sharing violations, deletion of open files), real device sync failures and power loss (simulated errors only),
ARM64. No existing test suite was run.
