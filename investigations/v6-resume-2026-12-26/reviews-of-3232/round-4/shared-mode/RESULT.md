# Review round 4 of PR 3232, shared mode and concurrency

Reviewed: `fd35dc881...0448849f1`. .NET 10, Linux x64. The two later commits on the branch (cc94f752, f0060321) only touch CI and the AOT sweep, going by their titles.
Verdict: **3 high, 2 medium, 9 low.** All high and medium findings are in the fix for the failed log sync (26bab7ed4). They are holes in it, not regressions.
They matter when a disk reports an error and the machine loses power later. Repros model the device; no real failing disk was used.

## Round 3 findings
- M2 to M8 and L1: fixed. 88 of the 89 round 2 and 3 tests pass; the other one is the documented `TopKNear` limit.
- M1 (a former owner keeps a right): documenting it is fine. We know no safe rule that tells the two apart.
- Scripts: `race.sh` 660 and 644 show no wrong refusal (with 644 the second account may not write). rights, acl, marker, s6, s7, read-only mount and walleft pass, streams lose nothing. Not rerun: member.sh, linger.sh, wait.sh, starve and parked.

## High
| | Where | What happens | Proof |
|---|---|---|---|
| H1 | `Streams/AesStream.cs:163`, `Streams/EncryptedLogPreamble.cs:90` | Every open of an encrypted file syncs, readers too. If that sync fails, nothing is written again. A failed sync (or a kill) and then a failed sync at the next open lose confirmed commits after a power loss. | `FailedSyncFiles_Tests` (real files, injected error; the plain file passes). Model, encrypted, bursts: 12 of 57 runs lose commits, 0 of 49 with the fix |
| H2 | `DiskService.UnsyncedFiles.cs:37-42, 59-70` | A grouped sync fails while a checkpoint's log sync succeeds (Linux reports the error once per descriptor). `LogSynced` counts the group's frames as safe, so they are not written again. After a power loss **the database does not open**. | Two reviewers, two tests: `FailedGroupSync_Tests`, `ReviewB_GroupRewrite_Tests` |
| H3 | `DiskService.HeaderJournal.cs:129`, after `DiskService.cs:368` | The data sync of a checkpoint fails with page 0 partly on the device. The next open reads the good page 0 from the cache, removes the journal and does not write page 0 again. After a power loss: "Checksum mismatch in Data file at position 0". One failed sync is enough. | `FailedSyncModel_Tests`, faults `Torn`: fails within 47 runs, 0 of 42 with the fix |

Fixes tried:
- H1: sync in the constructor only when it wrote something; the engine's own syncs handle the rest.
- H2: `LogSynced` leaves a running group alone; a failed group goes back to the confirmation from before it. A checkpoint that waits for the group's result would also close the window for a crash right there.
- H3: write a published header again before `SyncPublishedHeader` in the journal recovery. By reading, `MarkAsInvalidState` (`DiskService.cs:268`) has the same gap.

## Medium
| | Where | What happens |
|---|---|---|
| M1 | `UnsyncedFiles.cs:32-35`, `CommitGroup.cs:72` | A log slot that is reused while the first grouped sync runs, or before it is recorded, is not remembered. If the next sync fails, a commit confirmed after the reopen is lost. `SlotWritten` must also record positions up to `_groupConfirmation` while a group runs. |
| M2 | `UnsyncedFiles.cs:54, 77`, `WalCommitGroup.cs:143-152` | The reverse of H2: the checkpoint's sync fails and the group's succeeds. The slots are in `_groupSlots`, which the rewrite does not look at, and `GroupSyncEnded` never runs. A later confirmed commit is lost. |

`trial-fixes/B-group.patch` fixes H2, M1 and M2 together: all six cases, `GroupCommitStop_Tests` and `FailedSyncReopen_Tests` pass. It contains an observer to be removed.
`A-toggles.patch` holds the fixes for H1 to H3 and M1 behind the variable `REVIEW_FIX=GSAH`. The reviewer ran 261 model runs without a loss with all four. The two patches were not run together, and no wider suite has run.

## Low
1. Test gap: `FailedSyncReopen_Tests` passes with `SlotWritten` made empty, and it never uses grouped commits or real files. `FailedSyncModel_Tests` can fill it.
2. `Engine/DirectHost.cs:22`: a Rebuild that waited for a Dispose publishes a monitor without the "ended" mark. An insert on the raw `LiteEngine` at that moment is saved alone, without its transaction. `LiteDatabase` refuses first. New with 2868479b7. Fix: `D-dispose.diff`.
3. `LiteEngine.cs:493`: if the rollback in Dispose fails while a Rebuild waits, Dispose throws and the file stays open until a second Dispose. New with 2868479b7. Same fix file.
4. Dispose beside a waiting Rebuild still takes the whole TIMEOUT when a call of this facade is running (8 s of 8 s). Older. Idea: `BeginDispose` cancels the wait of the Rebuild.
5. Nothing tests `facade?.Ending == true` (`DirectProcessHost.cs:360`) (reviewer's mutation).
6. Two accounts, a new directory, the creator with umask 077: 5 of 500 opens refused, as `.litedb-admission` cannot be searched yet; `AwaitRights` takes that as "file missing". 0 of 500 with umask 022. Fix: `C-directory-wait.diff`.
7. Sticky directory (1777): leftovers of two-file Shared still lock other accounts out until the first account opens again (reviewer only).
8. Three of the four new waits for rights can be removed without a test failing (reviewer's mutation).
9. `DatabaseFileRights.Copy` opens the new file by path and does not check for a hard link, unlike `CreateLockFile` (from reading; Linux blocks it with `protected_hardlinks=1`). Also here: if `-shm` is deleted by hand after a crashed rebuild, the recovering account creates it with its umask, because the data file is missing at that moment, and the other account is refused (reproduced).

## Looked at and dropped
- The interrupt run of `streams` ended with "Internal CLR error". The cause is the test program: it had a FirstChanceException handler, and an interrupt inside that handler ends the process also without LiteDB. Without the handler 9 of 9 runs pass. `scripts/streams-Program.cs` is corrected.

## Not checked
A real failing disk, real power loss, several processes for H2, M1 and M2 (same code, only read), Windows, macOS, ARM64, .NET 8, .NET Framework, full suites.

## Running the tests
Copy `tests/` to `LiteDB.Tests/Internals`. The `FailedSync*` and `FailedGroupSync` tests need `A-toggles.patch`. `ReviewB_GroupRewrite_Tests` needs `B-observer-only.patch` or `B-group.patch`.
Model: `--filter "DisplayName~Confirmed_commits_survive"`, variables `MODEL_SECONDS`, `MODEL_RUNS`, `MODEL_ONLY=plain|secret`, `MODEL_REPORT=<file>`.
