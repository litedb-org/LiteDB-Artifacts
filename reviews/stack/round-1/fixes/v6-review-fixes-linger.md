# v6/review-fixes-linger

Base `origin/v6/fix-3208-lease-once` at `15992ab07`, head `f3c4cca82`. Scope: pr-3174 M1 to M6 and the open point of its section 3; pr-3132
findings 8, 9, 10. pr-3146 finding 8 is the same as M1. One commit per finding or tight group.

"Without the fix" below: the test run with the fix switched off in a copy of the branch (net8.0, Linux). With all fixes on, the same tests pass.

## M1 (pr-3174) – fixed, `b62048322`
- Cause: native admission is keyed by the file. An open under the new name met this process's own idle participant, which has the old path.
- Change: the refusal carries the previous path (`NativeAdmission.PreviousPath`); `SharedParticipantRegistry.OpenAfterMove` releases that
  participant if it is idle and opens once more. One in use is still refused.
- Another process lingers: nothing at the new name leads to it. The message names `ReleaseAllIdle()` and `shared linger=0`; documented for all platforms.
- Test `SharedLingerMove_Tests`; 5 cases fail without the fix. Program `file-work`: rename and open refused for 1,009 ms before, works at once now.
- Limits: a moved **folder** is tested in Direct mode only. In Shared mode the leftover `-shm` still refuses it; that is
  `v6/review-fixes-shared-open`. On macOS FAT/exFAT the same process is still refused after a move (`NativeAdmission.Folder.cs`); documented, not tested.

## M2 – fixed, `68d7d5279`
- Cause: .NET on Unix takes a `flock` with every FileStream. The read streams of the snapshot that an idle participant keeps refused
  `File.Copy` over the file and `File.Create`.
- Change: the participant gives those locks up when it goes idle and takes them back before it compares the stamp for a reuse. If it cannot, the
  snapshot is not used. Nothing in LiteDB's protocol depends on them. The table "What an idle participant holds" in
  `shared-one-file-linger.md` names the guarantee behind each handle that stays.
- Test `SharedLingerFileReplacement_Tests`; 9 cases fail without the fix, and each half of taking the lock back has a case that notices it.
  `file-work`: refused for about 1 s before, works at once now. Windows is unchanged (documented).

## M3 – fixed, `bf167e760`
- Cause: each connection asked whether it was the only writable one left while the others were still attached.
- Change: a connection marks itself as leaving and counts in one step under the participant's gate; the last to mark itself runs the checkpoint.
- Test `SharedLingerConcurrentDispose_Tests` (2 and 4 threads, with and without a read-only process); 4 cases fail with the old rule.
  Program `concurrent-dispose`, `.db` incomplete: 2 threads 96 of 100 before, 0 now; 4 threads 74 of 100 before, 0 now.

## M4 (pr-3174), 9 and 10 (pr-3132) – documentation, `d8151f070`
- M4: migration guide (checklist and Q2 row), release notes (two places), linger doc (table and Q2 section). `ReleaseIdle(file)` is needed before
  copying `.db` and `-log` together too.
- 9: new checklist row and the WAL row of the guide. 10: checklist, guide, release notes, linger doc, and the refusal text name `Shared One File=false`.

## M5 – fixed, `f3c4cca82`
- The cited test now asks whether the drain released anything during the inspection. Without the wait both cases fail.
- 24 guards of the drain, the final close and the reuse were switched off one at a time.
  - Unnoticed and given a test (`SharedLingerDrainGuards_Tests`; each fails without its guard): inspect only an idle participant; an opener waits
    for a running close; the cap compares the idle interval; main abandoned at the final close; recovery pending at the final close.
  - Redundant, no test: the wait in `TryAdoptParked` (the open that follows waits for the same close); the reset of `_requestedDrain` (a closed
    participant is never used again); the second quiet check at idle entry (another check gives the same result).
  - The other 16 are noticed: one by the corrected test above, 15 by existing tests.

## M6 – fixed, `e7b83d3a9`
- Change: `DateTimeOffset` dictionary keys are written in the round-trip format; the reader also accepts keys of earlier versions, in the
  current culture. Ledger entry for the replaced test. `dev` has the same defect and is not changed.
- Test `Issue2255_Tests` (six cultures). Not run with the fix switched off; the old behaviour is the one in the review.
- Visible change: a 5.x program that looks up the raw field name sees a new spelling after the next save (migration guide).

## Open point "Rebuild recovery is incomplete" – valid, medium, fixed, `66238cdbb`
- Cause: `RebuildRecovery.EnsureAvailable` looked at the marker without waiting. A running rebuild has the same marker as an interrupted one while
  it installs the replacement, so the opener was told to restore a backup.
- Change: when a marker exists, take the path fence (every rebuild holds it while its marker exists) and look again. An open without a marker is unchanged.
- A rebuild that takes longer than the 5 s of the fence gives `IOException` "Database admission is busy; retry opening".
- Test `SharedOneFileRebuildInProgress_Tests`; 7 cases fail without the second look. `DirectColdReplacementProcess_Tests` expected the marker error
  during a running rebuild and expects "busy" now. `PathTimeout` can be shortened by tests, only in builds with `TESTING`.

## 8 (pr-3132) – fixed, `4063836b0`
- Not compared any more, because they only act while a file is opened, created or converted: `Upgrade`, `AutoRebuild`, `InitialSize`,
  `IndexMigrationLimitSize`. In Shared mode also `ReadOnly` with an explicit `Shared One File=true`, as already in the default mode.
- Still compared, because they act after the open: ReadOnly (Direct), DurableCommits, CheckpointSyncs, CompactStorage, CacheSize,
  TransactionPageLimit, Collation, RejectInvalidLocalTime, ReadTransform, LogStream, TempStream (Direct), LocalTimeZone; in Shared mode also
  SharedLinger, SharedMutexNameStrategy, SharedReaderFiles. The message names the first that differs.
- Another password: 217, or 216 for a file without one.
- Test `SecondConnectionSettings_Tests`; 8 cases fail with the old comparison, 2 without the password check.
- Changed on purpose: `SharedOneFileRekey_Tests` (two cases expected the refusal of `upgrade`/`autorebuild`), `LegacyConversionOpenReader_Tests`
  (explicit one-file mode now behaves as the default mode: the open reader is kept, the writer gets the lock timeout).
  A needed rebuild is still refused next to a second connection: `AutoRebuild_with_a_sibling_connection_...`.
- Seen, not changed: after such a refusal the same connection goes on without the rebuild, also when it is alone again. The mark stays in the
  file and the next fresh open rebuilds. The same when both connections have `auto-rebuild`, which the base allowed. Proposed as a low.

## Checks
- Guards against the base: coverage regression, reachability, fault points, contracts, C# size: pass.
- Hosted complete suites on the head, normal limits, 0 failed, no listed net8.0/net10.0 method without a result:
  - run 51674501414: `net8.0 ubuntu-latest: 9494 cases, 9470 passed, 0 failed, 24 skipped`; net10.0 the same numbers.
  - run 51674507299: `net8.0 windows-latest: 9486 cases, 9446 passed, 0 failed, 40 skipped`; `net481: 7221 cases, 7212 passed, 0 failed, 9 skipped`.
  - macOS: no result ("The job was not acquired by Runner"), twice: the two jobs were queued once more with the same result. Before that, the linger, one-file,
    rebuild, Direct host and admission groups ran on macOS net8.0 (run 51653752242, raised session limit): 972 passed, 2 failed. The two are the
    `SharedOneFileRekey_Tests` cases changed since. `SharedLingerDrainGuards_Tests` and the later test changes have not run on macOS.
- A local net10.0 suite with a raised session limit found the test changes named above. It does not count as proof.
- Not run: Native AOT, FAT/exFAT, net462.
- `origin/v6/perf-sourcegen`: a trial merge showed the same five conflicts as the base has without this branch (done before the last test changes).

## From the integrator, 2026-12-25: Native AOT of the joined branch (run 51728025534)
- The `DateTimeOffset` keys of M6 failed under .NET 8 Native AOT, like every typed dictionary there, also before this branch: `GetInterfaceMap` names the open `Dictionary<TKey, TValue>`, so the mapper took `TKey`
  for the key type. Fixed in the joined branch (`d0495d379`, `Reflection.Dictionary.cs`). On .NET 10 only xunit's `Assert.Equal` for sequences of dates failed; the test uses `SequenceEqual` now.
- `SharedLingerMove_Tests`: the refusal under Unix Native AOT did not name the way out of a moved file; it does now.
- `SharedOneFileRebuildInProgress_Tests`: the refusal of Shared stayed in the rebuild thread; the test reports it now.
