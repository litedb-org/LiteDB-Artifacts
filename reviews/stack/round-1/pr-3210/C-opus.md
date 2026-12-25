# PR 3210, focus C (what a library user sees), Opus reviewer

Base d178ff7d2, head and top of the stack 15992ab07. One finding: 1 medium.

## 1. A write that the last Direct `Dispose` overtakes fails with "WAL durable flush failed" although the sync worked and the write is saved

**Severity:** medium. **Confidence:** reproduced.

**Where** (head = top of the stack):
- `LiteDB/Engine/Disk/DiskService.CommitGroup.cs:78`: `_state.Validate()` directly *after* the successful `NativeFileSync.FlushDevice`
- `LiteDB/Engine/Services/WalCommitGroup.cs:103` (and the later `Validate` calls in `EnsureDurable`), and `AsWriteFailure` in the same file, which wraps every exception into an `IOException`
- `LiteDB/Engine/Engine/Transaction.cs:257`: `CommitCutOff` is only used when the error is not an `IOException`
- `docs/migration-v6.md:503`

**Steps:** a Direct database on a file. Thread A inserts in a loop (autocommit, or `BeginTrans`/`Insert`/`Commit`). The
main thread calls `Dispose()` after a few milliseconds, as an application does at shutdown. No other database on the file is open.

**Wrong result:** thread A gets `IOException: WAL durable flush failed.` with `LiteException` 137 inside. No flush failed.
After reopening the file, the document of the "failed" write is there:

| Run | `Dispose` calls that hit the writer | `IOException`, and the write was saved |
|---|---|---|
| autocommit | 42 | 40 |
| `BeginTrans`/`Commit` | 45 | 44 |

So this is the normal result of the race, not a rare one. A second run printed the inner stack: in 19 of the 22 autocommit
cases with this `IOException`, the check that threw was the one in `FlushCommitGroup`, after the device sync had returned.
In the other 3 it was `EnsureDurable` line 103, before the sync.

**Why it matters**
- The migration guide row (changed by this PR) says such a call throws `LiteException` 137, its uncommitted work is rolled
  back, and "change the `catch`". An application that does this
  (`catch (LiteException e) when (e.ErrorCode == 137)`) gets an unhandled `IOException` on its worker thread at shutdown.
- The message reports a disk failure that did not happen, and an application that retries after reopening writes the data twice
  (or gets a duplicate key).
- The useful message that this PR adds (`CommitCutOff`: "Reopen the database to see whether the commit was saved") never
  appeared in the runs on a plain file. It appeared only with a password.

**Against the settled decision:** D-38(c) allows an unknown outcome, reported as "the `IOException` of a *failed* sync" or 137.
`docs/direct-process-host.md` limits this to a commit that finds the engine gone *before* its device sync. Here no sync failed,
and mostly the sync had already succeeded. The wrapping itself is older than this PR (same code at the base). What is new is
the promise, the documentation, and the close that now waits for this very sync (`WaitForSync`) and lets it be reported as failed.
If the `IOException` is judged to be covered by D-38(c), what is left is the wrong guide row (low).

**Expected:** a commit whose sync succeeded returns success. One that was stopped before its sync throws 137 with the
`CommitCutOff` message. An `IOException` only for a real I/O error.

**Fix:** in `EnsureDurable`/`FlushCommitGroup`, tell "closed by Dispose" (`_state.ClosedByDispose`) from "stopped by a failure":
after a successful sync finish the commit (including the directory sync, if one is due); before it let the 137 of `Validate`
through unwrapped and have `CommitAndReleaseTransaction` turn it into `CommitCutOff` (today `ClosedUnderCall` skips a 137).
Also say in the migration row that a *commit* running at the last `Dispose` can be saved and is not simply rolled back.

**Test gap that hides it:** `A_commit_that_fails_because_the_last_database_closes_says_that_it_was_running` reaches the 137
message only through an injected `InvalidOperationException` in the log write. The crash points `wal-before-durable-flush`
and `wal-after-durable-flush` exist and would cover both sides of the real race.

**Evidence:** small console program against a Release net8.0 build of the head: one writer thread, `Dispose` after 0 to 4 ms, reopen, compare.

## Already gone at the top

Nothing (head and top are the same commit).

## What was run (Linux, .NET 10, Release build of the head)

No acknowledged write was lost, no uncommitted write appeared, no reopen failed, and `Dispose` itself never threw in:
- Direct: 4 writers and `Dispose`, with one and with two databases on the file, and with a password. The other database always went on.
- Shared: the same with linger, without linger, and with `shared one file=false`.
- Caller streams (memory, file stream, memory with own log): one writer and `Dispose`.

Single scenarios, Direct and Shared, most of them also on 5.0.21: use after `Dispose`; `Dispose` in a
`foreach`, with an open reader, in a lazy insert, in a transaction, on the same and on another thread; `BeginTrans`/`Commit`/
`Rollback` from the wrong thread; transaction handles; a blocked writer; user exceptions and duplicate keys; system
collections in and out of transactions; read-only databases. No difference that breaks a valid 5.0.21 program was found.

## Read

- The product code of the diff in `LiteDB/`: client (`LiteDatabase`, `SharedEngine*`, `SharedConnectionLease`), Direct host and
  facade lifetime, transactions, monitor, query executor, system collections, stream pool, disk, commit group, `LiteException`.
  `SharedMutexOwner`, `SharedMutexPin` and `SharedEngine.Parking` only in part.
- The changed documentation: direct host, explicit transactions, transaction handles, migration guide, release notes, D-38, shared `Dispose`.

## Not read or only in part

- Tests: only the names and parts of the Issue3208 and Issue3212 tests, and `WindowsSharing.cs`. Tools and fuzz changes only briefly.
- Left out as asked: the part from #3207.

## Could not be checked

- Windows was not run. By reading: `Dispose` waits for running opens and for the running sync, reader handles share
  read/write, and a log that cannot be deleted is left without an error.
- .NET Framework was not run. The PR's own test suite was not run.
- 5.0.21 is no baseline for the race in finding 1: the test process crashed there ("discarded page must be writable", thrown in a finalizer).
- Seen, not filed: a caller's log stream whose own `Write` disposes the database in the middle of a commit. The insert returned
  success, but the rows were missing when copies of the streams were opened. Very contrived; not compared with the base and not traced.
