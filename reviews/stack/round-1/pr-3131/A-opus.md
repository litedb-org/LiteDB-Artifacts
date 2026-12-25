# PR #3131, focus A (data safety), reviewer A-opus

Base d88022ca3, head 6db558e2b, top bce0a5431 + 67b60845d.
Status: complete. Result: 0 critical, 0 high, 1 medium, 0 low.

"Top" here is a local, unpushed merge of 67b60845d into bce0a5431 (cfdf73440). Seven files conflicted
and were resolved with `-X theirs`, so the #3210 side won. `RebuildService.cs` was not among them, and the
finding is the same in both parents.

## Findings

### 1. Rebuild, auto-rebuild and the v4 upgrade always fail on storage opened with `Admission=unsafe-shared-storage`

- **Severity:** medium. The opt-in is the only way to open a database on network, virtual or unknown storage
  (D-23). There the whole rebuild path is unusable, including the recovery path. No data is lost.
- **Where:** top `LiteDB/Engine/Services/RebuildService.cs:103` (candidate `EngineSettings`). At the PR head the same
  code is at line 102, but it is **not a defect there**: head's `DirectProcessHost.cs:64` opens every file with
  `allowUnqualified: true`. The defect arises where the opt-in was added (c02677afc, phase 7 storage), so the fix
  belongs in that layer.
- **Steps:** database on NFS/SMB/FUSE/9p, connection string with `Admission=unsafe-shared-storage`, then one of
  1. `db.Rebuild()` (Direct or Shared),
  2. open with `AutoRebuild=true` when the file is marked invalid,
  3. open a LiteDB 4 file with `Upgrade=true`.
- **Wrong result:** `IOException: Database admission refused: The database '…/test-temp.db' is on network storage
  (nfs4) … set Admission=unsafe-shared-storage …`. The message asks for the option the caller has already set.
  In case 1 the engine has been closed before the failure. In cases 2 and 3 the open itself fails, and the
  cause does not go away on a retry.
- **Expected:** the operation works as on a direct open. D-23 says the opt-in "keeps the former D-23 behaviour (dev and
  5.0.21 parity across processes)".
- **Cause:** `BuildReplacement` opens the candidate `<name>-temp` with new `EngineSettings` and does not copy
  `_settings.Admission`. `DirectProcessHost.Attach` -> `NativeAdmission.QualifyCreation`
  (`NativeAdmission.Storage.cs:149-151`) then classifies the directory and refuses.
- **Why the existing test passes:** `DirectHostSafety_Tests.Network_storage_opens_creates_and_rebuilds_with_the_unsafe_shared_storage_opt_in`
  (`DirectHostSafety_Tests.cs:141`) uses `AdmissionTestHooks.UnsupportedVolume(canonical)`, which marks only the
  database path as network storage. The `-temp` file still counts as local. The network/virtual leg of
  `RealStorageAdmission_Tests` does not rebuild.
- **Evidence:** `A-opus-Rebuild_Tests.cs` marks the whole directory as network storage with
  `AdmissionTestHooks.VolumeUnder`. At the top all 4 cases fail with the message above (rebuild Direct, rebuild
  Shared, auto-rebuild, v4 upgrade): `A-opus-Rebuild_Tests.failed-output.txt`. With the one-line fix
  (`A-opus-Rebuild_fix.diff`) all 4 pass, as do the 16 `DirectHostSafety_Tests` (20 passed):
  `A-opus-Rebuild_Tests.with-fix-output.txt`.
- **Confidence:** reproduced with the simulated storage class (net10.0, Linux), not on a real network mount.
- **Fix:** set `Admission = _settings.Admission` in the candidate settings. Change the existing test to
  `VolumeUnder` for the directory, and add auto-rebuild and v4 upgrade cases.

## Already gone at the top

Nothing. No defect was found in the PR head that a later layer removes.

## Read

In full or nearly so, at the top, plus the engine diff d88022ca3..6db558e2b:

- Commit and log: WalCommitGroup, DiskService (all parts), ChecksummedWalStream/-Factory, WalPositionalReader,
  WalFileWrite, WalFileAllocation, WalPadding, WritebackHint, WalChecksum, Crc32C, WalGeneration, NativeFileSync.
- Recovery and checkpoint: WalRecovery, WalRetirement(+Reader), HeaderJournal (+Checkpoint, +LegacyTail),
  WalIndexService (all parts), DataChecksumPolicy.
- Transactions: TransactionService (+Rollback, +Calls), TransactionMonitor(+Calls), TransactionPageCleanup,
  Engine/Transaction, EngineState, LiteEngine open/close, Snapshot read path.
- Rebuild and upgrade: Rebuild, RebuildService, RebuildRecovery, MappedRebuildRecovery, Recovery, Upgrade,
  FileReaderV8 (open and checksum part).
- Host: DirectProcessHost, DirectFacadeLifetime, DirectHostSettings, NativeAdmission (main, Storage, Unqualified,
  part of Replacement), DatabaseFileLock (head version).
- Other parts of the diff: Delete, PrimaryKeyDeleteRange, IndexRange, Update, UpdateIndexKeys, Index, full-document
  scan, QueryExecutor, LiteFileStream, mapper and system collection changes.
- Docs: group-commit; parts of direct-process-host, storage-support, checkpoint-modes, mvcc-checkpoint, v6-decisions.

Traced by reading, no defect found: a commit is acknowledged only after its sync; readers stay below the durable
version; checkpoint with pending commits; engine stop after a failed append or sync; torn and stale frames after
salt rotation; reuse of the verified log body; preallocated space after a crash; the delete-range and update-index
rewrites.

## Not read

- NativeAdmission.Folder/PathFence, the document-reading part of FileReaderV8, FileReaderV7, IndexMigration (only the
  stale-key part was read; it comes from dev).
- Most test files, and whether the PR's tests cover each crash point.

## Could not be checked

- Windows and macOS paths (overlapped write, FileAllocationInfo, F_FULLFSYNC): read only, not run.
- Real power loss, real I/O errors and real network mounts. No crash or fault-injection tests were run, so the
  statements on commit, log and recovery rest on reading. The only tests run were the ones named in finding 1.
