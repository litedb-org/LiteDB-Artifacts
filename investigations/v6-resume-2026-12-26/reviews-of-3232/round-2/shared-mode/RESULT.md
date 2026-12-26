# Review round 2 of PR #3232: shared mode and concurrency

Heads: reviewed at `9fb89093f`, every repro run again at `9b233a86e`. Base for comparison: `af3112b2b`. Linux x64, .NET 10.
Four Opus 5.6 reviewers (opening, running Shared mode, handles and locks, dispose and teardown). The lead ran every repro again. The gpt-6.1-sol half of the method was not available.

**Verdict: not clean. 5 high, 6 medium, 6 low.** A seventh medium one was fixed in the meantime by `846b4784a`.
None of the high ones was introduced by this PR.

| | Severity | Finding | Where (at `9b233a86e`) |
|---|---|---|---|
| H1 | high | `Dispose` beside a running call loses acknowledged commits of an encrypted stream database without a log stream | `Engine/Disk/DiskReader.cs:139` (`Abandon`), called at `Engine/Services/TransactionMonitor.cs:369` |
| H2 | high | Small reads in a process miss an acknowledged commit until the next write | `Client/Shared/SharedEngine.Query.cs:284`, `SharedProtectedSnapshot.Take` |
| H3 | high | With several reading threads on one connection, its writes starve while another process commits, up to a lock timeout | `Client/Shared/SharedEngine.Waiters.cs:139`, called at `SharedEngine.Readers.cs:150` |
| H4 | high | In a transaction, deleting or updating a document that an open scan has not reached yet stops the engine or cuts the scan short | `Engine/Services/IndexService.cs:398` (`FindAll`), same pattern in `IndexRange`, `IndexNotEquals`, `IndexLike` |
| H5 | high | A read-only account that opens first creates `-shm` and locks the owner out of Shared mode | `Client/Shared/SharedRangeLocks.cs:32` |
| M1 | medium | A second account that writes or rebuilds first locks the owner out (owner not in the file's group, or access by access list) | `Client/Shared/DatabaseFileRights.cs:85` |
| M2 | medium | The default read-only Shared open fails on a read-only file system, against the migration guide | `Client/Shared/DatabaseLockFile.cs:79` |
| M3 | medium | An interrupt at the start of a handle call leaves its lease, collection lock and pin until the database is disposed | `Client/Transactions/LiteTransaction.cs:94` and its `catch` |
| M4 | medium | Shared: an ordinary reader that ends inside a handle's input rolls the transaction back | `Engine/Engine/TransactionHandle.cs:78` |
| M5 | medium | Direct: an interrupt during the first commits after an open stops the engine for every user of the file | `Engine/Disk/DiskService.CommitGroup.cs:42` (`_writer.Value`) |
| M6 | medium | `shared linger=0;durable commits=false`: the last `Dispose` leaves the whole log if the writing thread has ended | `Client/Shared/SharedEngine.Readers.cs:252` |

## High

### H1. `Dispose` beside a running call loses commits of an encrypted stream database
- Steps: engine on a `MemoryStream` with a password and no log stream; four threads insert; another thread disposes; open the stream again.
- Wrong: documents whose insert returned are missing, without an error. Unforced: 4 of 286 and 5 of 42 lost in the two lead runs (`9b233a86e`, `0fcac9cf8`). Control without password: 0 of 106,355.
- Cause: the ending call has already given its streams back to the pool; `Abandon` closes them there; the final checkpoint fails on a closed stream and the log is only in memory.
- **This corrects round 1.** It is #3210 finding 12, listed in #3226 as low with "nothing is lost". That holds for files only.
- Test `ReviewD_AbandonedReaderInPool_Tests`. Trial fix `H1.diff`: test passes, 3 stress runs with 73,907 inserts lost nothing.

### H2. Reads miss an acknowledged commit
- Cause: a read inside a writer tenure parks its snapshot. Later commits of that tenure that are not published as durable change none of the values `Take` compares. If the tenure ends without repair, the old snapshot is served to every small read of the process.
- (a) `durable commits=false`: insert 1, read, insert 2, `BeginTrans`, thread ends. Reads return [1]. Public API only (`programs/shared`, `parked`). Three controls return [1,2].
- (b) Default settings on storage that cannot sync its directory: insert, read, insert, wait 100 ms, read returns [1]. The storage is simulated with the test hook (EINVAL). By reading, the 100 ms idle end of this PR makes this case reachable without a second writer.
- Other processes read correctly. Test `ReviewB_ParkedSnapshot_Tests`. Trial fix `H2-H3.diff` (do not park while a tenure is live): (a) and (b) pass.

### H3. A connection's writes starve
- Steps: default settings, one `LiteDatabase` with 8 threads doing `FindById` and one that writes every 20 ms; another process commits about every millisecond.
- Wrong (lead runs, TIMEOUT 10 s): one write waited 10 s and failed with `LOCK_TIMEOUT` ("Shared pin waiters"), 15 and 16 writes in 12 s. One reader thread: longest write 46 ms. No other process: 80 ms.
- The reviewer also measured the default 60 s TIMEOUT: one failed write after 60 s, 11 writes in 75 s; and 6.6 s with 4 readers and a peer that commits every 10 ms.
- Cause: a new pin waits until no thread of the connection waits for the mutex, but cold reads keep arriving.
- Trial fix `H2-H3.diff` (wait only for those already waiting): 127 writes, longest 190 ms, no error.

### H4. Changing documents ahead of an open scan in a transaction
- Steps: a transaction (`BeginTrans` or a handle) has written to a collection. A loop over a query of it deletes a document that comes later, for example to remove duplicates.
- Wrong: "invalid segment position in index footer". In Direct the engine stops for every connection of the process and the transaction is lost; committed rows are intact after reopening. Updating the scanned index field ahead: no error, but the scan ends early (2 of 200 documents) and the commit succeeds.
- Without an earlier write in the transaction the same loop is correct.
- **Not a regression:** 5.0.21 behaves the same (run by the lead). #3197 fixed only the document just returned.
- Test `ScanAheadImpact_Tests.Dedupe`; `ScanAhead_Tests` only prints. Proposed, not tried: on a write snapshot, seek again from the last key and position if nodes were deleted during the yield.

### H5. A read-only account locks the owner out
- Steps: `t.db` is 0644, its directory is writable for the group, and there is no `-shm` yet. A monitoring account of the group opens `connection=shared;readonly=true` first.
- Wrong: it creates `-shm` as its own 0644 file. Every later writable Shared open of the owner is denied until somebody deletes `-shm`. D-41 says such an account never gets `-shm`.
- Control: if the owner opens first, everything works. Script `rights.sh` (two real accounts). Proposed, not tried: do not create `-shm` when the account may not write the data file; take the protected reads.

## Medium
- **M1.** `rights.sh` (T2), `acl.sh`. With access by an access list, a `Rebuild()` by the second account leaves the database itself 0600 for that account. In the base it was 0644, so the owner could still read it; the owner could not write in either.
- **M2.** `t3.sh` (T4), a real read-only bind mount: "native error 30". The error number is only in `Data`, so the fallback is not taken. `shared one file=false` works.
- **M3.** `HandleEntryInterrupt_Tests`: forced for insert, commit and rollback; unforced after 20 s of interrupts leases are left. Needs two handles in use at once. Proposed: `UninterruptedLock` there, and roll back a transaction that is still active in the `catch` of `Enter`.
- **M4.** `ReaderEndInHandle_Tests`: the reader was opened before the handle, holds more than 100 documents and is the input of the handle's insert. Direct works. The guard compares owner tokens, which a Shared read snapshot shares with the handle's engine; compare the engine instead.
- **M5.** `ReviewD_InterruptedFirstCommit_Tests`. Trial fix `M5.diff` (use `this.WalWriter`): passes.
- **M6.** `programs/walleft`: 20 of 20, controls 0 of 20. A copy of the bare `.db` misses every commit; with `-log` nothing is lost. The end of an idle pin counts as abandoned because its thread is gone.

## Low
- **L1.** After a closed database file was replaced, other processes are refused with "identity/namespace mismatch" while the first one lingers (1 s by default). `linger.sh`.
- **L2.** An open behind a hung owner of the bootstrap mutex waits without limit while an attached process writes: 23.6 s with TIMEOUT 3 s. New in this PR; the hang was forced. `SharedOpenWait.Expired`, `wait.sh`.
- **L3.** The marker of an interrupted rebuild keeps the umask, so with umask 077 another account cannot recover. `marker.sh`.
- **L4.** After a writer was killed, a read can use up the abandoned signal, and the next write fails once. Forced only, expected on Windows, never seen in 356 kills on Linux. Lowered from medium: one failed write that changed nothing. `ReviewB_Abandonment_Tests`.
- **L5.** The timeout message of the writer turnstile names the rest of the budget instead of TIMEOUT. `SharedMutexTurnstile.cs`. Seen by the reviewer.
- **L6.** Two-file Shared: `Dispose` on an interrupted thread throws and swallows the interrupt. `SharedEngine.Coordination.cs:109`, `ReviewD_InterruptedDispose_Tests`.

## Fixed in the meantime
- An interrupt at the end of a writer request kept the writer mutex. `ReviewD_InterruptedRequestEnd_Tests` fails at `0fcac9cf8` and passes at `9b233a86e` (`846b4784a`).

## Not proven, for information
- `BeginTransaction` during `Rebuild` on the same connection threw `ArgumentException` or `ObjectDisposedException` in a stress run. No small repro.
- Documentation, by reading: a process paused while it waits for the writer also blocks everyone; `docs/shared-one-file-ownership.md` names only the holder.

## Round 1 findings
- The original failing tests of #3131, #3132, #3146, #3147, #3174 and #3210 ran at `0fcac9cf8`: 65 of 77 pass. The 12 that fail:
  - 8 belong to findings rated low in round 1 and left open on purpose; one of them is H1 above.
  - 1 (`Close_does_not_go_on_after_a_failed_checkpoint_sync`, log sync) is low finding 11 of #3210.
  - 3 are tests that no longer fit the code: two read a private field whose type changed, one expects a release to throw on an interrupt, which it no longer does.
- Every high and medium finding with such a test is fixed on Linux. Shipped tests of the area at `0fcac9cf8`: no failure caused by the product (4 need a non-root account and pass there).
- Not checked: the Windows wake event with two accounts, the container accounts and a suspended writer have no original test here; for these only the shipped tests ran, and nothing ran on Windows.

## Not checked
Windows, macOS, ARM64, .NET Framework, .NET 8, Native AOT, real power loss. Full suites were not run.

## Commits added during the review (`0fcac9cf8..9b233a86e`)
Read by the lead for the shared mode parts (new index lock, waits, timers, coordination file on a full disk, log rights, sort file): no finding. The new `ReadWriteLock` also ran under load, 3 or 8 threads with and without constant interrupts, 12 s each: no exclusion error, nobody stuck. The LINQ and mapping commits were not read.
