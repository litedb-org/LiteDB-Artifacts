# PR #3131 — library behavior review C

## Summary

One medium finding; no critical, high or low findings confirmed. Reviewed PR base `d88022ca3` to head `6db558e2b`, checking retained behavior at stack `bce0a5431` plus #3210 (`67b60845d`). Runtime evidence below uses a private detached checkout at `67b60845d`. No commits, pushes or remote mutations.

## Findings

### C1. Creating a database now requires directory listing permission on Linux

**Severity:** medium. **Confidence:** reproduced at the stack tip; traced at the PR head.

**Where:** `LiteDB/Client/Shared/DatabaseFileIdentity.cs:48` at both `6db558e2b` and `67b60845d`. Head caller: `LiteDB/Client/Shared/DatabaseVolumePolicy.cs:79`; stack caller: the same file at line 216, through `NativeAdmission.Storage.cs:149` and `DirectProcessHost.cs:90`.

A Unix directory can permit creating and opening known filenames without permitting directory listing. This is a valid configuration for an application-specific directory that hides names from another account. Set such a directory to owner mode `0300` (write/search), and create a database at a known path inside it using `new LiteDatabase(path)`. The released 5.0.21 library creates the database, inserts a document and returns count 1. The reviewed stack throws `UnauthorizedAccessException` before opening the database, even though ordinary file creation and reads succeed with the same permissions.

The new volume probe opens the parent directory with `O_RDONLY | O_CLOEXEC`. Opening that directory for reading requires its read/list permission, which is not required for creating a database file within it. At the PR head, `NativeAdmission.Open` catches the missing-file result and calls `RequireNativeDirectory`, which calls this same `OpenDirectory`. At the stack tip, `DirectProcessHost.Attach` calls `QualifyCreation` before creating the file, reaching the same directory open. No fallback handles EACCES. This is on local Linux storage, not a network-storage refusal covered by D-23/D-25.

**Evidence:** `C-sol-permissions/C-sol-Program.cs` and `C-sol-permissions.log`. The harness loads the released `~/.nuget/packages/litedb/5.0.21/lib/netstandard2.0/LiteDB.dll` and the local stack's Release/net8.0 library into separate assembly load contexts. Both use a fresh mode-0300 directory and the same public insert/count SQL. Its raw-file control also verifies the operating system permits the intended access. Completed output:

```text
5.0.21.0: raw file control=readable
5.0.21.0: LiteDB rows=1
0.0.0.0: raw file control=readable
0.0.0.0: UnauthorizedAccessException: Database directory access denied: /tmp/C-sol-permissions-...
   at LiteDB.Client.Shared.DatabaseFileIdentity.OpenDirectory(String directory) ...:line 53
   at LiteDB.Client.Shared.DatabaseVolumePolicy.QualifyDirectory(String filename) ...:line 216
   at LiteDB.Client.Shared.NativeAdmission.QualifyCreation(EngineSettings settings) ...:line 149
   at LiteDB.Client.Direct.DirectProcessHost.Attach(EngineSettings settings) ...:line 90
```

`0.0.0.0` is the repository's detached-worktree assembly version; its source revision is `67b60845d`. The harness exited 0 after recording both outcomes and restored directory permissions before deleting its own temporary directories.

**Proposed fix:** inspect directory metadata without requiring read/list access (for example an appropriate metadata-only directory descriptor on Linux), retaining the existing pre-creation storage check. Add a Unix permission regression that compares raw file access and database creation with directory search/write permission but no read permission.

## Already gone at the top

No additional independently confirmed head-only defects retained. Mapper cloning and legacy read-only/transaction policy were checked against D-35/D-37; the top has intentionally superseded those earlier behaviors.

## Validation

All commands use `flock -o /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10`.

1. `dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true --settings tests.runsettings --filter 'FullyQualifiedName~PrimaryKeyDeleteRange_Tests|FullyQualifiedName~UpdateIndexDiff_Tests|FullyQualifiedName~FullDocumentScan_Tests|FullyQualifiedName~FullDocumentScanFailure_Tests|FullyQualifiedName~EnsureIndexExisting_Tests'`: **102 passed, 0 failed, 0 skipped**, 25 seconds. Log: `C-sol-tests.log`.
2. `dotnet run --project /tmp/litedb-proto/reviews/stack/round-1/pr-3131/C-sol-permissions/C-sol-permissions.csproj -c Release -- ~/.nuget/packages/litedb/5.0.21/lib/netstandard2.0/LiteDB.dll /tmp/litedb-C-sol-3131/LiteDB/bin/Release/net8.0/LiteDB.dll`: completed; paired compatibility failure above. Log: `C-sol-permissions.log`.
3. Optional additional mapper/scan-lifetime/connection-string test command was cancelled while its `flock` process was still blocked in `locks_lock_inode_wait`; no test process had started. It supplies no test evidence. All tests actually started in this review completed.

## Scope and limits

Read the change inventory and production changes covering mapper serialization/document capacity, update key diffing, index ensures, primary-key range deletion, adaptive full-document filtering, query completion, system collections, engine facade/settings/host lifetime, transaction ownership and dependency tickets, native file identity/admission and platform bindings, WAL write/sync/allocation/checkpoint verification, and their callers. Read the relevant focused tests, Direct host/group-commit/release documentation and v6 decision register. Read repository development/workflow/validation/data-safety/mapping/query-execution/compatibility rules.

Did not inspect every line of the 20,172-line patch: benchmark tools/gates, CI orchestration, safety-ledger JSON, fuzz repinning machinery and many concurrency/fault test bodies received inventory-level inspection only. The complete original patch is retained as `C-sol-full.diff`. This is a focused behavior review, not full storage-protocol qualification.

Runtime validation is Linux x64 on .NET 8. Windows, macOS, ARM, .NET Framework and netstandard2.0 execution/builds were not independently run. No full suite, stress test, benchmark, power-cut campaign or hosted CI was started. The compatibility harness checks the specific 5.0.21 permission case, not all source/API or persisted-file compatibility.

Cleanup: removed only the `bin` and `obj` directories created by this review in its private detached checkout and permission-harness directory. Reproduction sources and completed logs remain beside this report. The shared starting checkout was left unchanged.
