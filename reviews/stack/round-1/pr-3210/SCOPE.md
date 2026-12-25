# PR #3210, round 1: scope
Leases and dispose, on top of #3189.
- Base d178ff7d2e99dfbca554eb30bc228c6d27f5a569
- Head and top 15992ab07bd6157ec43b91974d1ee87e13536e67
- Size: 81 files, +3973 / -291 (includes the merge of dev PR #3207, commits 80111aa1c, 8e87a52a0, 1e15f7198, 4b5577d48, 13fd5cf8d: left out)
- Areas: A closing while work runs; B lease and call counting, interrupts, lock order, progress; C library users in Direct and Shared, 5.0.21, Windows; D whole diff in file order and test proof

## Product files
 LiteDB/Client/Database/LiteDatabase.Transactions.cs   |  10 +++++
 LiteDB/Client/Database/LiteDatabase.cs                |   4 +-
 LiteDB/Client/Direct/DirectFacadeLifetime.cs          |   4 +-
 LiteDB/Client/Direct/DirectProcessHost.cs             |  20 ++++++++--
 LiteDB/Client/Shared/SharedEngine.Calls.cs            |  40 +++++++++++++++-----
 LiteDB/Client/Shared/SharedEngine.Disposal.cs         |   1 +
 LiteDB/Client/Shared/SharedEngine.Handles.cs          |   2 +-
 LiteDB/Client/Shared/SharedEngine.PinRelease.cs       |   3 +-
 LiteDB/Client/Shared/SharedEngine.Readers.cs          |   2 +-
 LiteDB/Client/Shared/SharedEngine.Transactions.cs     |  21 +++++++++--
 LiteDB/Client/Shared/SharedEngine.Waiters.cs          |   4 +-
 LiteDB/Client/Shared/SharedEngine.cs                  |  39 +++++++++++++------
 LiteDB/Client/Transactions/TransactionHandles.cs      |   8 +++-
 LiteDB/Engine/Disk/DiskReader.cs                      |  31 ++++++++++++++-
 LiteDB/Engine/Disk/DiskService.Dispose.cs             |  40 +++++++++++++++++++-
 LiteDB/Engine/Disk/DiskService.WriteFailures.cs       |   9 +++++
 LiteDB/Engine/Disk/StreamFactory/FileStreamFactory.cs |  10 +++++
 LiteDB/Engine/Disk/StreamFactory/StreamPool.cs        |  97 ++++++++++++++++++++++++++++++++++++++++++-----
 LiteDB/Engine/Engine/Query.cs                         |   4 +-
 LiteDB/Engine/Engine/Rebuild.cs                       |   2 +-
 LiteDB/Engine/Engine/Transaction.cs                   | 102 +++++++++++++++++++++++++++++++++++++++++++-------
 LiteDB/Engine/Engine/TransactionCompletionGuard.cs    |   5 ++-
 LiteDB/Engine/Engine/TransactionHandle.cs             |   8 +++-
 LiteDB/Engine/EngineState.cs                          |  26 +++++++++++++
 LiteDB/Engine/LiteEngine.cs                           |   3 +-
 LiteDB/Engine/Query/QueryExecutor.cs                  | 160 +++++++++++++++++++++++++++++++++++++++++++++++++++++++++---------------------
 LiteDB/Engine/Services/LockService.cs                 |   9 ++++-
 LiteDB/Engine/Services/Snapshot.Lifetime.cs           |  24 ++++++++++++
 LiteDB/Engine/Services/TransactionMonitor.Calls.cs    | 151 +++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++++
 LiteDB/Engine/Services/TransactionMonitor.cs          | 136 ++++++++++++++++++++++++++++++------------------------------------
 LiteDB/Engine/Services/TransactionPageCleanup.cs      |   8 ++--
 LiteDB/Engine/Services/TransactionRegistry.cs         |  67 +++++++++++++++++++++++----------
 LiteDB/Engine/Services/TransactionService.Calls.cs    |  77 ++++++++++++++++++++++++++++++++++++++
 LiteDB/Engine/Services/TransactionService.cs          |  47 +++++++++++++++++++----
 LiteDB/Engine/Services/WalCommitGroup.cs              |  16 ++++++++
 LiteDB/Engine/Structures/HandleCallLifetime.cs        |   1 +
 LiteDB/Engine/Structures/TransactionLease.cs          |  20 +++++++++-
 LiteDB/Engine/SystemCollections/Register.cs           |   6 +--
 LiteDB/Engine/SystemCollections/SysDump.cs            |  13 ++-----
 LiteDB/Engine/SystemCollections/SysFile.cs            |   4 +-
 LiteDB/Engine/SystemCollections/SysFileCsv.cs         |   2 +-
 LiteDB/Engine/SystemCollections/SysFileJson.cs        |   2 +-
 LiteDB/Engine/SystemCollections/SysIndexes.cs         |   5 +--
 LiteDB/Engine/SystemCollections/SysPageList.cs        |  29 ++++++--------
 LiteDB/Engine/SystemCollections/SysQuery.cs           |   2 +-
 LiteDB/Engine/SystemCollections/SysSnapshots.cs       |   2 +-
 LiteDB/Engine/SystemCollections/SysTransactions.cs    |   2 +-
 LiteDB/Engine/SystemCollections/SystemCollection.cs   |  13 ++++++-
 LiteDB/Utils/LiteException.cs                         |  14 +++++++
 LiteDB/Utils/UninterruptedLock.cs                     |  45 ++++++++++++++++++++++
 docs/direct-process-host.md                           |  44 +++++++++++++++++++---
 docs/explicit-transactions.md                         |   4 ++
 docs/migration-v6.md                                  |   2 +-
 docs/rules/storage-ownership.md                       |  20 ++++++++++
 docs/transaction-handles/lifetime.md                  |  11 +++++-
 docs/v6-decisions.md                                  |   7 ++++
 56 files changed, 1167 insertions(+), 271 deletions(-)
