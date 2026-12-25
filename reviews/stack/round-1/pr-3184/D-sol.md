# PR #3184 — reviewer D

Summary: **3 medium, 2 low findings**, all still present at the supplied stack top. The changed portions of **all 232 files have now been read** after a continuation that recovered the initially partial and unread files. Per-file coverage is listed below. Native qualification and hosted-CI claims were not independently rerun.

Base: `39a63f9314f6622f8a9a22caef151a1ed5129279`. Reviewed head: `b4bd009b52201750fcf9f71e8bfe5b1dda2ac3e7`. Later state checked: `67b60845d4116bdd08e2194ad10d7855cb9fad34` (includes supplied top `bce0a54311c34aaa993d814577a725a2c11b23b6`). Checked out the head detached; made no product edits, commits, pushes, or external changes. One temporary test was added and removed as described below.

## 1. Known AOT differences exempt new failures with unrelated causes

**Severity: medium.** Head and top: `scripts/validate-aot-test-suite.sh:117–119,144–146`; concrete existing allowlist entry: `LiteDB.AotTestHost/known-aot-differences.tsv:31`.

The script reduces the difference ledger to test names, discarding the category, then removes all failures of those names from `unexpected.names`. It never checks that the current failure matches the declared reason. For example `VectorSim_TopK_ReturnsCorrectOrder` is exempted as `assertion-library`; an AOT-only wrong-order assertion or engine exception in that test is accepted identically. A platform where an assertion-library limitation no longer occurs can therefore acquire a real AOT regression in the previously exempted test and still pass. The stale-entry report does not retire exemptions and no retry is attempted for a listed failure.

**Evidence / confidence: reproduced (gate behavior, controlled runner; no product defect injected).** Reused the checked-in Python gate fixture with the actual shell gate unchanged, changed its known entry to the existing `assertion-library` vector test, and supplied JIT Pass / Native AOT Fail with `InvalidOperationException: incorrect vector neighbour order`. The actual gate returned 0:

```text
[AOT-TESTS] native-aot: 1 tests, 0 passed, 1 failed, of which 1 are known differences; regular: 1 of the failures pass under the JIT.
[AOT-TESTS] Passed (net8.0, linux-x64): every Native AOT difference is documented or an explicit unsupported-platform rejection.
PASS: retry=fail, shard=None, gate exit=0
```

Fixture: `/tmp/3184-D-gate-49kkzd98/test-aot-test-suite-gate.py`; output: `/tmp/3184-D-gate-49kkzd98/evidence.txt`. The shell gate has identical blob `97fc42ba23a506863720b4ac03b786a9e7b7b475` at head and top. Expected: only the documented failure cause is accepted; a changed cause fails the gate.

**Proposed fix:** retain per-entry allowed diagnostic signatures, constrained by runtime/platform where necessary, and require the current exception/detail to match. Add a gate self-test in which an already listed assertion-library test fails an ordinary correctness assertion and must be rejected.

## 2. Safety evidence can succeed when all new Native AOT jobs fail

**Severity: medium.** Head: `.github/workflows/_reusable-ci.yml:965`, `.github/safety/ci-evidence.json:4`. Top: `.github/workflows/_reusable-ci.yml:1121`, `.github/safety/ci-evidence.json:4`.

The PR adds `aot-smoke-linux`, `aot-parity`, and `aot-parity-alpine` but adds none to `safety-evidence.needs` or its job registry. `check_test_evidence.py:29–41` validates only the configured jobs and the supplied `toJSON(needs)`. Thus, if the existing build/test jobs pass but native publishing, generated mapping tests, or any AOT parity shard fails, the Safety evidence job receives no failure for it and can conclude success. It can also finish before the AOT jobs. The repository's safety rules explicitly identify Safety evidence as the merge gate; the new qualification evidence is outside that gate.

**Evidence / confidence: traced.** Followed the workflow dependency list, `NEEDS_JSON` assignment, registry and both loops in `check_jobs`. No API query is needed: the absent dependencies cannot appear in the GitHub `needs` context. Later storage jobs were added to both lists at the top, but all three AOT jobs remain absent. A whole workflow still has failed jobs; the defect is specifically the advertised aggregate Safety evidence result, not a claim that GitHub marks that whole workflow successful.

**Proposed fix:** add all three jobs to the aggregate's dependencies and registry with the tiers on which they run. If claiming complete parity-matrix evidence, also retain and check the expected shard outcomes rather than only failure artifacts.

## 3. Linux x64/net8 whole-suite AOT parity is excluded without a replacement

**Severity: low.** Head and top: `.github/workflows/_reusable-ci.yml:289–290` (matrix exclusion), `:259–268` (purported replacement). Associated claim: `.github/safety/coverage-ledger.json`, entry `aot-parity-jobs-added`.

The matrix excludes every `ubuntu-latest` / `net8.0` shard. The preceding Linux smoke job runs managed `LiteDB.AotTests`, the packaged consumer, and `validate-aot-feature-parity.sh`; it never runs `validate-aot-test-suite.sh`. Consequently no job executes the whole `LiteDB.Tests` suite as glibc Linux x64/net8 Native AOT, although the adjacent comment says the earlier job covers that pair and the ledger promises whole-suite AOT coverage on Linux x64 for net8 and net10. Alpine is musl and ARM64 is another architecture, so neither restores the missing pair. A net8/glibc/x64 AOT regression outside smoke scenarios has no parity guard on that pair.

**Evidence / confidence: traced.** Expanded the static matrix exclusion and inspected every step of the Linux smoke job. The later workflow diff leaves these lines unchanged. Expected: the claimed pair has its two test-suite shards, or the coverage claim explicitly states the gap.

**Proposed fix:** retain the Linux x64/net8 parity shards, or add corresponding shards to the smoke job/matrix. Update the ledger and comments to match the actual schedule.

## 4. Bulk-insert batch-size test cannot detect batching being ignored

**Severity: low.** Head and top: `LiteDB.AotTests/SourceGeneratedMappingOperationTests.cs:78–105`.

`GetGeneratedCollection_InsertBulk_HonorsBatchSizeAndValidatesItBeforeEnumeration` correctly proves that a zero batch size is refused before enumeration. For the claimed batching behavior it inserts five valid rows with `batchSize: 2` and checks only total count and assigned IDs. A replacement implementation that validates `batchSize` but submits the whole source to one `_engine.Insert` call produces exactly the same observations and passes. The other new explicit-ID/bulk test uses batch size 1 but also checks only totals and IDs. Neither observes batch sizes, commit boundaries, or behavior when a later batch fails.

**Evidence / confidence: traced.** Read both complete tests, the `RecordingEngine` helper (used only to reject data access), and the actual `GeneratedLiteCollection.InsertBulk` implementation. The top has no changes to these tests. This is a coverage defect, not a claim that the current batching implementation is broken. A regression that combines batches changes partial-commit behavior on a later duplicate/serialization failure and is not caught by the named guard.

**Proposed fix:** use an engine that records per-call enumerated batch lengths and assert `[2,2,1]`, or induce a later-batch failure and assert that earlier batches remain committed while the failed batch is atomic. Keep the existing pre-enumeration validation check.

## 5. Admitted models with required public setters generate uncompilable constructors

**Severity: medium.** Head and top: `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:87–94` and `LiteDB.SourceGenerator/Emission/GeneratedExecutionEmitter.cs:35`.

A normal .NET 8 model such as:

```csharp
[BsonSourceGenerated]
public sealed class RequiredRecord
{
    public int Id { get; set; }
    public required string Name { get; set; }
}
```

satisfies the documented top-level/sealed/parameterless/public-non-init-setter subset. The analyzer accepts it: it inspects accessibility, getter/setter presence and `IsInitOnly`, but never `IsRequired`. The emitter then emits `var entity = new global::RequiredRecord();` and assigns `Name` in later statements. C# requires the required member at the construction expression; later assignments do not satisfy that rule, so the generated application fails compilation with CS9035. This happens even when every application-side construction correctly initializes Name. Inherited required properties have the same issue. No new generator diagnostic/compilation test covers this shape.

**Evidence / confidence: traced.** Followed the analyzer acceptance path through the descriptors and the emitted deserializer; no constructor or required-member guard intervenes. The analyzer/emitter are unchanged at the supplied top. A focused Roslyn compiler test was written and the exact filtered command attempted:

```text
timeout 120 flock -o /tmp/litedb-proto/reviews/stack/build-2.lock nice -n 10 dotnet test LiteDB.AotTests/LiteDB.AotTests.csproj -c Release -p:TestingEnabled=true --filter FullyQualifiedName~ReviewDRequiredModelTests --settings tests.runsettings
```

It exhausted its 120-second limit waiting for the shared lock, before dotnet started (empty log, no bin/obj created). Thus **no test execution or observed compiler output is claimed**. The temporary test was removed from the checkout and retained as `/tmp/3184-D-required-test.cs`; `/tmp/3184-D-required-test.log` is empty. The finding rests on the complete code trace and C# required-member construction rule.

**Proposed fix:** account for required members while generating construction, with compilation tests for direct and inherited required setters. If this shape is intentionally outside the subset, reject it with a specific analyzer diagnostic and document it instead of admitting it and emitting broken code.

## Already gone at the top

None of the retained findings is gone at the top.

## Validation and limits

- Ran `python3 scripts/test-aot-test-suite-gate.py` at the head: all **16** existing fixture scenarios passed, including fail/crash/skip/missing retry rejection, platform matching, discovery mismatch and invalid shards. This proves their specified mocked-runner behaviors, not native execution.
- Ran the additional controlled allowlist test above against the actual unchanged shell gate; reproduced false acceptance.
- One filtered .NET compiler-test command was attempted under the shared lock but timed out before execution; no .NET build or test actually ran. No benchmarks, stress campaigns, hosted CI inspection, iOS/Unity execution, or native publishing were performed. No bin/obj directories were created, so no build-directory cleanup was needed. The temporary test source was removed after preserving it under /tmp.
- Read reviewer brief and agent rules, development/workflow/validation/safety-evidence/code-generation/data-safety rules and the decision register. Read the relevant existing `check_test_evidence.py` job-validation path. Did not examine other reviewers' reports.
- The first pass had truncated multi-file outputs; the continuation recovered all missing changed portions through targeted reads. Surrounding callers were traced for findings; this is not a full surrounding-code audit of every file marked read.

## Per-file coverage

“Read” means the changed portions were read completely (new files in full). The continuation read every previously partial/unread file in the requested priority order, using file-specific reads and recovering the truncated middle of docs/AOT.md separately. Surrounding callers were traced for findings; this is not a full surrounding-code audit of every unchanged file.


### Read (232)

- `.github/safety/coverage-ledger.json`
- `.github/safety/markers.json`
- `.github/scripts/check_reachability.py`
- `.github/scripts/test_check_reachability.py`
- `.github/workflows/_reusable-ci.yml`
- `.github/workflows/publish-prerelease.yml`
- `.github/workflows/publish-release.yml`
- `.gitignore`
- `LiteDB.AotBenchmark/LiteDB.AotBenchmark.csproj`
- `LiteDB.AotBenchmark/Program.cs`
- `LiteDB.AotSmokeTests/AotDateTimeOffsetRecord.cs`
- `LiteDB.AotSmokeTests/AotDynamicDictionaryRecord.cs`
- `LiteDB.AotSmokeTests/AotFileKey.cs`
- `LiteDB.AotSmokeTests/AotGeneratedScalarRecord.cs`
- `LiteDB.AotSmokeTests/AotInheritedRecord.cs`
- `LiteDB.AotSmokeTests/AotInheritedRecordBase.cs`
- `LiteDB.AotSmokeTests/AotLinqRecord.cs`
- `LiteDB.AotSmokeTests/AotListRecord.cs`
- `LiteDB.AotSmokeTests/AotMutableRecord.cs`
- `LiteDB.AotSmokeTests/AotNativeScalarRecord.cs`
- `LiteDB.AotSmokeTests/AotNativeScalarState.cs`
- `LiteDB.AotSmokeTests/AotNullableScalarRecord.cs`
- `LiteDB.AotSmokeTests/AotOverrideBase.cs`
- `LiteDB.AotSmokeTests/AotOverrideMiddle.cs`
- `LiteDB.AotSmokeTests/AotOverrideRecord.cs`
- `LiteDB.AotSmokeTests/AotScalarCompatibilityRecord.cs`
- `LiteDB.AotSmokeTests/AotSecondaryRecord.cs`
- `LiteDB.AotSmokeTests/AotSimpleRecord.cs`
- `LiteDB.AotSmokeTests/AotSimpleRecordBase.cs`
- `LiteDB.AotSmokeTests/AotStringArrayRecord.cs`
- `LiteDB.AotSmokeTests/EngineScenarios.cs`
- `LiteDB.AotSmokeTests/ExpressionSweepScenarios.Tables.cs`
- `LiteDB.AotSmokeTests/ExpressionSweepScenarios.cs`
- `LiteDB.AotSmokeTests/FailOnGenericConversionMapper.cs`
- `LiteDB.AotSmokeTests/GeneratedLinqScenarios.cs`
- `LiteDB.AotSmokeTests/GeneratedScalarWriteScenarios.cs`
- `LiteDB.AotSmokeTests/GeneratedValueScenarios.cs`
- `LiteDB.AotSmokeTests/LiteDB.AotSmokeTests.csproj`
- `LiteDB.AotSmokeTests/Program.cs`
- `LiteDB.AotSmokeTests/SmokeAssert.cs`
- `LiteDB.AotSmokeTests/SqlSweepScenarios.cs`
- `LiteDB.AotSmokeTests/UnmappedCapturedValue.cs`
- `LiteDB.AotTestHost/Fixtures.cs`
- `LiteDB.AotTestHost/LiteDB.AotTestHost.csproj`
- `LiteDB.AotTestHost/Program.cs`
- `LiteDB.AotTestHost/Shard.cs`
- `LiteDB.AotTestHost/Supervisor.cs`
- `LiteDB.AotTestHost/TestRoots.rd.xml`
- `LiteDB.AotTestHost/known-aot-differences.tsv`
- `LiteDB.AotTests/BsonCompatibilityAssert.cs`
- `LiteDB.AotTests/BsonCompatibilityVector.cs`
- `LiteDB.AotTests/BsonCompatibilityVectorTests.cs`
- `LiteDB.AotTests/DatabaseInterfaceCompatibilityTests.cs`
- `LiteDB.AotTests/GeneratedMapperOwnershipTests.cs`
- `LiteDB.AotTests/GeneratedWideNumericTests.cs`
- `LiteDB.AotTests/GeneratorAssemblyCompositionTests.cs`
- `LiteDB.AotTests/GeneratorDiagnosticTests.cs`
- `LiteDB.AotTests/GeneratorIncrementalityAssert.cs`
- `LiteDB.AotTests/GeneratorIncrementalityTests.cs`
- `LiteDB.AotTests/LiteDB.AotTests.csproj`
- `LiteDB.AotTests/Models/CollectionRecords.cs`
- `LiteDB.AotTests/Models/CoreRecords.cs`
- `LiteDB.AotTests/Models/GeneratedExecutionRecords.cs`
- `LiteDB.AotTests/Models/InheritanceRecords.cs`
- `LiteDB.AotTests/Models/ScalarRecords.cs`
- `LiteDB.AotTests/RecordingEngine.cs`
- `LiteDB.AotTests/SourceGeneratedMappingAotContractTests.cs`
- `LiteDB.AotTests/SourceGeneratedMappingCollectionTests.cs`
- `LiteDB.AotTests/SourceGeneratedMappingConfigurationTests.cs`
- `LiteDB.AotTests/SourceGeneratedMappingEnumTests.cs`
- `LiteDB.AotTests/SourceGeneratedMappingGroupingTests.cs`
- `LiteDB.AotTests/SourceGeneratedMappingOperationTests.cs`
- `LiteDB.AotTests/SourceGeneratedMappingRegressionTests.cs`
- `LiteDB.AotTests/SourceGeneratedMappingScalarTests.cs`
- `LiteDB.AotTests/SourceGeneratedMappingTestHelper.cs`
- `LiteDB.AotTests/SourceGeneratedMappingTests.cs`
- `LiteDB.AotTests/SourceGeneratedVectorResultTests.cs`
- `LiteDB.AotTests/ThrowingConversionMapper.cs`
- `LiteDB.Fuzz.Tests/FuzzCorpusPublication_Tests.cs`
- `LiteDB.Fuzz/LiteDB.Fuzz.csproj`
- `LiteDB.Fuzz/README.md`
- `LiteDB.Fuzz/Targets/GeneratedMappingCheck.cs`
- `LiteDB.Fuzz/Targets/MapperFuzzer.cs`
- `LiteDB.SourceGenerator.PackageConsumer/LiteDB.SourceGenerator.PackageConsumer.csproj`
- `LiteDB.SourceGenerator.PackageConsumer/NuGet.config`
- `LiteDB.SourceGenerator.PackageConsumer/PackagedGeneratedRecord.cs`
- `LiteDB.SourceGenerator.PackageConsumer/Program.cs`
- `LiteDB.SourceGenerator.PackageConsumer/WideNumericScenario.cs`
- `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs`
- `LiteDB.SourceGenerator/Analysis/PropertyTypeAnalyzer.cs`
- `LiteDB.SourceGenerator/Analysis/SymbolNameFormatter.cs`
- `LiteDB.SourceGenerator/BsonSourceGenerationAnalyzer.cs`
- `LiteDB.SourceGenerator/BsonSourceGenerationMetadataNames.cs`
- `LiteDB.SourceGenerator/BsonSourceGenerator.cs`
- `LiteDB.SourceGenerator/Emission/GeneratedExecutionEmitter.cs`
- `LiteDB.SourceGenerator/Emission/GeneratedMappingsEmitter.cs`
- `LiteDB.SourceGenerator/GeneratorDiagnostics.cs`
- `LiteDB.SourceGenerator/GeneratorTrackingNames.cs`
- `LiteDB.SourceGenerator/IsExternalInit.cs`
- `LiteDB.SourceGenerator/LiteDB.SourceGenerator.csproj`
- `LiteDB.SourceGenerator/Models/DiagnosticKind.cs`
- `LiteDB.SourceGenerator/Models/ModelAnalysisResult.cs`
- `LiteDB.SourceGenerator/Models/ModelDescriptor.cs`
- `LiteDB.SourceGenerator/Models/PropertyDescriptor.cs`
- `LiteDB.SourceGenerator/Models/PropertyKind.cs`
- `LiteDB.SourceGenerator/Models/ScalarConversionKind.cs`
- `LiteDB.SourceGenerator/Utilities/EquatableArray.cs`
- `LiteDB.Tests/Database/InvalidFile_Tests.cs`
- `LiteDB.Tests/Database/Storage_Mapping_Tests.cs`
- `LiteDB.Tests/Engine/NativeAotConnectionSafety_Tests.cs`
- `LiteDB.Tests/Engine/PathFenceLockFileSafety_Tests.cs`
- `LiteDB.Tests/Engine/PathFenceLockFile_Tests.cs`
- `LiteDB.Tests/Engine/Rebuild_InstallFaultMatrix_Tests.cs`
- `LiteDB.Tests/Engine/SharedCleanupFailure_Tests.cs`
- `LiteDB.Tests/Engine/SharedCoordinationPolicy_Tests.cs`
- `LiteDB.Tests/Expressions/ExpressionsWithoutDynamicCode_Tests.cs`
- `LiteDB.Tests/Internals/HandleProcess.cs`
- `LiteDB.Tests/Internals/MvccProcess.cs`
- `LiteDB.Tests/Internals/SharedLingerExclusiveHandoff_Tests.cs`
- `LiteDB.Tests/Internals/SharedOneFileReaders_Tests.cs`
- `LiteDB.Tests/Internals/SharedSidecarMount_Tests.cs`
- `LiteDB.Tests/Issues/Issue2767_Recovery_Tests.cs`
- `LiteDB.Tests/Issues/Issue2820_Tests.cs`
- `LiteDB.Tests/Issues/NativeFileSyncOverride_Tests.cs`
- `LiteDB.Tests/Mapper/DocumentLinqCacheAot_Tests.cs`
- `LiteDB.Tests/Query/DocumentLinqConstants_Tests.cs`
- `LiteDB.Tests/Regressions/ForeignPrimaryJournal_Tests.cs`
- `LiteDB.Tests/Regressions/Review3137eMatrix_Tests.cs`
- `LiteDB.Tests/Safety/ConnectionCleanProbe.cs`
- `LiteDB.Tests/Utils/TestResource.cs`
- `LiteDB.sln`
- `LiteDB/Client/Coordinated/CoordinatedEngine.cs`
- `LiteDB/Client/Database/GeneratedLiteCollection.cs`
- `LiteDB/Client/Database/ILiteDatabase.cs`
- `LiteDB/Client/Database/LiteCollection.cs`
- `LiteDB/Client/Database/LiteDatabase.cs`
- `LiteDB/Client/Database/LiteQueryable.Generated.cs`
- `LiteDB/Client/Database/LiteQueryable.cs`
- `LiteDB/Client/Database/LiteRepository.cs`
- `LiteDB/Client/Mapper/Attributes/BsonSourceGeneratedAttribute.cs`
- `LiteDB/Client/Mapper/BsonMapper.Attributes.cs`
- `LiteDB/Client/Mapper/BsonMapper.Clone.cs`
- `LiteDB/Client/Mapper/BsonMapper.Constructors.cs`
- `LiteDB/Client/Mapper/BsonMapper.Deserialize.cs`
- `LiteDB/Client/Mapper/BsonMapper.Expando.cs`
- `LiteDB/Client/Mapper/BsonMapper.GeneratedExecution.cs`
- `LiteDB/Client/Mapper/BsonMapper.GetEntityMapper.cs`
- `LiteDB/Client/Mapper/BsonMapper.Grouping.cs`
- `LiteDB/Client/Mapper/BsonMapper.InterfaceIds.cs`
- `LiteDB/Client/Mapper/BsonMapper.SerializationErrors.cs`
- `LiteDB/Client/Mapper/BsonMapper.Serialize.cs`
- `LiteDB/Client/Mapper/BsonMapper.cs`
- `LiteDB/Client/Mapper/EntityBuilder.cs`
- `LiteDB/Client/Mapper/EntityMapper.cs`
- `LiteDB/Client/Mapper/GeneratedEntityMap.cs`
- `LiteDB/Client/Mapper/GeneratedExecutionOptions.cs`
- `LiteDB/Client/Mapper/GeneratedScalarConverter.cs`
- `LiteDB/Client/Mapper/Linq/LinqBindingEvaluator.cs`
- `LiteDB/Client/Mapper/Linq/LinqExpressionCache.cs`
- `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.Bind.cs`
- `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.Mapping.cs`
- `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.cs`
- `LiteDB/Client/Mapper/Linq/TypeResolver/DictionaryResolver.cs`
- `LiteDB/Client/Mapper/Reflection/Reflection.Dictionary.cs`
- `LiteDB/Client/Mapper/Reflection/Reflection.Expression.cs`
- `LiteDB/Client/Mapper/Reflection/Reflection.cs`
- `LiteDB/Client/Mapper/TypeNameBinder/DefaultTypeNameBinder.cs`
- `LiteDB/Client/Mapper/TypeNameBinder/ITypeNameBinder.cs`
- `LiteDB/Client/Shared/AdmissionDirectory.cs`
- `LiteDB/Client/Shared/DatabaseLockFile.cs`
- `LiteDB/Client/Shared/DatabaseUnixBindings.cs`
- `LiteDB/Client/Shared/DatabaseUnixNative.cs`
- `LiteDB/Client/Shared/NativeAdmission.PathFence.cs`
- `LiteDB/Client/Shared/NativeAdmission.cs`
- `LiteDB/Client/Shared/NativeAdmissionPathMutex.cs`
- `LiteDB/Client/Shared/SharedDiagnostics.WalHeld.cs`
- `LiteDB/Client/Shared/SharedEngine.cs`
- `LiteDB/Client/Shared/SharedExclusiveRequest.cs`
- `LiteDB/Client/Shared/SharedLockFile.cs`
- `LiteDB/Client/Shared/SharedMutexFactory.cs`
- `LiteDB/Client/Storage/ILiteStorage.cs`
- `LiteDB/Client/Storage/LiteFileInfo.cs`
- `LiteDB/Client/Storage/LiteFileInfoMapping.cs`
- `LiteDB/Client/Storage/LiteFileStream.cs`
- `LiteDB/Client/Storage/LiteStorage.cs`
- `LiteDB/Client/Transactions/ILiteTransaction.cs`
- `LiteDB/Client/Transactions/LiteTransaction.cs`
- `LiteDB/Client/Transactions/TransactionCapabilityException.cs`
- `LiteDB/Client/Vector/LiteQueryable.Vector.cs`
- `LiteDB/Document/Expression/BsonExpression.Compilation.cs`
- `LiteDB/Document/Expression/BsonExpression.DeferredCompilation.cs`
- `LiteDB/Document/Expression/BsonExpression.ExactCompilation.cs`
- `LiteDB/Document/Expression/BsonExpression.cs`
- `LiteDB/Document/Expression/BsonExpressionCompiler.cs`
- `LiteDB/Document/Expression/BsonExpressionFactory.cs`
- `LiteDB/Document/Expression/Parser/BsonExpressionParser.cs`
- `LiteDB/Engine/Engine/Transaction.cs`
- `LiteDB/LiteDB.csproj`
- `LiteDB/Utils/Compatibility/AotAttributes.NetStd.cs`
- `LiteDB/Utils/Compatibility/AotCompatibility.cs`
- `LiteDB/Utils/NativeFileSync.cs`
- `README.md`
- `docs/AOT.md`
- `docs/SourceGeneratorPackage.md`
- `docs/direct-process-host.md`
- `docs/experimental-coordinator.md`
- `docs/ios-aot-validation.md`
- `docs/migration-v6.md`
- `docs/rules/development.md`
- `docs/versioning.md`
- `integration/LiteDB.UnityIosAotSmoke/.gitignore`
- `integration/LiteDB.UnityIosAotSmoke/Assets/Editor.meta`
- `integration/LiteDB.UnityIosAotSmoke/Assets/Editor/UnityIosBuild.cs`
- `integration/LiteDB.UnityIosAotSmoke/Assets/Editor/UnityIosBuild.cs.meta`
- `integration/LiteDB.UnityIosAotSmoke/Assets/Plugins.meta`
- `integration/LiteDB.UnityIosAotSmoke/Assets/Scripts.meta`
- `integration/LiteDB.UnityIosAotSmoke/Assets/Scripts/LiteDbIl2CppSmoke.cs`
- `integration/LiteDB.UnityIosAotSmoke/Assets/Scripts/LiteDbIl2CppSmoke.cs.meta`
- `integration/LiteDB.UnityIosAotSmoke/Assets/link.xml`
- `integration/LiteDB.UnityIosAotSmoke/Assets/link.xml.meta`
- `integration/LiteDB.UnityIosAotSmoke/Packages/manifest.json`
- `integration/LiteDB.UnityIosAotSmoke/ProjectSettings/ProjectVersion.txt`
- `integration/LiteDB.iOSAotSmoke/LiteDB.iOSAotSmoke.csproj`
- `integration/LiteDB.iOSAotSmoke/Main.cs`
- `scripts/test-aot-test-suite-gate.py`
- `scripts/validate-aot-feature-parity.sh`
- `scripts/validate-aot-test-suite.sh`
- `scripts/validate-ios-aot.sh`
- `scripts/validate-package-assembly-versions.ps1`
- `scripts/validate-source-generator-package-archive.sh`
- `scripts/validate-source-generator-package-consumer.sh`
- `scripts/validate-unity-ios-aot.sh`

### Partial (0)


### Unread (0)


