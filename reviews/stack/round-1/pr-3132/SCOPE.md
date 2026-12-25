# Scope: PR #3132, phase 2, one-file Shared coordination (round 1)

- Base `6db558e2b6bd85c4186390b998f27936696dd373` (phase 1 head)
- Head `77713876fdbf7a51fa2099c6267ca4004165557f`
- Top `bce0a54311c34aaa993d814577a725a2c11b23b6` (#3189), plus #3210 `67b60845d4116bdd08e2194ad10d7855cb9fad34` (origin/v6/fix-3208-lease-once)
- 185 files, +15150 / -574

## Main product files (LiteDB/)

- `LiteDB/Client/Shared/SharedMemoryWriter.cs` +397 -0
- `LiteDB/Client/Shared/SharedMemoryReaderTable.cs` +303 -0
- `LiteDB/Client/Shared/SharedMemoryAuthority.cs` +303 -0
- `LiteDB/Client/Shared/SharedEngine.Transactions.cs` +184 -0
- `LiteDB/Client/Structures/ConnectionStringRendering.cs` +173 -0
- `LiteDB/Client/Shared/SharedMemoryEnvelope.cs` +110 -0
- `LiteDB/Client/Shared/SharedLocalTransactionOwner.cs` +104 -0
- `LiteDB/Client/Shared/SharedParticipantRegistry.cs` +97 -0
- `LiteDB/Client/Shared/SharedRangeLocks.cs` +96 -0
- `LiteDB/Client/Shared/SharedSnapshotCache.cs` +93 -0
- `LiteDB/Client/Shared/NativeAdmission.cs` +91 -5
- `LiteDB/Client/Shared/SharedMemoryReadAdmission.cs` +86 -0
- `LiteDB/Client/Shared/SharedEngine.Disposal.cs` +86 -0
- `LiteDB/Client/Shared/SharedMemoryMap.cs` +82 -0
- `LiteDB/Client/Shared/SharedEngine.cs` +65 -167
- `LiteDB/Client/Shared/DatabaseCoordinationLock.cs` +64 -0
- `LiteDB/Client/Shared/SharedEngine.CoordinatedReads.cs` +63 -93
- `LiteDB/Client/Shared/SharedMainMutex.cs` +62 -0
- `LiteDB/Client/Shared/SharedEngine.Calls.cs` +56 -6
- `LiteDB/Engine/Services/WalIndexService.OptOutRepair.cs` +49 -0
- `LiteDB/Client/Shared/SharedEngine.OneFile.cs` +49 -0
- `LiteDB/Client/Shared/SharedEngine.Readers.cs` +47 -30
- `LiteDB/Client/Shared/SharedSidecarMounts.cs` +47 -0
- `LiteDB/Engine/Disk/DiskService.DurableFlush.cs` +39 -0
- `LiteDB/Client/Shared/SharedEngine.Maintenance.cs` +36 -0
- `LiteDB/Engine/Structures/CoordinationSignals.cs` +34 -0
- `LiteDB/Client/Shared/SharedEngine.Coordination.cs` +31 -11
- `LiteDB/Client/Shared/SharedMemoryReaders.cs` +31 -0
- `LiteDB/Client/Shared/SharedMemoryLayout.cs` +31 -0
- `LiteDB/Client/Shared/SharedEngine.Query.cs` +29 -9
- `LiteDB/Client/Shared/DatabaseFileLock.cs` +29 -3
- `LiteDB/Engine/Disk/DiskService.cs` +25 -0
- `LiteDB/Engine/LiteEngine.cs` +24 -5
- `LiteDB/Client/Structures/ConnectionString.cs` +24 -159
- `LiteDB/Client/Shared/SharedCoordinationDiagnostics.cs` +24 -0
- `LiteDB/Client/Shared/SharedBackground.cs` +21 -0
- `LiteDB/Engine/EngineSettings.cs` +18 -1
- `LiteDB/Client/Shared/ISharedReaderRegistry.cs` +18 -0
- `LiteDB/Engine/Services/TransactionMonitor.cs` +17 -5
- `LiteDB/Client/Shared/SharedEngine.Waiters.cs` +15 -4
- `LiteDB/Engine/Disk/DiskService.Checkpoint.cs` +15 -0
- `LiteDB/Client/Shared/DatabaseMountIdentity.cs` +13 -0
- `LiteDB/Client/Shared/SharedLockFile.cs` +12 -3
- `LiteDB/Client/Shared/NativeAdmission.Unqualified.cs` +12 -2
- `LiteDB/Engine/Services/WalIndexService.Checkpoint.cs` +11 -1
- `LiteDB/Client/Shared/SharedEngine.Testing.cs` +11 -0
- `LiteDB/Engine/Services/WalIndexService.cs` +9 -1
- `LiteDB/Engine/Structures/TransactionOwnerToken.cs` +8 -0
- `LiteDB/Engine/EngineState.cs` +7 -0
- `LiteDB/Client/Shared/SharedReaderRegistry.cs` +6 -6
- `LiteDB/Engine/Disk/StreamFactory/FileStreamFactory.cs` +6 -1
- `LiteDB/Engine/Services/TransactionService.cs` +5 -1
- `LiteDB/Client/Shared/DatabaseVolumePolicy.cs` +5 -1
- `LiteDB/Engine/Services/TransactionService.Rollback.cs` +5 -0
- `LiteDB/Client/Shared/SharedDataReader.cs` +4 -2
- `LiteDB/Utils/Constants.cs` +4 -1
- `LiteDB/Engine/Disk/DiskService.CommitGroup.cs` +4 -1
- `LiteDB/Engine/Disk/DiskService.WalWrite.cs` +4 -0
- `LiteDB/Engine/Engine/Delete.cs` +3 -2
- `LiteDB/Client/Shared/SharedCoordinationPage.cs` +3 -2
- `LiteDB/Client/Shared/SharedMutexOwner.cs` +3 -1
- `LiteDB/Client/Shared/DatabaseFileIdentity.cs` +2 -2
- `LiteDB/Engine/Engine/IndexMigration.cs` +1 -1
- `LiteDB/Client/Shared/SharedMutexPin.cs` +1 -1
- `LiteDB/Client/Shared/SharedCoordinationRevocation.cs` +1 -0

## Areas
A data safety and process exit; B coordination between processes, waiting, lifetime; C library users and platforms; D whole diff in file order and test proof. Each: one Opus 5.6 high, one gpt-6.1-sol high.
