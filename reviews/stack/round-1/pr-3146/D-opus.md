# PR #3146 round 1, focus D (Opus)

Base 77713876f, head d1492819f, top bce0a5431.

No defect in the product found. Two findings, both low, both in the evidence.

## 1. Five "legacy Shared" same-thread tests open the one-file protocol, so the contract evidence for the lease-file protocol is not what it says

- Severity: low
- Head and top (the three files are identical in both):
  - `LiteDB.Tests/Engine/SameThreadMaintenance_Tests.cs:16-17,72`
  - `LiteDB.Tests/Engine/SameThreadTransactionCrosscheck_Tests.cs:21,42,75,122`
  - `LiteDB.Tests/Engine/SameThreadTransaction_Tests.cs:34` (`Legacy_shared_peer_write_...`)
  - `.github/safety/contracts.json:602,604` at the head, `:1387,1389` at the top
- Steps: run the rows named `"legacy"` on .NET 8+ on any qualified platform (all x64/ARM64 legs of the PR tier).
  The rows open `new ConnectionString { Connection = ConnectionType.Shared }` and never set `SharedOneFile = false`.
  This PR made one-file the default, so the rows open the mapped protocol.
- Wrong result: the `"legacy"` rows repeat the `"mapped"` rows. The contract `shared-one-file` claims for the first two
  tests "Foreign Direct and **legacy Shared** Checkpoint/Rebuild refuse with 141" and "Direct and **legacy Shared** foreign
  pragma writes ... throw 141". The ledger entry `p3j-remove-experimental-same-thread-wait-option` justifies four removed
  tests with "the retained Direct, legacy Shared and mapped Shared tests". On these legs nothing tests refusal of a
  lease-file peer write, checkpoint or rebuild on the owner's thread; a regression there would stay green.
- Expected: the rows select the lease-file protocol, as this PR did for `SharedRetryWriterRelease_Tests`,
  `SharedMutexOwnerLostCommand_Tests` and others.
- What limits it: Windows x86 (full tier only) falls back to the lease-file protocol, so the rows are real there. The net481
  leg runs `SameThreadTransaction_Tests` with it; the other two files are `NET8_0_OR_GREATER` only.
  With `SharedOneFile = false`, `LegacySharedImplicitAbort_Tests` covers a refused pragma write and `SharedRetryWriterRelease_Tests`
  a refused peer `BeginTrans` inside a callback. **The product is correct today**:
  my probe ran write, checkpoint, rebuild, pragma and implicit abort with `SharedOneFile = false`; the first four gave 141, and
  after the abort the peer could write.
- Evidence (temporary test, 10 of 10 passed together with `SharedMutexOwnerLostCommand_Tests`, net10.0 Linux x64):
  ```
  Legacy_rows_of_same_thread_tests_open_one_file
    MappedTestFile 'legacy' row: test.db-shm,test.db-lock          (no test.db-readers)
    TempFile Legacy_shared_...: litedb-....db-lock,litedb-....db-shm
  Real_lease_file_same_thread(write|checkpoint|rebuild|pragma|abort)   Passed
  ```
- Confidence: reproduced
- Fix: set `SharedOneFile = false` where `mode == "legacy"` and in `Legacy_shared_peer_write_...`; assert in each that
  `<file>-shm` does not exist. `Foreign_thread_writer_still_waits_and_succeeds_after_commit` needs the same decision.

## 2. The safety registry still describes ABI-2 as an unqualified opt-in

- Severity: low
- Head, all still present at the top:
  - `.github/safety/contracts.json:1149` (top `:2244`), `gaps` of `shared-one-file`: "ABI-2 remains opt-in ... Windows,
    Linux ARM64 ... remain unqualified"
  - `.github/safety/fault-points.json`, `gap` of `BootstrapStage`, `PublicationStage`, `RequestStage`, `MaintenanceStage`,
    `MappedRebuildStage`, `FinalCloseStage`: "Linux x64 only" or "Linux x64 modern runtimes". This PR adds the last four.
  - `.github/safety/markers.json`, `faultPointGates`: `BootstrapStage`, `AllocateFile`, `MapFile`, `AdmissionStage`, `WriteRetry`, `RequestStage`,
    `MaintenanceStage`, `MappedRebuildStage` and `FinalCloseStage` are only `advisory` because "default-mode fuzz does not enable" ABI-2.
    The `shared` target of this PR uses the default, which is ABI-2.
  - `LiteDB.Fuzz/README.md:396-404` and `LiteDB.Fuzz/Targets/SharedProcessFuzzer.cs:65-67` start peers only after the crash worker
    of the two WAL-clear cuts, "because mapped truncation requires exclusive mapping ownership". That is no longer the rule:
    `SharedProtocolDefaults.TruncateWithPeers` is `true` and `docs/shared-one-file-ownership.md` describes truncation next to attached processes.
  - The contract `safety-machinery` cites `SharedOneFileRebuildPowerLoss_Tests#Every_durable_directory_image_...` (head `:537`). The test proves
    recovery of a rebuild, nothing about oracles, markers or workflows. It is cited correctly in three other contracts.
- Wrong result: the registry contradicts `docs/release-notes.md` and `docs/shared-one-file-ownership.md`. A reader cannot tell which limits
  still hold, the gates stay advisory for a reason that is gone, and the fuzz target leaves out the crash in WAL clear beside attached peers.
- Expected: the registry names the limits that hold now.
- What limits it: `SharedOneFileTruncateCrash_Tests` kills a writer at each truncation step with processes attached, so that case has a proof.
- Confidence: traced (script over the four JSON files at both commits)
- Fix: rewrite the `gaps` and `gap` texts for the qualified default, check again whether the listed gates can now be enforced, let the fuzz
  target start peers first for the WAL-clear cuts (or give the true reason), and drop the row from `safety-machinery`.

## The two files changed by the merge of dev

- `SharedMutexOwnerLostCommand_Tests`: still tests what it is for. Only the engine row changed (`SharedOneFile = false` on both opens);
  without it the transaction would be held by `SharedMutexPin` and not by `SharedMutexOwner`. The tests assert that both forced orders
  are reached. All rows passed at the head.
- `Issue_3213_SharedLostRelease`: still exercises the defect, by reading. Every open, the control database included, goes through `Open` with
  `shared one file=false`. The claim that the known-bad package ignores the key holds: `ConnectionString` at d88022ca3 has no such
  key and no check for unknown keys. A run in which the race was not exercised ends with exit 1 and not with "fixed"
  (at least 200 rounds and observed owner exits in half of them). The same change in `Issue_3135_WarmAbandonedReader` and
  `SharedSymlinkedTmpfsCoordination` is right for the same reason.

## Already gone at the top

None.

## What I read

- The complete diff 77713876f..d1492819f in file order: product, tests, harness, fuzz targets, workflows, scripts, `.github/safety`, repros, docs
  and tools. In `coverage-ledger.json`, `fault-points.json`, `contracts.json`, `markers.json` and `repro-ci.json` I read the changed entries;
  some very long `reason` texts only in part.
- The evidence texts of the 188 new contract rows against the cited tests.

## What I ran

- Release build of `LiteDB.Tests` (net10.0) at the head; `SharedMutexOwnerLostCommand_Tests` and my probe: 10 of 10 passed.
- Script at the head and at the top: every test cited in `contracts.json` exists, and every test named as `Class.Method` in `docs/` exists.
- `scripts/verify-shared-request-expiry.ps1`, the known-bad half by hand: at b4834a819 with the current test and harness file it builds, and
  the test fails at the registered assertion ("Expected admittedBeforeRecheck to be 0 ... found 1"). That proof still works.

## What I did not read or could not check

- The top only for the two findings, the two files of the dev merge and the cited tests; not the phase 4 and later code.
- Nothing ran on Windows, macOS, ARM64, x86 or .NET Framework. The qualification workflows run only by dispatch or on side branches; I did not check
  that a green run exists for this head.
- I did not run `Issue_3213_SharedLostRelease` (120 s of repeated races, near the limit for stress runs) or the fuzz targets; both by reading only.
- Tests that return early on some platforms (`CanonicalOpenGuard_Tests`, `SharedOneFileDefaultFallback_Tests`, `SharedOneFileLockFileSites_Tests`,
  the fork test in `SharedOneFileNotReadyProcess_Tests`, `SharedPlatformWake_Tests` on Linux) count as passed there. The code or the evidence text
  says so in each case and the target platform is covered, so I do not report them.
