# PR #3187 review — B: concurrency and lifetime

Summary: 1 medium finding, 0 critical/high/low findings. Confidence: traced; execution blocked by occupied shared build slots. Head bb3e305e0b527af61bfda39fa0da8baf7c16f63c; base b4bd009b52201750fcf9f71e8bfe5b1dda2ac3e7. Top checks: bce0a54311c34aaa993d814577a725a2c11b23b6 and 15992ab07.

## Findings

### Rebuild drops the storage opt-in when opening its replacement

- Severity: medium. Confidence: traced (not reproduced).
- Head and both supplied tops: `LiteDB/Engine/Services/RebuildService.cs:103`; the replacement settings omit `Admission` at all three revisions.
- Steps: open a database on network/virtual storage with `Admission=unsafe-shared-storage`, insert a document, call `Rebuild()` (also used for password/collation changes). The replacement is created in the same directory but opens with the default native admission mode. Its directory classification refuses it, so rebuild throws despite the explicit opt-in. Expected: the replacement inherits the storage permission and completes while preserving the original data.
- Trace: `BuildReplacement` creates `new EngineSettings` with only Filename/RebuildCandidate/CompactStorage/Collation/Password → `LiteEngine` → `DirectProcessHost.Attach` → `QualifyCreation` → `QualifyDirectory` → default admission refuses network storage. `RebuildCandidate` suppresses diagnostics but does not confer the opt-in. Both top revisions retain the same initializer.
- Coverage issue: `DirectHostSafety_Tests.Network_storage_opens_creates_and_rebuilds_with_the_unsafe_shared_storage_opt_in` forces only the main path, so the candidate is classified as local; the environment CI variant sets a process-wide default admission override, which masks the missing propagation.
- Evidence files: `B-sol-evidence/Program.cs`, `Repro.csproj`, `README.md`, and `rebuild-head.log`. The single targeted build/run command was cancelled while waiting for a shared build slot; no build or test started. No passing/failing execution result is claimed.
- Proposed fix: pass `_settings.Admission` into replacement settings and force the whole directory in the regression, without the global default-admission test override.


## Already gone at the top

- A writable Shared opener can inherit the first read-only opener’s read-only admission descriptor and later fail an exclusive conversion with EBADF (POSIX write-lock requirement); both supplied tops add `NeedsWritableLock`/`MoveLocks` before joining (`NativeAdmission.cs:140`, `NativeAdmission.Replacement.cs:10–36`). Traced, not executed; native admission joining itself predates this PR.

## Coverage and limits

Read the PR production-code changes and surrounding admission/host/rebuild paths, changed tests and harnesses, classification and native bindings, CI scripts/workflow, safety metadata, storage documentation and owner decisions D-23/D-25/D-26/D-30/D-33. Checked relevant code against bce0a54311c34aaa993d814577a725a2c11b23b6 and 15992ab07. Wrote a targeted one-process reproduction and submitted its build/run through `build-lock.sh`. All slots remained occupied; cancelled only this queued wrapper before it acquired a slot. No build/test started and no bin/obj directories were created by this review. No repository code modified.

Could not execute macOS, Windows, 32-bit ARM, mounted FUSE/NFS/FAT or power-loss scenarios on this Linux workstation; no platform-specific defect is asserted from a guessed OS fact. Did not run the suite, benchmarks, stress, hosted CI, or inspect other reviewer reports. This review is not a proof of all storage safety invariants.
