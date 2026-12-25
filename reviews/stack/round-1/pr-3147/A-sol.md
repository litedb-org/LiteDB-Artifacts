# PR #3147 — focus A, data safety

## Summary

One medium finding: supported handle metadata queries omit collections and indexes created by that handle. Reproduced in Direct and Shared at head; retained by source trace at both later stack points. No confirmed committed-data-loss or atomicity defect found in the inspected paths. This is a bounded review, not a safety qualification.

Base: d1492819fb35e01df38422fbe9a15b3159decb63. Head: 5f71605a3b3be6efafde14a59b419d86af685556 (verified worktree HEAD). Stack top: bce0a54311c34aaa993d814577a725a2c11b23b6. Additional #3210: 67b60845d4116bdd08e2194ad10d7855cb9fad34.

## 1. Supported handle metadata queries omit the handle's newly created collections and indexes

**Severity: medium. Confidence: reproduced at head; traced at both later SHAs.** Limited wrong query results; no demonstrated persisted-data loss.

**Where:** At head, `LiteDB/Client/Transactions/LiteTransaction.cs:287` admits `$cols` and `$indexes`; `LiteDB/Engine/SystemCollections/SysCols.cs:13` and `SysIndexes.cs:16` enumerate only `_header.GetCollections()`. At bce0a543 those system collection implementations and line locations are unchanged. At 67b60845 the same enumeration remains in `SysCols.cs:13` and `SysIndexes.cs:13`; the latter now receives the transaction explicitly but still enumerates only committed collection names. The handle still allows both queries at both later SHAs.

**Steps and result:**

1. Begin a handle on an empty database.
2. Insert into `tx.GetCollection("new_rows")` and create an index on that collection.
3. Query `tx.GetCollection("$cols").FindAll()` or `tx.GetCollection("$indexes").FindAll()` before committing.

The new collection and all its indexes are omitted. `$indexes` returns an empty result; `$cols` lists only system collections. Meanwhile `tx.GetCollectionNames()` includes `new_rows` and ordinary queries through the handle can see its records. Expected: supported transaction-bound metadata reads include the handle's own new collection and indexes. This needs neither concurrency nor a failure and occurs in Direct and Shared.

**Trace / guard check:** `CollectionService.Add` defers inserting the collection into the header to its commit callback. `GetTransactionCollectionNames` already unions header names with the transaction's non-null collection snapshots. `SysCols` and `SysIndexes` bypass that union. The explicit allowlists in `LiteTransaction.Query` and `LiteEngine.Query` admit both names; these are documented supported inputs, not rejected operations. #3210's change to supply the transaction to `SysIndexes` does not fix its choice of collection names.

**Test:** Added `LiteDB.Tests/Engine/TransactionHandleMetadataReview_Tests.cs`, method `Handle_system_metadata_sees_its_new_collection`. Four theory cases cover Direct/Shared × `$cols`/`$indexes`. The positive control asserting that `tx.GetCollectionNames()` includes the new collection passes; all four fail at the subsequent metadata assertion. Head run: **4 failed, 0 passed, 0 skipped**, net8.0 Release with TestingEnabled=true. Complete output: `/tmp/litedb-proto/reviews/stack/round-1/pr-3147/A-sol-metadata-tests.log`. A standalone copy of the repro source is saved alongside it as `A-sol-repro.cs`.

**Proposed fix:** Enumerate the current transaction's visible collection names for both system collections, including newly created collection snapshots, and obtain index metadata from that transaction's snapshots.

## Already gone at the top

None retained for this section.

## Validation

All commands ran under the prescribed shared build lock with `nice -n 10`, from the verified head worktree. Only selected tests were run.

- `dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true --settings tests.runsettings --filter 'FullyQualifiedName~TransactionHandleInterleaving_Tests|FullyQualifiedName~TransactionHandleBinding_Tests|FullyQualifiedName~TransactionHandleCompletion_Tests|FullyQualifiedName~TransactionHandleGroupCommit_Tests'`: **27 passed, 0 failed, 0 skipped**. Covers independent handles and reopen, reentry/binding, completion/maintenance, and failing group-sync outcomes. Log: `A-sol-tests.log` in this report's directory.
- Same build/settings with filter `FullyQualifiedName~TransactionHandleMetadataReview_Tests`: **4 failed, 0 passed, 0 skipped**, as described above. Log: `A-sol-metadata-tests.log`.
- Same command with `--no-build` and filter `FullyQualifiedName~TransactionHandleCrashSafety_Tests|FullyQualifiedName~Shared_handle_commit_death_recovers_atomic_rows_indexes_and_writer|FullyQualifiedName~TransactionHandleCommitPrecondition_Tests`: **40 passed, 0 failed, 0 skipped**, duration 1 m 44 s. Covers Direct death with uncommitted spill, Shared commit death at confirmation/sync/publication/release/ack cuts (plain/encrypted, legacy/mapped), live-peer recovery and commit preconditions. Log: `A-sol-recovery-tests.log`.

## Scope and limits

Read the changed library transaction/lease/binding/lock/dispatch code, Shared handle and writer-release paths, engine commit/rollback and snapshot cleanup, surrounding collection creation/system metadata code, selected new completion/interleaving/binding/crash/group-commit tests and the handle documentation. Compared the relevant code at both later SHAs, including #3210's transaction call ownership, cutoff, lease return and commit changes. Read the supplied reviewer/agent instructions, repository development/workflow/data-safety/validation/storage-ownership rules, and relevant top-stack decisions (especially D-10 and D-22).

Did not line-review every new test, JSON safety/inventory entry, CI fixture, workflow or compatibility-tool change in this 179-file diff. Did not rerun tests on the later stack commits; persistence of the finding there is a source trace. No full suite, fuzz/stress campaign, modeled power-loss campaign, Windows/macOS, .NET Framework, ARM or AOT execution was performed. Process-death tests do not model torn writes or physical power loss. No source fix, push or external review action was performed.

Build outputs (`bin`/`obj`) created in the four built projects were removed after all test processes exited. The focused repro source remains uncommitted in the worktree and is also copied to `A-sol-repro.cs` alongside this report. HEAD remains the requested PR head.
