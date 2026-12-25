# PR 3187 — reviewer D

Summary: **2 medium findings**, both traced and retained at both supplied tops. Reviewed `bb3e305e0b527af61bfda39fa0da8baf7c16f63c` against `b4bd009b52201750fcf9f71e8bfe5b1dda2ac3e7`. Targeted tests were written but **not executed**: the review lock remained unavailable for over eleven minutes; I cancelled only my queued wrapper and its flock child. No build started, no test result is claimed, and no product changes remain.

## 1. Opted-in rebuild loses its admission setting; the regression and CI both hide it

**Severity: medium. Confidence: traced.**

Where at head and both supplied tops (`bce0a54311c34aaa993d814577a725a2c11b23b6`, `15992ab07`): `LiteDB/Engine/Services/RebuildService.cs:103` (replacement settings, lines 103–111). Misleading coverage: `LiteDB.Tests/Engine/DirectHostSafety_Tests.cs:141`; `.github/workflows/_reusable-ci.yml:965`; `.github/safety/contracts.json` reader-snapshot evidence for that test.

Steps: open a database on network/virtual storage with `Admission=unsafe-shared-storage`, insert a row, and call `Rebuild()`. `BuildReplacement` creates a new `LiteEngine` for the sibling `-temp` database with fresh `EngineSettings`. It copies password, collation and compact-storage settings, but never Admission. The replacement therefore uses Native, and `DirectProcessHost.Attach` → `NativeAdmission.QualifyCreation` refuses the same network/virtual volume before the replacement can be built. Expected: the explicitly opted-in rebuild succeeds and preserves the row. This also affects rebuild-dependent operations on such storage; no data-loss claim is made here.

The named regression does not exercise that condition: `UnsupportedVolume(canonical)` classifies only the original database path as network. The replacement's different path remains native and opens successfully with its incorrect default. The added `storage-admission` job forces classification for every path, but also sets `LITEDB_TEST_ADMISSION=unsafe-shared-storage`, so the incorrect replacement default becomes unsafe too. Thus both arrangements conceal the missing propagation. `RealStorageAdmission_Tests.Network_and_virtual_storage_is_refused_unless_opted_in` never rebuilds. The contract/ledger's claim that the named test establishes a network-storage rebuild preserving committed rows is therefore unsupported for the actual same-volume case.

Evidence: `D-sol-evidence/top-traces.txt` records the identical replacement construction at head and both tops. `D-sol-evidence/ReviewD_Tests.cs` contains `Opted_in_rebuild_keeps_admission_for_its_candidate`, forcing Network for the whole directory. Its two cases retain the ordinary default or reproduce CI's global unsafe default. `Existing_network_rebuild_guard_still_passes` invokes the exact original regression for comparison. These cases are authored, not run; expected outcomes from the trace are respectively refusal, success, success.

Fix: propagate `_settings.Admission` into replacement settings. Make the regression classify the whole directory and keep the ordinary Native test default, so it checks the application's actual explicit opt-in rather than a global test override.

## 2. ABI-less Direct opens resolve a symlink for classification but use it as a different host and WAL namespace

**Severity: medium. Confidence: traced.**

Where at head and both supplied tops: `LiteDB/Client/Direct/DirectProcessHost.cs:76`; `LiteDB/Client/Shared/NativeAdmission.Storage.cs:130` (`OpenUnlocked`). Existing alias guard coverage: `LiteDB.Tests/Engine/DirectHostSafety_Tests.cs:448`; ABI-less coverage: `LiteDB.Tests/Engine/UnsafeSharedStorage_Tests.cs:168` and `RealStorageAdmission_Tests.cs:75`.

Steps on a supported fallback platform without native lock ABI (for example 32-bit ARM glibc 2.27): open local `real.db`, commit and checkpoint row 1; create `alias.db` as a symlink to it; open the alias in the same process; commit row 2 through the first connection; query through the second. Both databases refer to the same data file, but the platform branch retains `Path.GetFullPath(settings.Filename)` and `OpenUnlocked` keys entries by that unresolved filename. It creates a second host rather than sharing the first. EngineSettings' file/log factories keep that filename, so the second host uses `alias-log.db`, while row 2 is committed to `real-log.db`. It consequently cannot see the first connection's current committed view. Independent writers can now act on the same data file with separate storage cores and WALs.

Expected: resolve the link and share the canonical host/data-WAL pair, or refuse the alias; do not silently open a second core. The ABI-less fallback itself is settled D-27 and is not the objection. The defect is inconsistent namespace resolution: `RequirePlatformStorage` already obtains a managed `RealPath` for classification, but does not publish that resolved path back to the settings used for host lookup and I/O. The ordinary `NativeAdmission.Normalize` path also checks aliases with a separate WAL; the ABI-less branch bypasses it.

Evidence: source traces in `D-sol-evidence/top-traces.txt`; settings factories in `LiteDB/Engine/EngineSettings.cs`; authored `Abi_less_symlink_facades_share_commits` in `D-sol-evidence/ReviewD_Tests.cs`, with a native positive control and an UnsupportedPlatform case. The latter hook covers the directory, so both filenames take the real fallback route. Expected from the trace: native case sees 2 rows, ABI-less case sees only checkpointed row 1. Not executed. Existing alias tests run only on the ordinary platform route; the real ABI-less job opens the same literal filename, so neither discriminates this case.

Fix: normalize the ABI-less settings through managed real-path resolution before deriving host, data and WAL names, retaining separate-alias-WAL and recovery checks. Add the alias case to fallback-platform coverage without granting it native admission.

## Already gone at the top

None of the retained findings is gone at either supplied top. Source equality was checked for the implicated blocks; no top-of-stack execution was performed.

## What I read and checked

Read the full 56-file diff in file order, then followed relevant callers. This included all `.github` changes (four storage scripts, workflow jobs, safety contracts and ledgers), every changed/new test and helper, production admission/classification/ABI/replacement code, and all changed documentation. Read the reviewer brief, supplied agent rules, repository development/workflow/validation/safety/data-safety/storage-ownership/compatibility guidance and D-23/D-25..D-33. Read PR text using `gh pr view`; the live PR had advanced to `1ef3e5b5a`, so its claims are context rather than proof of the instructed head. Did not read other reviewers' files or earlier review reports.

Checked CI selections against test names, conditional attributes, environment variables, early returns, child-process refusal checks, and `check_trx_executed.py`. The added jobs reject empty/skipped/failed sessions and are dependencies of Safety evidence. No separate defect is asserted in those mechanisms. Mac FAT tests provide substantive alias/refusal checks, but I did not run them.

Targeted command attempted:

```
bash /tmp/litedb-proto/reviews/stack/review-lock.sh timeout 120 dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true --settings tests.runsettings --filter 'FullyQualifiedName~ReviewD_Tests'
```

Five cases were authored (one original-guard wrapper and two two-case theories). From approximately 22:05 to 22:16 UTC on 2026-12-24 the wrapper never acquired the lock and produced no build/test output. It was cancelled with exit 143; there are **zero executed tests**, not five failures. The 120-second execution bound was never entered. The temporary source is retained under D-sol-evidence and removed from the checkout; no bin/obj outputs were created. Worktree is clean at the requested detached head.

Limits: Linux x64 source tracing and local filesystem test design only. No actual NFS/FUSE mounts, ARM/QEMU runs, Windows SMB/FAT, macOS disk images, process-death/power-loss tests, mutation campaign, full suite, or hosted-CI verification. Neither retained finding depends on an unverified macOS/Windows platform fact; the ABI-less finding depends on the documented fallback being selected and ordinary Unix symlink/data/WAL behavior. Full diff, test source, runtime information, PR metadata and top traces are in `D-sol-evidence/`.
