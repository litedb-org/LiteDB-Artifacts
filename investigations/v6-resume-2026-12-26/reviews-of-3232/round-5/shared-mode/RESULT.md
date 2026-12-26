# Review round 5 of PR 3232, shared mode and concurrency

Reviewed: `0448849f1...aab53fe11` (library, tests, docs). .NET 10, Linux x64.
Verdict: **0 high, 3 medium, 7 low.** The round 4 findings are fixed: its group, Dispose and system tests pass (36 of 36); its file, group and model tests were taken into the suite by the author. Of the 89 tests of rounds 2 and 3, 88 pass; the other one is the documented `TopKNear` limit.
None of the three medium ones comes from the round 4 fixes; they are cases those do not reach. All need a disk error and a later power loss. The device was simulated.

## Medium (each reproduced by the lead, with controls that pass)
**M1. A checkpoint can finish on top of the lost frames of a running grouped sync.** `DiskService.UnsyncedFiles.cs:50-59`
- The group's sync took the error but has not set `Failed` yet. The checkpoint's own syncs succeed and make the journal footer durable. The frames are written again later, but only into the cache.
- After a power loss the database does not open (`PageChecksumException`).
- Second way: `LogSynced` in state `Captured` drops `_groupSlots`. If the device call starts after that and takes the error of a later sync, `Checkpoint()` even reports success.
- Window: the commit must stall for one or two syncs (milliseconds), and the power loss must come before the next log sync or OS writeback (about 30 s by default on Linux). Random model: 8 of 6000 runs.
- Fix: `LogSynced` waits while the state is `Running`; in `Captured` it keeps an empty set and moves `_groupBase`. Waiting only before the root write is not enough (reviewer tried it).
- This changes back what 98f515c11 did. Two tests hold the device call past the checkpoint and have to change: `Barrier_succeeds_while_the_grouped_sync_fails(True, False)` and `GroupCommitJournalAuthority_Tests(durable: True)`.
- Test: `ReviewB5_Group_Tests`, cases `late` and `captured: True`.

**M2. A commit is reported as saved although the close checkpoint of a Dispose got the error of its frames.** `WalCommitGroup.cs:151`, `EngineState.cs:279`
- A closing engine records no stop, so `ThrowIfStopped` passes. Dispose reports nothing either. After a power loss the commit is missing.
- It needs the commit and the Dispose in a sync at the same time. Older than the round 4 fixes.
- Fix: remember that a log sync failed; `EnsureDurable` then refuses. Test: `ReviewB5_Group_Tests`, case `dispose`.

**M3. `new LiteDatabase(FileStream)` without a log stream: the pages of a failed checkpoint are not written again.** `DiskService.cs:368`, comment at `DiskService.UnsyncedFiles.cs:183`
- The log is in memory there and goes with the engine, so "still in the log" is not true. Only page 0 is written again.
- One failed sync, a reopen, one more saved insert, then a power loss at any later time: "Checksum mismatch in Data file at position 204800". No short window.
- Medium, because this mode has no journal, so a power loss during a checkpoint can damage the file anyway.
- Fix: with `LogIsVolatile`, write the whole data file again after a failed sync. Test: `ReviewAFiles_Tests.Stream_database_after_a_failed_checkpoint`.

## Low
1. `DiskService.TrailingPages.cs:36`: 5.x log with a torn last page; the sync after the trim fails and the log is not written again. A power loss during the next open's conversion can then leave a file that is refused (reproduced; `Legacy_log_with_a_torn_page`).
2. A `Checkpoint()` can still run after `Dispose` returned (`WalIndexService.Checkpoint.cs:231`). If its sync fails, the frames cannot be written again (reviewer's model only).
3. With an open transaction handle, Dispose refuses a waiting Rebuild too late (`LiteEngine.cs:491`): Dispose takes 10 s and the Rebuild the whole TIMEOUT when a handle call waits for a reader, and an idle handle lets the Rebuild run to its end (reproduced). With a raw `LiteEngine` beside it, half a transaction can be saved (reproduced with a hook).
4. A kill between creating `-lock`, `-shm` or `.litedb-admission` and giving it its rights (0.1 to 2 ms) locks other accounts out until somebody runs chmod (reviewer). At least give the advice in the message.
5. `AdmissionDirectory.cs:52` and `:100` list the whole admission directory: a create takes 56 instead of 32 ms at 10,000 lock files. If the directory cannot be listed, each create takes 0.5 s (reviewer).
6. Untested parts (mutations by the reviewers): `RefuseExclusiveWait(false)` in `Maintain` (test C in `ReviewD5_Tests` covers it), `_groupSlots.UnionWith(_unsyncedSlots)`, the rewrite in `SyncPublishedHeader`, the journal sync before the header rewrite.
7. Seen once, not explained: a thread that read an encrypted file while a failed sync stopped the engine got `ArgumentNullException`.

## Trial fixes
`B-group-and-close.patch` (M1, M2, low 2) and `D-refuse-rebuild-first.diff` (low 3) together: 188 of 193 tests of the area pass. The five others: the two tests named in M1, one control of the reviewer that holds the device call, and two Shared cases of `B_input_waits_for_reader` that fail the same way without the fix.
`A-volatile-log-and-tail.patch` (M3, low 1) needs `REVIEW_MUT=fix` and contains test switches: take only the two fixes.
`D_come_and_go` can be red: a read queued behind a Rebuild gets ENGINE_DISPOSED, which `Issue2965_Tests` expects.

## Not checked
A real failing disk, separate processes for M1 and M2 (same code; two connections in one process ran clean), Windows, macOS, ARM64, .NET 8, .NET Framework, Rebuild and password change under failed syncs, full suites.
