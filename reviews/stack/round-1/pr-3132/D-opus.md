# PR #3132, focus D (opus): the whole diff, and whether the tests prove what they claim

Head `77713876f`, base `6db558e2b`, top `bce0a5431` (+ `67b60845d`; the code named here is the same in both).

Result: 1 high, 1 low. Nothing critical or medium.

## 1. A closed Shared database that is moved, renamed or copied can no longer be opened in Shared mode - HIGH

**Where**
- Head: `LiteDB/Client/Shared/SharedMemoryEnvelope.cs:83` (the namespace check in `Decode`), called from `SharedMemoryAuthority.cs:198` (`ReadExisting`).
- Top: `LiteDB/Client/Shared/SharedMemoryEnvelope.cs:177`, called from `SharedMemoryAuthority.cs:327`.

**Steps**
1. Open `/a/test.db` in Shared mode with the one-file protocol, write, dispose. At the head this needs `SharedOneFile=true`. At the top it is the default on every qualified platform.
2. `test.db`, `test.db-lock` and `test.db-shm` stay in the folder. That is by design.
3. Move, rename or copy the folder. Restoring a backup to another path, or mounting the same volume at another path in a container, does the same.
4. Open the database at the new path with `Connection=Shared`. No other process uses it.

**Wrong result:** every open throws `IOException: Shared coordination database identity/namespace mismatch.` Retrying does not help. The message names neither the file nor the remedy (delete `-shm`). `Connection=Direct` still opens the file, so no data is lost.

**Expected:** it opens, as in 5.0.21. The `-shm` file holds no data, and the sole first opener already resets it when the *identity* hash does not match.

**Why no guard helps**
- The envelope holds two hashes: the identity of the data file, and a namespace hash of path and mutex name.
- For a first opener that holds bootstrap and DMS exclusively, `Decode` skips the identity check (`allowIdentityMismatch`) but not the namespace check.
- `CanReuse` (head `SharedMemoryAuthority.cs:210`, top `:339`) does handle "namespace differs, so reset". That code is never reached, because `Decode` has already thrown.

**The refusal is asserted, but the user case is not mentioned**
- `SharedOneFileBootstrap_Tests.Replay_or_copied_path_cannot_authorize_another_database` (head :157, top :197) and `SharedOneFileReuse_Tests.Untrusted_namespace_...` (:89) require it.
- `docs/shared-one-file-prototype.md` says an untrusted namespace refuses.
- I found no decision in `docs/v6-decisions.md` that accepts this for a moved database, and neither `docs/migration-v6.md` nor `docs/shared-mapped-operations.md` tells the user what to do.

**Evidence (reproduced)**
- Head and top, temporary xunit test `Closed_shared_database_opens_after("move" / "copy")`: both cases fail with this exception. Stack: `SharedMemoryEnvelope.Decode` <- `DecodeForReuse` <- `SharedMemoryAuthority.ReadExisting` <- `Open`.
- Top, a console program with public API only (`Filename=...;Connection=Shared`, `LiteDatabase.ReleaseIdle` before the move): move and copy both throw, twice in a row. `Connection=Direct`, the unchanged path, and a symlinked folder to the same path open.

**Fix:** for the sole first opener (bootstrap held, DMS exclusive, coordination binding taken) treat a namespace mismatch like the identity mismatch and reset the envelope. Keep the refusal while another participant is live. In that remaining case, name the `-shm` file and the remedy in the message.

## 2. No test covers the sync that recovery does when a process attaches - LOW (proof gap)

**Where**
- Attach path: head `LiteDB/Client/Shared/SharedMemoryReaderTable.cs:110`, top `:186`.
- Refusal of an unverifiable sync: head `LiteDB/Engine/Disk/DiskService.Checkpoint.cs:29-30`, top `:41-42`.

**What is claimed:** a dead writer's confirmed frames may exist only in the OS cache, so recovery syncs the WAL and its directory before it publishes the version as an ordinary, unfenced one, and it refuses when it cannot verify that sync.

**What is proved:** only the ordinary open of an already attached facade (`SharedEngine.Coordination.cs:52`). `SharedOneFilePublicationReview_Tests.Recovery_syncs_a_dead_writers_confirmation_before_publishing_its_version` keeps its own participant alive on purpose. `SharedOneFileOwnershipFences_Tests.Recovery_barrier_failure_...` also goes that way.

The other path is the more common one: the writer process dies and a new process opens the database.

**Evidence (reproduced by changing the product)**

| Temporary change | Result |
|---|---|
| Remove the sync from the ordinary open | 3 of 22 tests fail, so it is covered |
| Remove the sync from the attach path, and also never refuse an unverifiable sync | Head: all `SharedOneFile*` classes I ran pass (about 460 tests). Top: every selected test passed, apart from one failure that did not repeat (see "Not checked") |

- A small test shows the gap can be closed. Kill a child at `wal-before-durable-flush`, attach a new `SharedEngine`, and count the WAL syncs before the `open-end` stage. It passes on the unchanged head and fails without the attach sync ("found 0").

**Effect if it regresses:** a commit that readers have already seen can disappear after a power loss. The present code is correct on both paths.

**Fix:** add that test for the attach path, plus one with a simulated unsyncable log directory (`NativeFileSync.SimulateErrno`) that expects the refusal.

## Already gone at the top

- No test at the head fails when an attaching process ignores the live readers of other processes (`SharedReaderVersions` in `SharedMemoryReaderTable.cs:91`). That guard matters at the head: with it removed, my temporary two-process test fails, because the attach's close checkpoint breaks the other process's reader once the WAL has 50 pages or more. At the top the truncation is decided by a separate fenced scan (`mapped.FencedReaders()`, `WalIndexService.Checkpoint.cs`), and the same change does no harm there.
- `p5-warm-lifetime-stress.yml` (Windows) and the macOS mapped matrix cannot pass or prove anything at the head, because the one-file tests are skipped off Linux x64. These platforms are qualified at the top.
- Head: the first opener takes WRITE without the abandoned-owner wait after a kill. Fixed at the top.
- Head: a half-written envelope pair is refused. The top handles interrupted publications (`IsInterruptedPublication`).
- Head: an opener can wait on the ready word of a holder that is dying. Fixed at the top.

## What the tests do prove (temporary product changes that were caught)

Each of these made at least one named test fail:

- sync on ordinary open, directory sync in the opt-out repair, reset epoch, reuse epoch (slot reuse and repair)
- fence on a failed exit, stale tenure stop, fenced reader scan, malformed reader record
- repair refused for a newer serial or an uncertain fence
- sidecar mount checks (`-shm`, `-lock`, WAL), the coordination claim before the probe, the abandoned WRITE wait
- execution-context flow of the process timer, transaction reconcile

These survived. I do not count them as findings: from the code, another check covers the same case or I could not build a case where the guard decides. That is a judgement, not a proof:

- version clamps in publication and repair; the lower-version guard in `Committed`
- the fence test in `StructuralEnd`; `Stopped`, which `EnsureWriter` and `Exit` cover
- the extra sequence comparison after `SameStorage`; the first ownership check in `Query`

Registries: of 831 test references in `.github/safety/*.json`, 5 names do not exist. All 5 are ledger entries for removed tests.

## Not checked

- **Finding 1, related case, traced only:** after a power loss that writes back only one of the two envelope pages, a sole first opener can also meet "Shared envelopes disagree". A reset for that opener would cover it too.
- **One top test failed once and then passed:** `SharedOneFileTruncateLeases_Tests.Reader_attaching_at_the_close_threshold_empties_the_WAL_...(atThreshold: True)` failed in one run with my change for finding 2 active on a busy machine ("expected 0, found 409600"). It then passed in 5 repeats: 3 with one or both changes active, 2 on the unchanged top. I do not know whether the change or the load caused it. The test belongs to a later PR.
- With the changes active, the group `Mvcc*Shared*`, `SharedSlotGenerations`, `SharedStorageProcess`, `SharedDurability`, `SharedUnsyncable` hit my 110 s limit at the head, so it is not complete there. I raised no limit.
- Nothing was run on Windows, macOS or ARM64, and no workflow was started. The workflows and Python scripts were read, not executed.
- `Real_mount_namespace...` was skipped here (it needs passwordless sudo).

## Read in full

I read the diff of all 185 files. At the head I read these whole files:

All 112 files that the PR adds:

- `.github/scripts/p5_warm_lifetime_stress.py`
- `.github/scripts/run_shared_admission_matrix.py`
- `.github/scripts/test_shared_open_close.py`
- `.github/workflows/p5-warm-lifetime-stress.yml`
- `.github/workflows/shared-admission-proof.yml`
- `LiteDB.Tests.SharedMutexHarness/SharedOneFileHarness.cs`
- `LiteDB.Tests.SharedMutexHarness/SharedOneFileOptOutHarness.cs`
- `LiteDB.Tests.SharedMutexHarness/SharedOneFileOwnershipHarness.cs`
- `LiteDB.Tests.SharedMutexHarness/SharedOneFileProductionReuseHarness.cs`
- `LiteDB.Tests.SharedMutexHarness/SharedOneFileReuseHarness.cs`
- `LiteDB.Tests.SharedMutexHarness/SharedOneFileSplitHarness.cs`
- `LiteDB.Tests.SharedMutexHarness/SharedOneFileSplitShmHarness.cs`
- `LiteDB.Tests.SharedMutexHarness/SharedOneFileWarmHarness.cs`
- `LiteDB.Tests.SharedMutexHarness/SharedRequestAdmissionHarness.cs`
- `LiteDB.Tests.SharedMutexHarness/SharedSidecarMountHarness.cs`
- `LiteDB.Tests/Database/ConnectionStringBareKey_Tests.cs`
- `LiteDB.Tests/Engine/SharedBackgroundContext_Tests.cs`
- `LiteDB.Tests/Engine/SharedIntegrationSeam_Tests.cs`
- `LiteDB.Tests/Engine/SharedMainMutex_Tests.cs`
- `LiteDB.Tests/Internals/SharedConvertedWalValidation_Tests.cs`
- `LiteDB.Tests/Internals/SharedDataReaderCleanup_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileAbandonedReader_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileAbandonedWrite_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileAdmission_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileAllocation_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileBootstrap_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileCheckpointFences_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileDecoratorOwnership_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileDeferredRead_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileDurablePrefix_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileFailureFences_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileGroupDowngrade_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileLiveDimensions_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileLock_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileMutexStoreProcess_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileOpeningMutations_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileOptOutRepair_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileOwnerGeneration_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileOwnershipFences_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileOwnershipProcess_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFilePhase1_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileProductionReuse_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFilePublicationFixture.cs`
- `LiteDB.Tests/Internals/SharedOneFilePublicationReview_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFilePublication_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileReadOwnership_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileReaders_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileRecoveryCuts_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileRegistryProcess_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileRegistry_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileRekey_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileReplacementReplay_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileRetryHandoff_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileReuse_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileSlice7OwnerReuseReview_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileSlice7Review_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileSnapshotSafety_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileSplitCoordination_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileTerminalTransitions_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileTransactionOwnership_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWalBatch_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmAmbient_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmCounter_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmFailures_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmGenerations_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmLifetime_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmPrefix_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmPublication_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmReads_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmRecoveryBreadth_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmRecovery_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmResources_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWarmReview_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileWriteFailures_Tests.cs`
- `LiteDB.Tests/Internals/SharedReaderCleanupMappedCycles_Tests.cs`
- `LiteDB.Tests/Internals/SharedReaderCleanupMappedProgress_Tests.cs`
- `LiteDB.Tests/Internals/SharedRequestAdmissionErrors_Tests.cs`
- `LiteDB.Tests/Internals/SharedRequestAdmission_Tests.cs`
- `LiteDB.Tests/Internals/SharedSidecarMount_Tests.cs`
- `LiteDB.Tests/Internals/SharedWriterTenureAdmissionSafety_Tests.cs`
- `LiteDB.Tests/Utils/OneFileTestAttributes.cs`
- `LiteDB/Client/Shared/DatabaseCoordinationLock.cs`
- `LiteDB/Client/Shared/ISharedReaderRegistry.cs`
- `LiteDB/Client/Shared/SharedBackground.cs`
- `LiteDB/Client/Shared/SharedCoordinationDiagnostics.cs`
- `LiteDB/Client/Shared/SharedEngine.Disposal.cs`
- `LiteDB/Client/Shared/SharedEngine.Maintenance.cs`
- `LiteDB/Client/Shared/SharedEngine.OneFile.cs`
- `LiteDB/Client/Shared/SharedEngine.Transactions.cs`
- `LiteDB/Client/Shared/SharedLocalTransactionOwner.cs`
- `LiteDB/Client/Shared/SharedMainMutex.cs`
- `LiteDB/Client/Shared/SharedMemoryAuthority.cs`
- `LiteDB/Client/Shared/SharedMemoryEnvelope.cs`
- `LiteDB/Client/Shared/SharedMemoryLayout.cs`
- `LiteDB/Client/Shared/SharedMemoryMap.cs`
- `LiteDB/Client/Shared/SharedMemoryReadAdmission.cs`
- `LiteDB/Client/Shared/SharedMemoryReaderTable.cs`
- `LiteDB/Client/Shared/SharedMemoryReaders.cs`
- `LiteDB/Client/Shared/SharedMemoryWriter.cs`
- `LiteDB/Client/Shared/SharedParticipantRegistry.cs`
- `LiteDB/Client/Shared/SharedRangeLocks.cs`
- `LiteDB/Client/Shared/SharedSidecarMounts.cs`
- `LiteDB/Client/Shared/SharedSnapshotCache.cs`
- `LiteDB/Client/Structures/ConnectionStringRendering.cs`
- `LiteDB/Engine/Services/WalIndexService.OptOutRepair.cs`
- `LiteDB/Engine/Structures/TransactionOwnerToken.cs`
- `docs/f-p5-macos-eagain.md`
- `docs/shared-one-file-ownership.md`
- `docs/shared-one-file-prototype.md`
- `tools/SharedOpenCloseMeasurements/Program.cs`
- `tools/SharedOpenCloseMeasurements/SharedOpenCloseMeasurements.csproj`
- `tools/SharedOpenCloseMeasurements/run.py`

Of the 73 changed files, these:

- `LiteDB/Client/Shared/DatabaseFileLock.cs`
- `LiteDB/Client/Shared/NativeAdmission.Unqualified.cs`
- `LiteDB/Client/Shared/NativeAdmission.cs`
- `LiteDB/Client/Shared/SharedEngine.Calls.cs`
- `LiteDB/Client/Shared/SharedEngine.CoordinatedReads.cs`
- `LiteDB/Client/Shared/SharedEngine.Coordination.cs`
- `LiteDB/Client/Shared/SharedEngine.Readers.cs`
- `LiteDB/Client/Shared/SharedEngine.Waiters.cs`
- `LiteDB/Client/Shared/SharedEngine.cs`

The other 64 changed files I read as diff with context only:

- `.github/repro-ci.json`
- `.github/safety/contracts.json`
- `.github/safety/coverage-ledger.json`
- `.github/safety/fault-points.json`
- `.github/safety/markers.json`
- `.github/scripts/check_coverage_regression.py`
- `.github/scripts/test_compose_repro_matrix.py`
- `.github/scripts/test_coverage_regression.py`
- `.github/workflows/_reusable-ci.yml`
- `.github/workflows/benchmark-gate.yml`
- `.github/workflows/p1-update-safety.yml`
- `LiteDB.Fuzz/Targets/SharedProcessFuzzer.cs`
- `LiteDB.Tests.SharedMutexHarness/MvccHarness.cs`
- `LiteDB.Tests/Engine/DirectHostSafety_Tests.cs`
- `LiteDB.Tests/Engine/SharedAbandonedReader_Tests.cs`
- `LiteDB.Tests/Engine/SharedCachedAbandonedReader_Tests.cs`
- `LiteDB.Tests/Engine/SharedCleanupFailure_Tests.cs`
- `LiteDB.Tests/Engine/SharedCoordinatedResources_Tests.cs`
- `LiteDB.Tests/Engine/SharedPeerCloseCallback_Tests.cs`
- `LiteDB.Tests/Engine/SharedReaderCleanupDispatch_Tests.cs`
- `LiteDB.Tests/Engine/SharedReaderCleanupProgress_Tests.cs`
- `LiteDB.Tests/Engine/SharedReaderCleanup_Tests.cs`
- `LiteDB.Tests/Engine/SharedRetryWriterRelease_Tests.cs`
- `LiteDB.Tests/Engine/SharedWriterDiagnostics.cs`
- `LiteDB.Tests/Internals/MvccProcess.cs`
- `LiteDB.Tests/Internals/WalHandleLifetime_Tests.cs`
- `LiteDB.Tests/Utils/TempFile.cs`
- `LiteDB/Client/Shared/DatabaseFileIdentity.cs`
- `LiteDB/Client/Shared/DatabaseMountIdentity.cs`
- `LiteDB/Client/Shared/DatabaseVolumePolicy.cs`
- `LiteDB/Client/Shared/SharedCoordinationPage.cs`
- `LiteDB/Client/Shared/SharedCoordinationRevocation.cs`
- `LiteDB/Client/Shared/SharedDataReader.cs`
- `LiteDB/Client/Shared/SharedEngine.Query.cs`
- `LiteDB/Client/Shared/SharedEngine.Testing.cs`
- `LiteDB/Client/Shared/SharedLockFile.cs`
- `LiteDB/Client/Shared/SharedMutexOwner.cs`
- `LiteDB/Client/Shared/SharedMutexPin.cs`
- `LiteDB/Client/Shared/SharedReaderRegistry.cs`
- `LiteDB/Client/Structures/ConnectionString.cs`
- `LiteDB/Engine/Disk/DiskService.Checkpoint.cs`
- `LiteDB/Engine/Disk/DiskService.CommitGroup.cs`
- `LiteDB/Engine/Disk/DiskService.DurableFlush.cs`
- `LiteDB/Engine/Disk/DiskService.WalWrite.cs`
- `LiteDB/Engine/Disk/DiskService.cs`
- `LiteDB/Engine/Disk/StreamFactory/FileStreamFactory.cs`
- `LiteDB/Engine/Engine/Delete.cs`
- `LiteDB/Engine/Engine/IndexMigration.cs`
- `LiteDB/Engine/EngineSettings.cs`
- `LiteDB/Engine/EngineState.cs`
- `LiteDB/Engine/LiteEngine.cs`
- `LiteDB/Engine/Services/TransactionMonitor.cs`
- `LiteDB/Engine/Services/TransactionService.Rollback.cs`
- `LiteDB/Engine/Services/TransactionService.cs`
- `LiteDB/Engine/Services/WalIndexService.Checkpoint.cs`
- `LiteDB/Engine/Services/WalIndexService.cs`
- `LiteDB/Engine/Structures/CoordinationSignals.cs`
- `LiteDB/Utils/Constants.cs`
- `docs/direct-process-host.md`
- `docs/group-commit.md`
- `docs/rules/storage-ownership.md`
- `docs/shared-mode-safety.md`
- `scripts/model-shared-admission.py`
- `scripts/run-ci-tests.ps1`

At the top I read `SharedMemoryAuthority.cs`, the diff of `SharedMemoryEnvelope.cs`, parts of `WalIndexService.Checkpoint.cs`, `LiteEngine.cs`, `SharedMemoryReaderTable.cs`, and parts of the docs named in finding 1.
