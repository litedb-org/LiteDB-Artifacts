# Review A — data safety

Head under review: `bb3e305e0b527af61bfda39fa0da8baf7c16f63c` (base `b4bd009b52201750fcf9f71e8bfe5b1dda2ac3e7`). The same defect is present at the stack top `bce0a54311c34aaa993d814577a725a2c11b23b6`.

## Findings

### ABI-less opens rebuild the symlink itself and split one database into two files

- **Severity:** high (unusual but realistic platform/path combination; committed data diverges)
- **Where:** head [`LiteDB/Client/Direct/DirectProcessHost.cs:71-78`](~/.t3/worktrees/LiteDB/t3-9db57052-9758870c70ac74ef/LiteDB/Client/Direct/DirectProcessHost.cs:71), top `bce0a54311c34aaa993d814577a725a2c11b23b6` at the same lines; shared opens take the analogous branch in [`LiteDB/Client/Shared/NativeAdmission.Unqualified.cs:117-123`](~/.t3/worktrees/LiteDB/t3-9db57052-9758870c70ac74ef/LiteDB/Client/Shared/NativeAdmission.Unqualified.cs:117).
- **Steps and wrong result:** On a platform without the native lock ABI (for example 32-bit ARM with an unavailable binding, x86 Linux, or another Unix), create `real.db`, then a symlink `alias.db -> real.db`. Open `alias.db` and call `Rebuild()`. `DirectProcessHost.Attach` handles the platform case by applying only `Path.GetFullPath` and then `RequirePlatformStorage`; it never calls `NativeAdmission.Normalize`, so the engine keeps `alias.db` as `EngineSettings.Filename`. `RebuildService` derives its `-temp`, `-backup`, WAL, and recovery-marker names from that alias and uses `File.Move` on it. On Unix, that renames the symlink itself and installs a regular replacement at `alias.db`; `real.db` remains the old database. Subsequent opens through the alias and the real path therefore use different physical databases and can accept conflicting writes. A crash during this rebuild is also unguarded: `RebuildRecovery.Begin` writes `alias.db-rebuild`, while the next `EnsureAvailable` canonicalizes `alias.db` to `real.db` and looks only for `real.db-rebuild`, so it can admit the partially installed state.
- **Expected:** All file-backed paths, including ABI-less ones, must bind data, WAL, temp, backup, and recovery marker to the same resolved physical filename. Rebuilding through an alias must update the target database or refuse the alias; it must never leave two live copies.
- **Evidence:** Full code trace above. I prepared a focused repro test (not run because the shared build lock remained occupied by existing long-running test jobs) at [/tmp/litedb-proto/reviews/stack/round-1/A-sol-evidence/UnsafeSharedStorage_Tests.with-symlink-repro.cs](/tmp/litedb-proto/reviews/stack/round-1/A-sol-evidence/UnsafeSharedStorage_Tests.with-symlink-repro.cs), `A_platform_without_the_native_lock_abi_rebuild_through_symlink_keeps_the_target`: create target and symlink, force `UnsupportedPlatform`, rebuild via symlink, insert through alias, then assert the target sees both records. The implementation leaves the target with only the pre-rebuild record by the traced rename behavior.
- **Confidence:** traced (the same branch is unchanged at the stack top; the test was not executed because `/tmp/litedb-proto/reviews/stack/build-lock.sh` was queued behind active jobs).
- **Proposed fix:** Resolve and store `DatabaseFileIdentity.CanonicalPath`/managed `RealPath` in `settings.Filename` before entering the ABI-less host path, and use that resolved path consistently for the WAL and all rebuild sidecars. Add the symlink rebuild regression on the ABI-less hook and a crash-marker retry assertion.

### netstandard2.0 ABI-less builds do not resolve symlinks before storage classification

- **Severity:** medium (a supported target can silently bypass the default network/virtual-storage refusal)
- **Where:** head [`LiteDB/Client/Shared/NativeAdmission.Unqualified.cs:89-107`](~/.t3/worktrees/LiteDB/t3-9db57052-9758870c70ac74ef/LiteDB/Client/Shared/NativeAdmission.Unqualified.cs:89), unchanged at top `bce0a54311c34aaa993d814577a725a2c11b23b6`.
- **Steps and wrong result:** Build the library for its supported `netstandard2.0` target and run it on an ABI-less platform such as x86 Linux. Open a path on a local mount that is a symlink into an NFS/SMB/virtual mount. `RequirePlatformStorage` calls `RealPath` before `DatabaseVolumePolicy.Mount`, but the `#else` implementation for `netstandard2.0` returns only `Path.GetFullPath`; it never follows the symlink. The mount table therefore classifies the link's local mount and the default open proceeds without native admission, even though the physical database is on refused network/virtual storage. A second host can write through the real target without LiteDB's process-only host knowing.
- **Expected:** The ABI-less path must resolve the physical target on every supported target before classification, or refuse when it cannot resolve it.
- **Evidence:** Conditional compilation is explicit in the cited method; `LiteDB.csproj` still targets `netstandard2.0`. I could not run x86 Linux or a network mount in this environment, so this finding depends on that platform/framework combination.
- **Confidence:** traced (top unchanged; platform-specific execution not available).
- **Proposed fix:** Provide a netstandard-compatible symlink resolver (or use the already-bound `realpath` entry point when available, with a conservative refusal when unavailable) and add a netstandard2.0 ABI-less symlink-to-network classification test.

## Already gone at the top

(None.)

## Scope and evidence

Read the complete PR diff, the storage/data-safety, development, workflow, compatibility and storage-ownership rules, and `docs/v6-decisions.md` (D-23, D-25, D-26, D-30, D-33). Inspected the corresponding ABI-less, admission, replacement, volume-classification, and rebuild code at the PR head and stack top. The focused repro was written but could not be run because the required shared build lock was occupied by existing long-running test jobs. I did not run the full suite, platform-specific macOS/Windows tests, or any device/network-storage tests.
