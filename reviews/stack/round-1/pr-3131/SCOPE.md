# PR #3131, round 1
- Phase 1: Direct host, group commit
- Base `d88022ca3bcb09828d4cabbaa5d81cca80122160` (dev), head `6db558e2b6bd85c4186390b998f27936696dd373`
- Top of the stack `bce0a54311c34aaa993d814577a725a2c11b23b6`; plus #3210 `origin/v6/fix-3208-lease-once` = `67b60845d4116bdd08e2194ad10d7855cb9fad34`
- Diff: 201 files, +17273 / -255; `LiteDB/`: 80 files, +3744 / -220
- Main files:
  - Commit/log: Engine/Services/WalCommitGroup.cs, TransactionService.cs, TransactionMonitor.cs; Engine/Disk/DiskService.{CommitGroup,WalWrite,DurableFlush,HeaderJournal,CheckpointVerification}.cs, WalFileWrite.cs, WalFileAllocation.cs, WalPadding.cs, WritebackHint.cs, Streams/ChecksummedWalStream.cs, WalPositionalReader.cs, Crc32C.cs, HeaderJournal*.cs, WalIndexService*.cs, Utils/NativeFileSync.cs
  - Direct host: Client/Direct/*, Client/Shared/{NativeAdmission,DatabaseFileLock,DatabaseLockFile,DatabaseFileIdentity,DatabasePathLock,DatabaseUnix*,DatabaseVolumePolicy}.cs, LiteEngine.cs
  - Engine/query: Delete.cs, PrimaryKeyDeleteRange.cs, Update.cs, UpdateIndexKeys.cs, FullDocumentScan*, QueryPipe.cs, Snapshot*.cs, BsonMapper.*
