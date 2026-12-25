# PR #3132 review C

Reviewed base `6db558e2b` → head `77713876f`; retained finding verified against integrated `67b60845d` (on `bce0a5431`, including #3210).

**Summary:** 0 critical, 0 high, 1 medium, 0 low. The retained coordination file prevents an offline database-directory move from reopening. Linux x64/ext4 public-API reproduction confirms the failure and an offline sidecar-only recovery; no database byte changes were observed on refusal. Other focused public API probes passed.

## M1 — An offline folder move leaves a valid Shared database unable to reopen

- **Severity:** medium; a realistic relocation or whole-folder backup restoration fails until manual coordination cleanup. No data loss was observed.
- **At PR head:** `LiteDB/Client/Shared/SharedMemoryEnvelope.cs:82–83`; called from `SharedMemoryAuthority.ReadExisting` with `quiescent: first`.
- **At integrated top:** `LiteDB/Client/Shared/SharedMemoryEnvelope.cs:176–177`, called by `SharedMemoryAuthority.cs:325` before `CanReuse` can select an independent reset.
- **Confidence:** reproduced at `67b60845d`; traced at `77713876f` (where ABI-2 requires the explicit opt-in).

**Steps / actual / expected:**

1. On a qualified local filesystem, create `source/test.db` with `Connection=Shared;Shared Linger=0`, insert a row, and dispose every connection. Linger is disabled, so this is not D-02's accepted interval with retained open handles.
2. Reopen at its original path: the row and its value are present. Close again. `test.db-shm` and `test.db-lock` remain beside `test.db`.
3. `Directory.Move(source, target)` while every participant is closed. Open `target/test.db` with the same settings.
4. Construction throws `IOException: Shared coordination database identity/namespace mismatch.` Repeated opens cannot reset the authority. Deleting only `target/test.db-shm` offline makes the same connection succeed with the original row/value.

A fully closed database directory should be relocatable without becoming dependent on its old absolute path. At minimum the migration/file-operation guidance and exception must explain the required offline coordination cleanup. The present migration guidance discusses releasing idle participants before moving files, which does not resolve this failure.

**Trace / guard analysis:** Native admission and the coordination binding are acquired and exclusive DMS establishes that this `-shm` has no participant. `ReadExisting` calls `DecodeForReuse(..., quiescent: true)`. That decoder allows an old physical identity but unconditionally checks the namespace hash, which includes the absolute database path. It throws before `CanReuse`'s namespace comparison can return false and before the independent DB/WAL validation/reset route. The split-coordination binding still separately protects against live authorities on a different `-shm`; the proposed change must retain that protection. `SharedOneFileBootstrap_Tests.Replay_or_copied_path_cannot_authorize_another_database` deliberately tests refusal of copied metadata, but also makes a normal offline folder move fail; this usability consequence is not a settled decision in `docs/v6-decisions.md` (D-01 addresses live namespace splits).

**Evidence:** retained source `/tmp/litedb-proto/reviews/stack/round-1/pr-3132/C-sol-probe.cs`, complete output `/tmp/litedb-proto/reviews/stack/round-1/pr-3132/C-sol-probe.log`. Run:

```sh
flock -o /tmp/litedb-proto/reviews/stack/build-2.lock nice -n 10 dotnet run --project artifacts_temp/review-C/Review.csproj -c Release -p:TestingEnabled=true
```

Exit 0 (the diagnostic harness catches and reports the expected failure):

```text
FILES=test.db-shm,test.db-lock,test.db
COUNT=1; VALUE=retained
MOVE FAIL=System.IO.IOException: Shared coordination database identity/namespace mismatch.
  at LiteDB.Client.Shared.SharedMemoryEnvelope.Decode(...) ...:line 177
  at LiteDB.Client.Shared.SharedMemoryAuthority.ReadExisting(...) ...:line 325
MOVE REFUSAL PRESERVED DB=True
COUNT=1; VALUE=retained
REMOVE SHM PASS
MIXED READONLY COUNT=1
READONLY WRITE REFUSED=IOException
UNWRITABLE SHM READ COUNT=1
CONNECTION ROUNDTRIP=True
```

**Proposed fix:** Under the existing bootstrap, native admission/binding and exclusive-DMS proof, treat a recognized, validated old namespace as requiring a fresh ephemeral authority plus independent DB/WAL validation, while keeping live/unknown namespace refusal. If the deliberate offline refusal is retained, document a safe move/whole-folder restore procedure and make the exception identify the obsolete sidecar and the all-processes-closed requirement.

## Already gone at the top

- PR-head ABI-2 `Rebuild` and upgrade/auto-rebuild refusals have mapped maintenance/offline-upgrade implementations at the top.
- PR-head Linux-x64-only ABI-2 availability is superseded by platform-qualified selection and legacy fallback at the top.
- PR-head strict read-only matching for mapped local facades is relaxed for automatic default selection at the top; the mixed-access probe passed.

## Scope and limits

Read the reviewer brief, supplied agent rules, repository development/workflow/validation/data-safety/compatibility/storage-ownership rules and the integrated decision register. Read production changes around Shared construction, native/family/coordination admission, envelope bootstrap, mapping and allocation, participant registry/settings compatibility, writer publication, reader registrations/cache, query/transaction/Dispose ownership, sidecar mount checks, WAL/checkpoint signals, connection strings/settings and the related design/migration documentation. Read selected admission, bootstrap, dimensions, registry, opening-mutation, snapshot and split-sidecar test changes. Did not audit every safety-registry entry, CI script or every fault-injection test body; this is not an exhaustive audit of the full 15k-line diff.

Ran only the small public-API harness at the integrated top (net8.0, Linux x64, ext4), covering the directory move, unchanged database bytes on refusal, row/value recovery after offline shm deletion, default mixed read-only/writable facades, write refusal on the read-only facade, permission fallback for unwritable shm, and connection-string round trips including password quoting and non-default coordination settings. No full test suite, benchmark, stress run, external writes or other reviewers' reports were used. Windows/macOS runtime behavior, distinct OS accounts, actual container mount namespaces, device/power-loss recovery and .NET Framework execution were not run here. The retained move guard is platform-independent code; only Linux execution was reproduced. Netstandard2.0 build result follows below.

Netstandard2.0 compile at `67b60845d` also passed:

```sh
flock -o /tmp/litedb-proto/reviews/stack/build-2.lock nice -n 10 dotnet build LiteDB/LiteDB.csproj -c Release -f netstandard2.0 -p:TestingEnabled=true --no-restore
```

Exit 0; 29 warnings, 0 errors; elapsed 1.04 s. Complete output: `/tmp/litedb-proto/reviews/stack/round-1/pr-3132/C-sol-netstandard.log`. This is compile evidence only, not CLR/.NET Framework execution. Removed this review's generated library/harness `bin` and `obj` directories after both runs. Worktree is left detached at the integrated verification SHA; tracked files are unchanged.
