# Review D-sol — PR #3174

Head reviewed: PR `39a63f931` (`5f71605a3...39a63f931`), with the requested stack top `bce0a54311c34aaa993d814577a725a2c11b23b6` checked out detached.

## Findings

### The public reopen test does not prove that the parked connection is adopted

- **Severity:** medium (serious evidence gap; the test can pass while the advertised connection-reuse behavior is broken).
- **Location at PR head:** `LiteDB.Tests/Internals/SharedLingerCore_Tests.cs:47-79`, especially the assertions at lines 72-79.
- **Location at stack top:** same file and lines (`bce0a5431` is unchanged there).
- **Steps / wrong result:** Open and dispose a Shared one-file database with linger enabled, then open the same connection again. The test claims `Public_reopen_reuses_engine_mapping_and_native_admission`, but it only checks that the participant table, admission registry key, and cached `LiteEngine` snapshot are the same. It never checks that the `SharedEngine` instance parked by the first lease is the instance adopted by the second lease. If `SharedMemoryReaderTable.Parking.cs:136` is changed from `_parked = connection` to `_parked = null`, `TryAdoptParked` cannot adopt the parked engine; the second open creates a new `SharedEngine` over the still-idle participant and reuses its retained cache/mapping. The test still passes, so it would not detect the core parking/adoption behavior breaking.
- **Evidence:** Ran the focused test under the required build lock after that one-line mutation: `dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true --settings tests.runsettings --filter 'FullyQualifiedName~SharedLingerCore_Tests.Public_reopen_reuses_engine_mapping_and_native_admission'`. Result: **Passed 2, Failed 0, Skipped 0**. Restored the line; `git status` is clean. The unmutated focused linger/lease/ticker run passed **47/47**, with no skips.
- **Confidence:** reproduced.
- **Proposed fix:** Capture the first `SharedEngine` (or its `SharedConnectionLease.Engine`) before disposing the first `LiteDatabase`, then assert `Engine(second).Should().BeSameAs(firstEngine)` after reopening. Keep the existing table/cache assertions as separate checks; add a negative control that forces a non-adopting path (different fingerprint) and asserts a different engine.

## Already gone at the top

None observed in this focus area.

## Read and validation inventory

Read completely:

- Reviewer brief and `~/priv/repos/LiteDB/artifacts_temp/AGENT-RULES-sol.md`.
- `docs/rules/development.md`, `workflow.md`, `validation.md`, `safety-evidence.md`, and `storage-ownership.md`.
- The new linger/lease product files: `LiteDB/Client/Shared/SharedConnectionLease.cs`, `SharedEngine.Linger.cs`, `SharedEngine.Parking.cs`, `SharedExclusiveRequest.cs`, `SharedExclusiveRequestView.cs`, `SharedIdleStamp.cs`, `SharedIdleTicker.cs`, `SharedLogSweep.cs`, `SharedMemoryReaderTable.Linger.cs`, `SharedMemoryReaderTable.Parking.cs`, `SharedProtectedSnapshot.cs`, and `LiteDB/Engine/Disk/WalGeneration.cs`, `LiteDB/Engine/EngineSettings.Fingerprint.cs`.
- The focused test files used for validation: `LiteDB.Tests/Internals/SharedLingerCore_Tests.cs`, `SharedConnectionLease_Tests.cs`, and `SharedLingerTicker_Tests.cs`.
- `.github/workflows/p5-reachability.yml`, the checkpoint-modes section of `.github/workflows/_reusable-ci.yml`, `.github/scripts/p5_reachability_evidence.py`, `.github/scripts/check_reachability.py`, `.github/scripts/check_trx_executed.py`, and their unit tests.

Read partly (diff plus surrounding code, with targeted sections of new tests):

- The remaining changed `LiteDB/` product files, all other changed `LiteDB.Tests/` and `LiteDB.Fuzz/` files, shared-mutex harness files, and the changed CI scripts/workflows.
- The SharedLinger test family, checkpoint-mode tests, reachability-gap tests, and fuzz harness-control tests not listed above.
- The safety registries under `.github/safety`, migration/release/shared-linger/checkpoint documentation, `scripts/run-ci-tests.ps1`, and benchmark changes.

Not read at all:

- No changed file was intentionally excluded from the diff inventory, but many large unchanged files and unrelated historical tests were not opened. I did not run the full suite, fuzz campaigns, benchmarks, or hosted CI.

Validation limits: local validation was net8.0 and focused; no Windows/macOS or .NET Framework run was performed. Build output contained pre-existing warnings but the focused test run passed.
