# Review of PR #3189 (focus D)

Head reviewed: `bce0a54311c34aaa993d814577a725a2c11b23b6` (base `aab7f42c2cb33361a8d618f31e0b362bd06e3e5c`). The requested stack-top commit `67b60845d` was checked for the reviewed paths; it does not change the conversion-wait or native-admission findings below.

## Findings

No confirmed product, test, safety, workflow, or documentation defect found.

## Already gone at the top

None of the suspected issues in the conversion wait, WAL drain, native replacement, or SharedEngine paths was present as a PR-only defect after checking the stack-top commit.

## Evidence and limits

Read the complete PR diff file-by-file, including product code, tests, scripts, workflow, `.github/safety` ledgers, and docs. Traced `ConversionWait`/`ConversionTurns`, `WalIndexService.DrainBlocked`/`DrainLeases`, `NativeAdmission.MoveLocks`/replacement rekeying, SharedEngine admission/retry/reader cleanup, legacy migration, read-only transactions, repository compatibility, strong-name tooling, and the added conversion-wait fuzz target. Parsed all modified safety JSON files and ran `git diff --check`; both passed. A focused .NET 8 test run was queued behind the shared build lock but had not completed during this review window, so no local test result is claimed here. No full suite, stress run, benchmark, push, or PR mutation was performed.

## Test and evidence audit

The table records the changed test/evidence files requested in the follow-up. “Would fail without fix” is a code trace against the removed product behavior; it is not presented as a completed mutant run until the batch below finishes.

| File | Claim / evidence source | Would fail if product change were removed? | Can pass without exercising the case? | Timing / platform sensitivity |
|---|---|---|---|---|
| `LiteDB.AotTests/GeneratedMapperOwnershipTests.cs` | Global mapper registrations reach generated mappings; test comment and AOT ownership contract. | Yes; generated registration lookup would differ. | No; direct assertion. | AOT host/runtime only. |
| `LiteDB.AotTests/RepositoryCallShapeTests.cs` | C# 12 overload shapes and collection-expression storage. | Yes; compile diagnostics or counts fail. | No; both methods execute. | Roslyn C#12; no race. |
| `LiteDB.Fuzz/Targets/ChecksumCrashFuzzer.cs` | Adjusted checksum crash fixture/fuzzer path. | Yes for changed fixture contract; oracle checks recovered state. | Fuzz scheduler may not select every generated case. | Process-death/fuzz scheduling. |
| `LiteDB.Fuzz/Targets/ChecksumFixture.cs` | Read-only/legacy-index-scan fixture construction used by fuzzers. | Yes when the fixture opens the affected legacy mode. | Target selection can omit it. | Fuzz scheduling; no wall-clock assertion. |
| `LiteDB.Fuzz/Targets/ChecksumMigrationFuzzer.cs` | Migration checksum recovery model. | Yes; recovery oracle differs. | Generated campaign may not hit each transition. | Process/fault schedule. |
| `LiteDB.Fuzz/Targets/ConversionWaitScenario.cs` | Eight conversion-wait endings, byte stability, retry and model/integrity checks; fault-points ledger. | Yes; bypassing the wait loses the open-result/refusal assertions. | `Due` runs only first 8 and every 16th step; other steps skip it. | Explicit 800 ms/30 s bounds; scheduler and disk speed sensitive. |
| `LiteDB.Fuzz/Targets/ReadOnlyFuzzer.cs` | Read-only bytes remain stable and invokes conversion-wait scenario; fuzz target description. | Yes for the relevant read/conversion paths. | Conversion scenario is intentionally skipped on most steps by `Due`. | Fuzz schedule; no fixed sleep. |
| `LiteDB.ReproRunner/Repros/Issue_2722_MapperCloneAttributes/README.md` | Updated repro documentation for intentional Global mapper semantics. | Documentation only; no executable assertion. | Yes; README is not run. | None. |
| `LiteDB.ReproRunner/Repros/Issue_2949_LateGlobalMapper/Program.cs` | Late Global mapper registration reproduces/fails with exit/result protocol; regression-proofs entry. | Yes; old clone behavior returns the known-bad result. | Harness only runs when matrix selects repro. | Process harness; no timing assertion. |
| `LiteDB.Tests.SharedMutexHarness/DatabaseLockQueryHarness.cs` | Child-process database-lock query probe. | Yes when lock/admission behavior is exercised. | Harness helper is inert unless a parent test invokes it. | Cross-process scheduling. |
| `LiteDB.Tests.SharedMutexHarness/MvccHarness.cs` | Shared MVCC child harness changes. | Yes for the changed child protocol. | Only invoked by corresponding process tests. | Cross-process timing. |
| `LiteDB.Tests.SharedMutexHarness/SharedLegacyConversionHarness.cs` | Shared legacy conversion child protocol. | Yes; child result/refusal assertions are the oracle. | Inert without process test invocation. | Cross-process timing and platform guards. |
| `LiteDB.Tests.SharedMutexHarness/SharedMutexHarness.csproj` | Includes/signs the shared harness. | Build/integration fails if omitted; no standalone behavior. | Yes if the harness project is never built. | Runtime/TFM matrix. |
| `LiteDB.Tests/Database/ConnectionString_Tests.cs` | V4 cache-size compatibility and small-size round trip. | Yes; parser change restores the old ignored-page-count behavior. | No; theory cases are direct. | None. |
| `LiteDB.Tests/Database/LateGlobalMapper_Tests.cs` | Late converter/name/ref/id/global identity/isolation and concurrent mapping. | Yes; clone removal or late-setting fix regresses direct assertions. | No early return; all theory data executes. | One concurrency test depends on thread scheduling. |
| `LiteDB.Tests/Database/MapperColdClone_Tests.cs` | Removed obsolete clone contract. | No executable case remains; removal is intentional per D-35(a). | Entire file is deleted, so no case can run. | None. |
| `LiteDB.Tests/Database/MapperOwnership_Tests.cs` | Derived Global mapper and mapper isolation. | Yes; mapper identity/configuration assertions fail. | No direct skip. | None. |
| `LiteDB.Tests/Database/RepositoryImplementation_Tests.cs` | 5.0.21 interface implementation, class overloads, collection expressions, default interface forwarding. | Yes; compile shape/count/sequence-call assertions fail. | No direct skip; NET8-only row is platform guarded. | NET8 default-interface behavior. |
| `LiteDB.Tests/Engine/AssemblyIdentity_Tests.cs` | Strong-name token and major-only assembly version. | Yes; reflection assertions fail. | No. | None. |
| `LiteDB.Tests/Engine/IndexMigration_Tests.cs` | Explicit `LegacyIndexScan=false` refusal leaves bytes intact. | Yes; removing refusal changes exception/bytes. | No. | None. |
| `LiteDB.Tests/Engine/LegacyConversionOpenReader_Tests.cs` | Open reader/transaction blocks conversion, empty-log snapshot, Direct/one-file lock behavior. | Yes; conversion wait/refusal or snapshot assertions fail. | One-file cases are `NET8_0_OR_GREATER`/`OneFileTheory` guarded. | Reader lifetime and 30/120 s joins. |
| `LiteDB.Tests/Engine/LegacyConversionReaderWait_Tests.cs` | Short reads, turn retries, ending readers, repeated writers, timeout budget, no-fence cleanup. | Yes; each directly checks refusal/success/file bytes. | No early return; theory rows all execute when supported. | Many 1 s/300 ms/20–60 s timing assertions; potentially load-sensitive. |
| `LiteDB.Tests/Engine/LegacyConversionTurns_Tests.cs` | Turn latency, attached-process refusal, last-reader cleanup. | Yes; stage/refusal/cleanup assertions fail. | One-file process cases are platform guarded. | “<700 ms” and process waits are timing-sensitive. |
| `LiteDB.Tests/Engine/LegacyIndexScanSharing_Tests.cs` | Per-facade unset/true/false scan compatibility and explicit-false refusal. | Yes; setting propagation/refusal assertions fail. | No direct skip; mode rows depend on one-file support. | Platform/one-file theory guards. |
| `LiteDB.Tests/Engine/LegacyIndexScan_Tests.cs` | Default read-only scan, migrated-result parity, writable-first migration. | Yes; query parity or migration assertions fail. | One-file rows are guarded. | None beyond platform availability. |
| `LiteDB.Tests/Engine/ReadOnlyThenRebuildProcess_Tests.cs` | Other process sees all native locks while writable connection joins/rebuilds. | Yes; child lock/refusal/result checks fail. | Entire file is excluded on .NET Framework. | Cross-process scheduling and platform support. |
| `LiteDB.Tests/Engine/ReadOnlyThenRebuild_Tests.cs` | Writable rebuild after read-only opener, refusal isolation, lock retention. | Yes; replacement/admission assertions fail. | No direct skip; mode rows vary by platform. | Process/native-lock timing. |
| `LiteDB.Tests/Engine/ReadOnlyTransaction_Tests.cs` | Read-only Begin/Commit/Rollback and FOR UPDATE preserve bytes. | Yes; old BeginTrans refusal or FOR UPDATE write path fails. | One-file rows are guarded. | None. |
| `LiteDB.Tests/Engine/SameThreadTransaction_Tests.cs` | Same-thread peer reads fail immediately in both Shared protocols. | Yes; removed refusal waits or returns. | No direct skip in two-file cases; one-file rows use platform attributes. | Timeout regression is inherently timing-sensitive. |
| `LiteDB.Tests/Engine/TransactionHandleBinding_Tests.cs` | Read-only legacy transaction compatibility in handle binding. | Yes; changed Begin/Rollback outcome is asserted. | No direct skip. | None. |
| `LiteDB.Tests/Engine/TransactionHandleBoundFixes_Tests.cs` | Bound handles use the database’s Global mapper and query semantics. | Yes; mapper identity/serialization assertions fail. | No direct skip. | None. |
| `LiteDB.Tests/Internals/ChecksumCheckpointCrash_Tests.cs` | Checksum checkpoint crash/reopen fixture updated for current engine. | Yes; recovery oracle differs. | Fault-point matrix determines which stage runs. | Crash-stage/process timing. |
| `LiteDB.Tests/Internals/ConversionIntentRecovery_Tests.cs` | Conversion intent recovery across read-only/open states. | Yes; recovery state/error assertions fail. | No direct skip in selected cases. | Fault injection, not wall-clock. |
| `LiteDB.Tests/Internals/ConversionJournalCrash_Tests.cs` | Removed superseded journal case; no remaining executable claim. | No case remains in this file. | Yes; deleted/changed tests cannot pass. | None. |
| `LiteDB.Tests/Internals/EncryptedWalCreation_Tests.cs` | Encrypted WAL creation/read-only reopening preserves rows. | Yes; encryption/open behavior fails. | No direct skip. | None. |
| `LiteDB.Tests/Internals/LegacyJournalTail_Tests.cs` | Removed obsolete legacy-tail cases; remaining suite owns the current contract. | No executable claim in removed cases. | Deleted cases do not run. | None. |
| `LiteDB.Tests/Internals/PageChecksum_Tests.cs` | Removed superseded checksum assertions. | No executable claim in removed cases. | Deleted cases do not run. | None. |
| `LiteDB.Tests/Internals/SharedOneFileConversionPowerLoss_Tests.cs` | Conversion power-loss harness now supplies local-reader authority. | Yes; conversion/recovery process oracle fails. | Harness stages determine coverage. | Process-kill/fault timing. |
| `LiteDB.Tests/Internals/SharedOneFileLegacyConversionProcess_Tests.cs` | Attached process/refusal and killed-conversion recovery. | Yes; explicit LOCK_TIMEOUT/message and reopen parity assertions fail. | One-file/platform attributes can omit rows. | Child process synchronization. |
| `LiteDB.Tests/Internals/SharedOneFileMaintenanceOpening_Tests.cs` | Maintenance opening refuses another Shared process with the documented message. | Yes; admission/replacement behavior fails. | Process test only runs under supported one-file mode. | Cross-process. |
| `LiteDB.Tests/Internals/SharedOneFileTruncate_Tests.cs` | Truncate/open refusal message and lease behavior. | Yes; lock/truncate assertions fail. | Platform-specific test selection. | Fault/process scheduling. |
| `LiteDB.Tests/Issues/Issue2814Backoff_Tests.cs` | Backoff fixture exposes local-reader state. | Yes when the issue path runs. | Existing issue matrix may filter it. | Backoff timing. |
| `LiteDB.Tests/Issues/Issue2895_Tests.cs` | Repository overload compatibility on NET8 versus netstandard interface. | Yes; compile/runtime shape differs. | Conditional branch means one target does not run the other path. | TFM-dependent, no race. |
| `LiteDB.Tests/Mapper/AttributeMappingClone_Tests.cs` | Late Global attribute registrations reach mapperless DBs but not explicit mappers. | Yes; clone behavior gives opposite persistence. | No direct skip. | None. |
| `LiteDB.Tests/Mapper/Enum_Tests.cs` | Enum-name range is rejected/fixed and query result is correct. | Yes; old translation returns wrong rows. | No. | None. |
| `LiteDB.Tests/Mapper/RegisteredIdInterface_Tests.cs` | Registered interface IDs survive cold/warm mapper paths. | Yes; mapper registration precedence assertions fail. | No direct skip. | None. |
| `LiteDB.Tests/Regressions/LegacyWalSharedMigration_Tests.cs` | Conversion wait stage is the only stage before reader refusal. | Yes; altered wait/drain sequencing changes stage list. | No direct skip. | Stage callback synchronization. |
| `scripts/test-strong-name-compatibility.py` | Packs v6, tests .NET Framework signed app/plugin binding with and without redirects; workflow calls it on Windows. | Yes; wrong strong name/redirect causes subprocess failures. | Script exits early on non-Windows unless `--runner`; workflow itself is Windows-only. | 120 s subprocess timeout and framework availability. |
| `scripts/validate-package-assembly-versions.ps1` | Package assembly/file versions match manifest. | Yes; versioning/strong-name packaging mismatch fails. | PowerShell/CI invocation determines execution. | Platform/tooling dependent, no race. |
| `.github/workflows/_reusable-ci.yml` | Runs strong-name compatibility after Windows build/pack. | Workflow omission would leave the check unrun; product tests do not cover CI wiring. | Yes outside the hosted Windows job or if workflow is not dispatched. | Hosted runner/tool availability. |

### Mutant and focused-run status

The focused .NET 8 batch completed under the required shared lock: exit 0, `Passed: 160, Failed: 0, Skipped: 0`, duration 4m26s. It covered conversion, legacy-scan, read-only transaction, rebuild, mapper, repository, assembly-identity and same-thread tests. Two conversion-wait mutants were checked under the required lock and the source was restored exactly. Mutant A bypassed only the early `DrainBlocked` log-length guard and was non-discriminating: exit 0, 8 passed, 0 failed, 29 s, because the later `TryDrain` still refused. Mutant B removed the `ConversionTurns` retry (`if (!readers.Next()) throw` became unconditional throw) and was discriminating: exit 1, 0 passed, 8 failed, 12 s; the reader-loop test got the expected LOCK_TIMEOUT instead of eventual conversion.
