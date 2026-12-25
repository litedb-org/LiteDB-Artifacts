# PR 3187 review C

Summary: four medium findings: three reproduced with targeted Linux harnesses and one documentation defect checked against Microsoft platform documentation. No critical/high/low findings. Reviewed head bb3e305e0b527af61bfda39fa0da8baf7c16f63c against b4bd009b52201750fcf9f71e8bfe5b1dda2ac3e7. Each remains at bce0a54311c34aaa993d814577a725a2c11b23b6 and 15992ab07 (origin/v6/fix-3208-lease-once). Focus: library users and platforms.

## 1. Rebuild drops the storage opt-in when opening its temporary database

Severity: medium. Head and top: `LiteDB/Engine/Services/RebuildService.cs:103-110`.

Steps: open a database on NFS/SMB/FUSE with `Admission=unsafe-shared-storage`, insert a row, call `Rebuild()`. The replacement engine is constructed from fresh settings with no `Admission`; it defaults to Native. Its temporary file lives on the same refused volume, so DirectProcessHost.QualifyCreation refuses the rebuild. Expected: the explicit opt-in follows the database's rebuild candidate. This also affects callers that rebuild to change password/collation or compact files. The current facade is then disposed (a read throws "This engine instance already disposed"); after closing it, a fresh opted-in open preserves the committed row. No data loss claimed.

Evidence: `BuildReplacement` copies filename, compact storage, collation and password, but not Admission; `RebuildCandidate=true` suppresses warnings and does not change policy. `DirectHostSafety_Tests.Network_storage_opens_creates_and_rebuilds_with_the_unsafe_shared_storage_opt_in` misses it because `UnsupportedVolume(canonical)` forces only the main path, leaving the temporary path local. The CI forced-storage job instead changes the default Admission process-wide, also hiding this omission.

Confidence: reproduced on both the netstandard2.0 and net8.0 library builds at the PR head, using ForcedVolume for all paths to model one network volume. `C-sol-evidence/netstandard-results.log` and `modern-results.log` show the refusal of `test-temp.db`, the disposed current facade, and `COLD REOPEN COUNT: 1`. Proposed fix: copy `_settings.Admission` into replacement settings. Force the whole directory to network in the regression, leave the test default Native, and explicitly opt in only the outer database; assert rebuild and reopen preserve data.

## 2. netstandard2.0 ABI-less opens classify the symlink's mount instead of its target

Severity: medium. Head and top: `LiteDB/Client/Shared/NativeAdmission.Unqualified.cs:89-107` (especially the `#else return path`).

Steps: use the netstandard2.0 assembly on a Linux platform without the native lock ABI (for example 32-bit ARM with glibc 2.27). Have a directory symlink on local storage point into an NFS or FUSE mount; open its database through the symlink without an Admission opt-in. `RequirePlatformStorage` calls `MountTableVolume`, which calls `RealPath`. The netstandard build returns only Path.GetFullPath, and the mount lookup consequently sees local storage. The database opens with a platform warning, without the required explicit unsafe opt-in, and experimental checkpoint modes can also be admitted. Expected: classify the real file's mount and refuse the open, as D-27 and all four storage/migration docs promise.

Evidence: the symlink resolution loop is compiled only under NET6_0_OR_GREATER. The existing symlink test has the same guard, so neither the netstandard implementation nor its consumers are covered. The fallback is unchanged at both supplied tops.

Confidence: reproduced against the netstandard2.0 library at the PR head with an actual directory symlink, UnsupportedPlatform=true, and a target-dependent ForcedVolume hook (real path network, alias path local). `netstandard-results.log` ends with `SYMLINK OPEN ACCEPTED` for the alias while the direct target is refused. The net8 library is a positive control: `modern-results.log` refuses both paths under the same setup. This demonstrates the wrong path supplied to classification; no real NFS mount was used. Proposed fix: provide target resolution for the netstandard runtime path independently of the lock ABI, or fail closed when a target's storage cannot be established; test the shipped netstandard assembly against a real directory symlink. This finding depends on Linux symlink and mount-table semantics, not an untested Windows/macOS fact.

## 3. Coordinated opens discard storage status and admit prohibited checkpoint modes

Severity: medium. Head and top: `LiteDB/Client/Shared/NativeAdmission.Storage.cs:159-182`.

Steps: construct a CoordinatedEngine on network/virtual storage with `Admission=UnsafeSharedStorage`, `CheckpointSyncs=2`, `CheckpointSyncsExperimental=true`, then insert. `RequireStorage` permits the opted-in open and warns, but never sets `settings.NativeAdmissionOff`. The unsupported-platform branch similarly discards `RequirePlatformStorage`'s return value. CoordinatorHost clones these settings and sets BypassDirectHost=true, so no later admission populates that state. `EffectiveCheckpointSyncs` rejects unsafe modes only by inspecting NativeAdmissionOff; null passes. Expected: reject modes 2/1 on opted-in storage and on unclassified ABI-less storage, as documented; report the effective storage reason in `$database`.

Evidence: `CoordinatedEngine.cs:54` -> `RequireStorage` -> `CoordinatorHost.cs:70,85-86` -> `EngineSettings.cs:331`. Both methods and the missing assignment remain at the supplied tops. `SysDatabase.cs:29` consequently reports `none` with no reason for this physical opted-in file. The new coordinated test checks only that a default refusal occurs and an opted-in insert works, with no checkpoint-mode or diagnostic assertion.

Confidence: reproduced at the PR head with the net8.0 library and ForcedVolume=network. `modern-results.log` prints `DIRECT MODE 2 CONTROL: NotSupportedException`, `COORDINATOR MODE 2: ACCEPTED INSERT`, and `LOCAL COORDINATOR MODE 2 CONTROL: ACCEPTED INSERT`. The diagnostic consequence is traced through SysDatabase; the runtime test exercises the mode-2 insert. Proposed fix: retain the effective storage status in the coordinator settings before constructing either host or snapshots, and validate checkpoint settings against it. Add a coordinated mode-2 refusal test plus a local-storage positive control.

## 4. The Azure migration workaround puts the database on disposable storage

Severity: medium. Head: `docs/migration-v6.md:154`; both supplied tops: `docs/migration-v6.md:205`.

Steps: an existing Azure App Service user meets the new refusal on `/home`/`D:\home` and follows the suggested local alternative, moving the database to `/tmp` or `D:\local`. The guide introduces these alternatives as the better fix and never says that these particular locations are temporary. Writes now succeed, but App Service can discard the database during ordinary restarts/instance replacement; scaled instances also have independent local files. Expected: migration guidance must not present ephemeral storage as a persistent database replacement without explaining the loss of persistence.

Evidence/platform facts: Microsoft's [App Service OS documentation](https://learn.microsoft.com/en-us/azure/app-service/operating-system-functionality#types-of-file-access-granted-to-an-app) says `%SystemDrive%\local` is temporary and changes do not persist across app restarts. Microsoft's [custom-container storage documentation](https://learn.microsoft.com/en-us/azure/app-service/configure-custom-container#use-persistent-shared-storage) likewise says data outside `/home` or mounted Azure storage paths is not persistent during restarts. These are the exact Windows/cloud and Linux/container platform facts this finding depends on; no Azure deployment was run here. The recommendation remains unchanged at both tops.

Confidence: traced/documented. Proposed fix: explicitly label these paths suitable only for disposable databases/caches, explain persistence and scale-out limitations, and direct persistent workloads to persistent storage or an appropriate hosting/storage setup. Keep the existing single-writer unsafe opt-in description as the option for users retaining their existing persistent share.

## Already gone at the top

None of the above.

## Scope and limits

Read the reviewer brief, AGENT-RULES-sol, development/workflow/validation/data-safety/compatibility rules; PR body; D-23/D-25/D-26/D-30/D-33 and surrounding decisions; production changes and surrounding admission/host/coordinator/rebuild/settings code; classification, opt-in and platform tests; storage CI scripts/workflow; all four requested storage/migration documents. Reviewed safety registry changes for their relevant claims; did not independently verify every registry reference or hosted run. No other review files were consulted.

Not run here: Windows, macOS, 32-bit ARM hardware/emulation, Framework CLR, Native AOT publishing, real network/FUSE mounts, full suites, benchmarks or stress. The platform classification tables for Windows/macOS were traced, not exercised; finding 4 depends on the documented Azure temporary-storage semantics stated above; no other finding depends on a new Windows/macOS platform assumption. Targeted Linux harness sources and logs are in `C-sol-evidence/`. All tests use head bb3e305e, Release, TestingEnabled=true; the library targets netstandard2.0 and net8.0 were each built, then loaded by a net8.0 consumer. No environment-wide default opt-in was used. The first build command failed due to a harness framework override (NETSDK1005), not product compilation; the first execution reproduced rebuild but stopped at the intentionally unhandled disposed-facade read. Both artifacts are retained. The final `run2.log` command completed with exit 0: both library and both consumer builds succeeded; both harnesses completed. It reproduced three distinct defects with the stated controls; this is not a passing regression suite or hosted CI claim.

Final execution command (120-second cap across the small sequential builds and runs):

```sh
bash /tmp/litedb-proto/reviews/stack/review-lock.sh timeout 120s bash /tmp/litedb-proto/reviews/stack/round-1/pr-3187/C-sol-evidence/run.sh
```

The first lock wait was 858 seconds; the final run acquired the lock immediately. Build outputs created by this reviewer were removed after recording their SHA-256 values in `C-sol-evidence/binaries.sha256`. No source changes, commits, pushes or external PR/CI writes.
