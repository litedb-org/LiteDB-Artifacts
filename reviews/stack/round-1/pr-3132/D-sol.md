# PR #3132 — reviewer D

## Summary

- Base: `6db558e2b`; reviewed head: `77713876f` (detached worktree).
- Final-stack comparison: `bce0a5431` and descendant `67b60845d`.
- Established surviving findings: **0 critical, 0 high, 0 medium, 0 low**.
- Read the product changes, new tests and child harnesses, changed scripts/workflows, registry additions and documentation. The full-file inventory below distinguishes complete reads from diff/context reads.
- Controls: two targeted net8.0 tests passed, zero skipped. Removing recovery sync made the selected recovery-publication test fail at its intended assertion (1 failed / 0 passed / 0 skipped); source restored afterward.
- No hosted CI, other-platform execution, benchmarks, full-suite or device-power-loss validation was performed. This review is not release approval.

## Findings

No surviving defect established in the inspected changes.

## Already gone at the top

- At this head `Concurrent_processes_open_use_dispose_default_Shared_preserve_all_commits` uses default legacy Shared, so its artificial `-shm` DMS does not force the claimed mapped constructor wait. At the final stack default Shared is mapped on qualified platforms, removing that path mismatch.
- At this head the Windows warm-lifetime stress workflow selects OneFile tests that skip Windows; at the final stack Windows x64 is qualified and those tests execute.

## Evidence and limits

The control command was `flock -o /tmp/litedb-proto/reviews/stack/build-2.lock nice -n 10 dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true -p:GitVersionEnabled=false --settings tests.runsettings --filter 'FullyQualifiedName~Recovery_syncs_a_dead_writers_confirmation_before_publishing_its_version|FullyQualifiedName~Successful_grouped_commit_publishes_after_its_device_barrier'`. At head 77713876f it reported **2 passed / 0 failed / 0 skipped**, duration 1 second. Retained output: `D-evidence/control.log`.

Reviewed the concrete safety checks for main/WRITE lifetime, DMS bootstrap/reuse, exact reader generations, post-publication recheck, durable group prefixes, uncertain versus opted-out fences, terminal transaction ownership, callback reentry, cached result/finalizer ownership, split namespaces and byte-preserving refusal. The warm reclaimed-WAL test has an explicit bypassed-recheck negative control. Publication/recovery tests generally assert reached hooks, retained native ownership and independent document/index/sentinel results rather than relying solely on successful open.

Mutation evidence: temporarily replaced `opened.SyncSharedRecovery()` in `SharedEngine.Coordination.cs` with a comment, then ran the same locked net8.0 Release/TestingEnabled command filtered to `Recovery_syncs_a_dead_writers_confirmation_before_publishing_its_version`. After trying all shared slots, the completed queued build-2 run reported **1 failed / 0 passed / 0 skipped** (771 ms). The failure is at `SharedOneFilePublicationReview_Tests.cs:108`: the sync count at quiet publication was zero. This confirms that the named test detects omission of the recovery barrier, beyond observing a later ordinary commit sync. Output: `D-evidence/mutation-recovery-queued.log`. The earlier unmutated control passed the identical test. Source was restored to head afterward. The mutated binary is not retained as a passing artifact; build output directories are removed at cleanup.

`git diff --check 6db558e2b...77713876f` completed without output. This is only a patch-format check.

The decision register does not exist at this PR head; relevant final-stack decisions were consulted via `git show 67b60845d:docs/v6-decisions.md`. Final-stack comparison was targeted, not a second full-stack review. Unchanged portions of files in the following list were not read in full; their changed hunks and relevant context were reviewed:

- `.github/repro-ci.json`
- `.github/safety/contracts.json`
- `.github/safety/coverage-ledger.json`
- `.github/safety/fault-points.json`
- `.github/safety/markers.json`
- `.github/scripts/check_coverage_regression.py`
- `.github/scripts/test_compose_repro_matrix.py`
- `.github/scripts/test_coverage_regression.py`
- `.github/workflows/_reusable-ci.yml`
- `LiteDB.Fuzz/Targets/SharedProcessFuzzer.cs`
- `LiteDB.Tests.SharedMutexHarness/MvccHarness.cs`
- `LiteDB.Tests/Engine/DirectHostSafety_Tests.cs`
- `LiteDB.Tests/Engine/SharedAbandonedReader_Tests.cs`
- `LiteDB.Tests/Engine/SharedCachedAbandonedReader_Tests.cs`
- `LiteDB.Tests/Engine/SharedPeerCloseCallback_Tests.cs`
- `LiteDB.Tests/Engine/SharedReaderCleanupDispatch_Tests.cs`
- `LiteDB.Tests/Engine/SharedReaderCleanupProgress_Tests.cs`
- `LiteDB.Tests/Engine/SharedRetryWriterRelease_Tests.cs`
- `LiteDB.Tests/Engine/SharedWriterDiagnostics.cs`
- `LiteDB.Tests/Internals/WalHandleLifetime_Tests.cs`
- `LiteDB/Client/Shared/DatabaseFileIdentity.cs`
- `LiteDB/Client/Shared/DatabaseFileLock.cs`
- `LiteDB/Client/Shared/NativeAdmission.cs`
- `LiteDB/Client/Shared/SharedCoordinationPage.cs`
- `LiteDB/Client/Shared/SharedCoordinationRevocation.cs`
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
- `scripts/run-ci-tests.ps1`

## Files actually read in full at the PR head

- `.github/scripts/p5_warm_lifetime_stress.py`
- `.github/scripts/run_shared_admission_matrix.py`
- `.github/scripts/test_shared_open_close.py`
- `.github/workflows/benchmark-gate.yml`
- `.github/workflows/p1-update-safety.yml`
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
- `LiteDB.Tests/Engine/SharedCleanupFailure_Tests.cs`
- `LiteDB.Tests/Engine/SharedCoordinatedResources_Tests.cs`
- `LiteDB.Tests/Engine/SharedIntegrationSeam_Tests.cs`
- `LiteDB.Tests/Engine/SharedMainMutex_Tests.cs`
- `LiteDB.Tests/Engine/SharedReaderCleanup_Tests.cs`
- `LiteDB.Tests/Internals/MvccProcess.cs`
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
- `LiteDB.Tests/Utils/TempFile.cs`
- `LiteDB/Client/Shared/DatabaseCoordinationLock.cs`
- `LiteDB/Client/Shared/ISharedReaderRegistry.cs`
- `LiteDB/Client/Shared/SharedBackground.cs`
- `LiteDB/Client/Shared/SharedCoordinationDiagnostics.cs`
- `LiteDB/Client/Shared/SharedDataReader.cs`
- `LiteDB/Client/Shared/SharedEngine.Calls.cs`
- `LiteDB/Client/Shared/SharedEngine.CoordinatedReads.cs`
- `LiteDB/Client/Shared/SharedEngine.Coordination.cs`
- `LiteDB/Client/Shared/SharedEngine.Disposal.cs`
- `LiteDB/Client/Shared/SharedEngine.Maintenance.cs`
- `LiteDB/Client/Shared/SharedEngine.OneFile.cs`
- `LiteDB/Client/Shared/SharedEngine.Query.cs`
- `LiteDB/Client/Shared/SharedEngine.Readers.cs`
- `LiteDB/Client/Shared/SharedEngine.Testing.cs`
- `LiteDB/Client/Shared/SharedEngine.Transactions.cs`
- `LiteDB/Client/Shared/SharedEngine.Waiters.cs`
- `LiteDB/Client/Shared/SharedEngine.cs`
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
- `scripts/model-shared-admission.py`
- `tools/SharedOpenCloseMeasurements/Program.cs`
- `tools/SharedOpenCloseMeasurements/SharedOpenCloseMeasurements.csproj`
- `tools/SharedOpenCloseMeasurements/run.py`
- `LiteDB/Client/Shared/NativeAdmission.Unqualified.cs`
- `LiteDB/Client/Shared/DatabaseMountIdentity.cs`
- `LiteDB/Client/Shared/DatabaseVolumePolicy.cs`
- `LiteDB/Client/Shared/SharedLockFile.cs`
