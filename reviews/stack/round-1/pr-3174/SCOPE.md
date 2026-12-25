# PR #3174, round 1: scope
Phase 5: Shared linger, release evidence, migration guide.
- Base 5f71605a3b3be6efafde14a59b419d86af685556
- Head 39a63f9314f6622f8a9a22caef151a1ed5129279
- Top bce0a54311c34aaa993d814577a725a2c11b23b6 plus #3210 (origin/v6/fix-3208-lease-once, 67b60845d4116bdd08e2194ad10d7855cb9fad34)
- Size: 237 files, +23299 / -393
- Areas: A data safety, B concurrency and lifetime (linger, other processes), C library users and docs (migration guide against the code at the top), D whole diff and test proof

## Product files
 LiteDB/Client/Database/LiteDatabase.Idle.cs                   |  28 +++
 LiteDB/Client/Database/LiteDatabase.Transactions.cs           |   6 +-
 LiteDB/Client/Database/LiteDatabase.cs                        |  30 ++-
 LiteDB/Client/Direct/DirectHostSettings.cs                    |   4 +-
 LiteDB/Client/Direct/DirectProcessHost.cs                     |  21 +-
 LiteDB/Client/Shared/DatabaseFileIdentity.cs                  |  20 ++
 LiteDB/Client/Shared/DatabaseFileLock.cs                      |   5 +-
 LiteDB/Client/Shared/DatabaseLockFile.cs                      |   8 +-
 LiteDB/Client/Shared/NativeAdmission.Refusals.cs              |  23 ++
 LiteDB/Client/Shared/NativeAdmission.cs                       | 117 +++++-----
 LiteDB/Client/Shared/NativeAdmissionPathMutex.cs              |  25 ++
 LiteDB/Client/Shared/ReadOnlyReplacementFence.cs              |  32 +++
 LiteDB/Client/Shared/SharedConnectionLease.cs                 | 226 ++++++++++++++++++
 LiteDB/Client/Shared/SharedCoordinationFilesOfflineUpgrade.cs |   4 +-
 LiteDB/Client/Shared/SharedDiagnostics.Linger.cs              |  83 +++++++
 LiteDB/Client/Shared/SharedEngine.Calls.cs                    |   4 +
 LiteDB/Client/Shared/SharedEngine.CoordinatedReads.cs         |   2 +-
 LiteDB/Client/Shared/SharedEngine.Linger.cs                   | 234 +++++++++++++++++++
 LiteDB/Client/Shared/SharedEngine.OneFile.cs                  |  18 ++
 LiteDB/Client/Shared/SharedEngine.Parking.cs                  | 164 +++++++++++++
 LiteDB/Client/Shared/SharedEngine.PinRelease.cs               |  14 +-
 LiteDB/Client/Shared/SharedEngine.Query.cs                    |   3 +-
 LiteDB/Client/Shared/SharedEngine.Readers.cs                  |   9 +-
 LiteDB/Client/Shared/SharedEngine.Testing.cs                  |  17 ++
 LiteDB/Client/Shared/SharedEngine.cs                          |  32 ++-
 LiteDB/Client/Shared/SharedExclusiveRequest.cs                | 269 ++++++++++++++++++++++
 LiteDB/Client/Shared/SharedExclusiveRequestView.cs            | 127 +++++++++++
 LiteDB/Client/Shared/SharedIdleStamp.cs                       | 306 +++++++++++++++++++++++++
 LiteDB/Client/Shared/SharedIdleTicker.cs                      | 415 +++++++++++++++++++++++++++++++++
 LiteDB/Client/Shared/SharedLogSweep.cs                        | 155 +++++++++++++
 LiteDB/Client/Shared/SharedMemoryAuthority.cs                 |  18 +-
 LiteDB/Client/Shared/SharedMemoryFinalClose.cs                |  89 +++++++-
 LiteDB/Client/Shared/SharedMemoryLayout.cs                    |  25 ++
 LiteDB/Client/Shared/SharedMemoryMaintenance.cs               |  44 +++-
 LiteDB/Client/Shared/SharedMemoryReaderTable.Linger.cs        | 491 +++++++++++++++++++++++++++++++++++++++
 LiteDB/Client/Shared/SharedMemoryReaderTable.Parking.cs       | 219 ++++++++++++++++++
 LiteDB/Client/Shared/SharedMemoryReaderTable.cs               | 100 +++++---
 LiteDB/Client/Shared/SharedMemoryReaders.cs                   |  39 +++-
 LiteDB/Client/Shared/SharedMutexPin.cs                        |  35 ++-
 LiteDB/Client/Shared/SharedParticipantRegistry.cs             | 243 +++++++++++++++++++-
 LiteDB/Client/Shared/SharedProtectedSnapshot.cs               |  64 ++++++
 LiteDB/Client/Shared/SharedProtocolDefaults.cs                |   4 +
 LiteDB/Client/Shared/SharedRangeLocks.cs                      |   2 +-
 LiteDB/Client/Shared/SharedSnapshotCache.cs                   |   5 +-
 LiteDB/Client/Structures/ConnectionString.cs                  |  45 +++-
 LiteDB/Client/Structures/ConnectionStringRendering.cs         |  10 +
 LiteDB/Client/Transactions/LiteTransaction.cs                 |   4 +-
 LiteDB/Engine/Disk/DiskService.Checksums.cs                   |  95 +++++++-
 LiteDB/Engine/Disk/DiskService.DurableFlush.cs                |  37 ++-
 LiteDB/Engine/Disk/DiskService.HeaderJournal.cs               |  23 +-
 LiteDB/Engine/Disk/DiskService.Retirement.cs                  |  10 +
 LiteDB/Engine/Disk/DiskService.cs                             |  50 ++--
 LiteDB/Engine/Disk/HeaderJournal.Checkpoint.cs                |   5 +-
 LiteDB/Engine/Disk/HeaderJournal.cs                           |  18 +-
 LiteDB/Engine/Disk/WalChecksum.cs                             |  23 +-
 LiteDB/Engine/Disk/WalGeneration.cs                           | 123 ++++++++++
 LiteDB/Engine/EngineSettings.Fingerprint.cs                   | 167 ++++++++++++++
 LiteDB/Engine/EngineSettings.cs                               |  84 ++++++-
 LiteDB/Engine/FileReader/FileReaderV8.Checksums.cs            |  12 +-
 LiteDB/Engine/LiteEngine.cs                                   |   2 +
 LiteDB/Engine/Services/TransactionWaitBudget.cs               |  10 +-
 LiteDB/Engine/Services/WalIndexService.Checkpoint.cs          |  24 +-
 LiteDB/Engine/SystemCollections/SysDatabase.cs                |   2 +
 README.md                                                     |   2 +
 docs/checkpoint-modes.md                                      | 255 +++++++++++++++++++++
 docs/ci-partition-capacity.md                                 |  39 ++++
 docs/connection-string-parsing.md                             |  13 +-
 docs/direct-process-host.md                                   |   3 +-
 docs/header-publication.md                                    |   3 +
 docs/migration-v6.md                                          | 439 +++++++++++++++++++++++++++++++++++
 docs/page-and-wal-checksums.md                                |  14 ++
 docs/release-notes.md                                         | 236 +++++++++++++++++++
 docs/rules/compatibility.md                                   |   4 +
 docs/shared-mapped-operations.md                              |  12 +
 docs/shared-mode-safety.md                                    |  18 +-
 docs/shared-one-file-linger-local-evidence.json               | 156 +++++++++++++
 docs/shared-one-file-linger.md                                | 875 ++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++
 docs/shared-one-file-ownership.md                             |  68 +++++-
 docs/transaction-handles.md                                   |   9 +-
 docs/v6-decisions.md                                          |  61 +++++
 docs/validation/p5-reachability.md                            |  69 ++++++
 81 files changed, 6585 insertions(+), 214 deletions(-)
