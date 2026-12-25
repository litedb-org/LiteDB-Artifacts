# Scope: PR #3189, compatibility with 5.0.21 (round 1)

- Base (updated #3187): aab7f42c2cb33361a8d618f31e0b362bd06e3e5c
- Head: bce0a54311c34aaa993d814577a725a2c11b23b6
- Top of the stack: the head, plus #3210 (origin/v6/fix-3208-lease-once, 67b60845d4116bdd08e2194ad10d7855cb9fad34). Note: #3210 is still based on d178ff7d2, the head of #3189 before dev was carried up.
- Size:  148 files changed, 4049 insertions(+), 655 deletions(-)
- Comparison: NuGet package LiteDB 5.0.21 (in ~/.nuget/packages/litedb/5.0.21)

Main subjects: BsonMapper.Global used directly (clone removed); read-only open of 5.x files without a setting; waiting for
readers before converting a 5.x file (ConversionWait, IndexMigration, NativeAdmission.Replacement, WalIndexService.Drain);
read-only transactions and rebuild after read-only; legacy index scan per connection; ILiteRepository overloads; strong name;
connection string parsing; Shared read behind the thread's own BeginTrans; migration guide and release notes.

## Files
 .github/safety/contracts.json                                                            |   6 +-
 .github/safety/coverage-ledger.json                                                      | 115 ++++++++++++
 .github/safety/fault-points.json                                                         |  28 +++
 .github/safety/markers.json                                                              |  65 +++++++
 .github/safety/regression-proofs.json                                                    |  13 +-
 .github/scripts/test_compose_repro_matrix.py                                             |   1 +
 .github/workflows/_reusable-ci.yml                                                       |   4 +
 ConsoleApp1/ConsoleApp1.csproj                                                           |   2 +
 GitVersion.yml                                                                           |   3 +
 LiteDB.AotTestHost/LiteDB.AotTestHost.csproj                                             |   5 +-
 LiteDB.AotTests/GeneratedMapperOwnershipTests.cs                                         |  18 +-
 LiteDB.AotTests/RepositoryCallShapeTests.cs                                              |  85 +++++++++
 LiteDB.Fuzz.Tests/LiteDB.Fuzz.Tests.csproj                                               |   2 +
 LiteDB.Fuzz/Corpus/generation-contracts.json                                             |  10 ++
 LiteDB.Fuzz/LiteDB.Fuzz.csproj                                                           |   3 +
 LiteDB.Fuzz/Properties/AssemblyInfo.cs                                                   |   2 +-
 LiteDB.Fuzz/README.md                                                                    |   2 +-
 LiteDB.Fuzz/Targets/ChecksumCrashFuzzer.cs                                               |   4 -
 LiteDB.Fuzz/Targets/ChecksumFixture.cs                                                   |  10 +-
 LiteDB.Fuzz/Targets/ChecksumMigrationFuzzer.cs                                           |   8 +-
 LiteDB.Fuzz/Targets/ConversionWaitScenario.cs                                            | 176 ++++++++++++++++++
 LiteDB.Fuzz/Targets/ReadOnlyFuzzer.cs                                                    |   1 +
 LiteDB.ReproRunner/Repros/Issue_2722_MapperCloneAttributes/README.md                     |   5 +-
 LiteDB.ReproRunner/Repros/Issue_2949_LateGlobalMapper/Issue_2949_LateGlobalMapper.csproj |  28 +++
 LiteDB.ReproRunner/Repros/Issue_2949_LateGlobalMapper/Program.cs                         |  88 +++++++++
 LiteDB.ReproRunner/Repros/Issue_2949_LateGlobalMapper/README.md                          |  16 ++
 LiteDB.ReproRunner/Repros/Issue_2949_LateGlobalMapper/repro.json                         |  16 ++
 LiteDB.Tests.HandleHarness/HandleHarness.csproj                                          |   2 +
 LiteDB.Tests.SharedMutexHarness/DatabaseLockQueryHarness.cs                              |  28 +++
 LiteDB.Tests.SharedMutexHarness/MvccHarness.cs                                           |   1 +
 LiteDB.Tests.SharedMutexHarness/SharedLegacyConversionHarness.cs                         |   5 +-
 LiteDB.Tests.SharedMutexHarness/SharedMutexHarness.csproj                                |   2 +
 LiteDB.Tests/Database/ConnectionString_Tests.cs                                          |  30 +++-
 LiteDB.Tests/Database/LateGlobalMapper_Tests.cs                                          | 284 +++++++++++++++++++++++++++++
 LiteDB.Tests/Database/MapperColdClone_Tests.cs                                           |  60 -------
 LiteDB.Tests/Database/MapperOwnership_Tests.cs                                           | 112 ++++++------
 LiteDB.Tests/Database/RepositoryImplementation_Tests.cs                                  | 125 +++++++++++++
 LiteDB.Tests/Engine/AssemblyIdentity_Tests.cs                                            |  32 ++++
 LiteDB.Tests/Engine/IndexMigration_Tests.cs                                              |   5 +-
 LiteDB.Tests/Engine/LegacyConversionOpenReader_Tests.cs                                  | 215 ++++++++++++++++++++++
 LiteDB.Tests/Engine/LegacyConversionReaderWait_Tests.cs                                  | 414 +++++++++++++++++++++++++++++++++++++++++++
 LiteDB.Tests/Engine/LegacyConversionTurns_Tests.cs                                       | 143 +++++++++++++++
 LiteDB.Tests/Engine/LegacyIndexScanSharing_Tests.cs                                      | 101 +++++++++++
 LiteDB.Tests/Engine/LegacyIndexScan_Tests.cs                                             |  70 +++++++-
 LiteDB.Tests/Engine/ReadOnlyThenRebuildProcess_Tests.cs                                  |  60 +++++++
 LiteDB.Tests/Engine/ReadOnlyThenRebuild_Tests.cs                                         | 124 +++++++++++++
 LiteDB.Tests/Engine/ReadOnlyTransaction_Tests.cs                                         | 158 +++++++++++++++++
 LiteDB.Tests/Engine/SameThreadTransaction_Tests.cs                                       |  60 +++++++
 LiteDB.Tests/Engine/TransactionHandleBinding_Tests.cs                                    |   3 +-
 LiteDB.Tests/Engine/TransactionHandleBoundFixes_Tests.cs                                 |   2 +-
 LiteDB.Tests/Internals/ChecksumCheckpointCrash_Tests.cs                                  |  11 +-
 LiteDB.Tests/Internals/ConversionIntentRecovery_Tests.cs                                 |   6 +-
 LiteDB.Tests/Internals/ConversionJournalCrash_Tests.cs                                   |   4 -
 LiteDB.Tests/Internals/EncryptedWalCreation_Tests.cs                                     |  29 +--
 LiteDB.Tests/Internals/LegacyJournalTail_Tests.cs                                        |   9 -
 LiteDB.Tests/Internals/PageChecksum_Tests.cs                                             |   9 -
 LiteDB.Tests/Internals/SharedOneFileConversionPowerLoss_Tests.cs                         |   1 +
 LiteDB.Tests/Internals/SharedOneFileLegacyConversionProcess_Tests.cs                     |   8 +-
 LiteDB.Tests/Internals/SharedOneFileMaintenanceOpening_Tests.cs                          |   2 +-
 LiteDB.Tests/Internals/SharedOneFileTruncate_Tests.cs                                    |   2 +-
 LiteDB.Tests/Issues/Issue2814Backoff_Tests.cs                                            |   1 +
 LiteDB.Tests/Issues/Issue2895_Tests.cs                                                   |   5 +
 LiteDB.Tests/LiteDB.Tests.csproj                                                         |   5 +-
 LiteDB.Tests/Mapper/AttributeMappingClone_Tests.cs                                       |  41 ++---
 LiteDB.Tests/Mapper/Enum_Tests.cs                                                        |  28 +++
 LiteDB.Tests/Mapper/RegisteredIdInterface_Tests.cs                                       |   2 +-
 LiteDB.Tests/Regressions/LegacyWalSharedMigration_Tests.cs                               |   2 +-
 LiteDB.Tests/Resources/LegacyWalLarge_5_0_21.md                                          |  20 +++
 LiteDB.Tests/Resources/LegacyWalLarge_5_0_21.zip                                         | Bin 0 -> 87520 bytes
 LiteDB/Client/Coordinated/CoordinatorClient.Snapshots.cs                                 |   2 +
 LiteDB/Client/Database/ILiteDatabase.cs                                                  |   2 +-
 LiteDB/Client/Database/ILiteRepository.Collections.cs                                    |  66 ++++++-
 LiteDB/Client/Database/ILiteRepository.cs                                                |   3 -
 LiteDB/Client/Database/LiteDatabase.cs                                                   |  11 +-
 LiteDB/Client/Database/LiteRepository.Collections.cs                                     |  16 ++
 LiteDB/Client/Database/LiteRepositoryExtensions.cs                                       |  16 ++
 LiteDB/Client/Database/RepositoryItems.cs                                                |  25 +++
 LiteDB/Client/Direct/DirectHostSettings.cs                                               |   7 +-
 LiteDB/Client/Direct/DirectProcessHost.cs                                                |   3 +-
 LiteDB/Client/Mapper/BsonMapper.Clone.cs                                                 | 159 -----------------
 LiteDB/Client/Mapper/BsonMapper.cs                                                       |  13 +-
 LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.cs                                    |   4 +-
 LiteDB/Client/Shared/NativeAdmission.Replacement.cs                                      |  29 +++
 LiteDB/Client/Shared/NativeAdmission.cs                                                  |   6 +
 LiteDB/Client/Shared/SharedEngine.Calls.cs                                               |  43 +++--
 LiteDB/Client/Shared/SharedEngine.CoordinatedReads.cs                                    |   4 +-
 LiteDB/Client/Shared/SharedEngine.Coordination.cs                                        |   4 +-
 LiteDB/Client/Shared/SharedEngine.Handles.cs                                             |   1 +
 LiteDB/Client/Shared/SharedEngine.Linger.cs                                              |   7 +-
 LiteDB/Client/Shared/SharedEngine.Query.cs                                               |   6 +-
 LiteDB/Client/Shared/SharedEngine.Readers.cs                                             |  33 ++--
 LiteDB/Client/Shared/SharedEngine.Transactions.cs                                        |   9 +-
 LiteDB/Client/Shared/SharedEngine.Waiters.cs                                             |  32 ++++
 LiteDB/Client/Shared/SharedMemoryMaintenance.cs                                          |   4 +-
 LiteDB/Client/Shared/SharedMemoryReaderTable.cs                                          |   1 +
 LiteDB/Client/Shared/SharedParticipantRegistry.cs                                        |   3 +-
 LiteDB/Client/Shared/SharedTransactionOwnership.cs                                       |  13 +-
 LiteDB/Client/Structures/ConnectionString.cs                                             |  21 ++-
 LiteDB/Client/Structures/ConnectionStringRendering.cs                                    |   7 +-
 LiteDB/Engine/Disk/DiskService.cs                                                        |   3 +
 LiteDB/Engine/Engine/DirectHost.cs                                                       |   1 +
 LiteDB/Engine/Engine/IndexMigration.cs                                                   | 106 +++++++----
 LiteDB/Engine/Engine/Transaction.cs                                                      |   7 +-
 LiteDB/Engine/EngineSettings.Fingerprint.cs                                              |   7 +-
 LiteDB/Engine/EngineSettings.cs                                                          |  15 +-
 LiteDB/Engine/LiteEngine.cs                                                              |   5 +
 LiteDB/Engine/Query/QueryExecutor.cs                                                     |   7 +-
 LiteDB/Engine/Services/ConversionWait.cs                                                 | 105 +++++++++++
 LiteDB/Engine/Services/TransactionWaitBudget.cs                                          |  14 ++
 LiteDB/Engine/Services/WalIndexService.Checkpoint.cs                                     |  20 +--
 LiteDB/Engine/Services/WalIndexService.Drain.cs                                          |  31 ++++
 LiteDB/Engine/Structures/CoordinationSignals.cs                                          |   7 +
 LiteDB/Engine/SystemCollections/SysDatabase.cs                                           |   6 +-
 LiteDB/LiteDB.csproj                                                                     |  25 ++-
 LiteDB/LiteDB.snk                                                                        | Bin 0 -> 596 bytes
 LiteDB/Utils/Constants.cs                                                                |  10 +-
 README.md                                                                                |   2 +-
 docs/AOT.md                                                                              |   2 +
 docs/collation-runtime-compatibility.md                                                  |   8 +-
 docs/connection-string-parsing.md                                                        |  48 ++++-
 docs/fuzz-generation-contracts.md                                                        |   9 +
 docs/migration-v6.md                                                                     | 153 ++++++++++++++--
 docs/release-notes.md                                                                    | 150 ++++++++++++----
 docs/repository-bulk-overloads.md                                                        |  63 +++++--
 docs/rules/mapping-serialization.md                                                      |   8 +-
 docs/rules/storage-ownership.md                                                          |   4 +-
 docs/shared-mode-safety.md                                                               |   8 +-
 docs/shared-one-file-prototype.md                                                        |   2 +-
 docs/v6-decisions.md                                                                     |  21 +++
 scripts/test-strong-name-compatibility.py                                                |  91 ++++++++++
 scripts/test-transaction-handle-compatibility.py                                         |  21 ++-
 scripts/test-v8-differential.py                                                          |   2 +
 scripts/validate-package-assembly-versions.ps1                                           |  11 +-
 tools/LegacyWalFixture/Program.cs                                                        |  27 ++-
 tools/StrongNameCompatibility/Directory.Build.props                                      |  14 ++
 tools/StrongNameCompatibility/LoadedLibrary.cs                                           |  47 +++++
 tools/StrongNameCompatibility/PluginApp/PluginApp.csproj                                 |  14 ++
 tools/StrongNameCompatibility/PluginApp/Program.cs                                       |  28 +++
 tools/StrongNameCompatibility/PluginApp/redirect.config                                  |  11 ++
 tools/StrongNameCompatibility/PluginLibrary/PluginLibrary.csproj                         |   5 +
 tools/StrongNameCompatibility/PluginLibrary/PluginStore.cs                               |  31 ++++
 tools/StrongNameCompatibility/SignedApp/Program.cs                                       |  33 ++++
 tools/StrongNameCompatibility/SignedApp/SignedApp.csproj                                 |   9 +
 tools/V8Differential/Program.cs                                                          |   4 +-
 tools/V9Compatibility/Program.cs                                                         |  15 +-
 tools/VectorCompatibility/Current/CompactCompatibility.cs                                |   3 +
 tools/VectorCompatibility/Current/Current.csproj                                         |   2 +
 tools/VectorCompatibility/Current/Program.cs                                             |   2 +-
 148 files changed, 4049 insertions(+), 655 deletions(-)
