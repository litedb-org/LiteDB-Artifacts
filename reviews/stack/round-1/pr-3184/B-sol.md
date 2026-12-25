# PR #3184 — focus B review

Head b4bd009b52201750fcf9f71e8bfe5b1dda2ac3e7; base 39a63f9314f6622f8a9a22caef151a1ed5129279. Checked retained findings against bce0a54311c34aaa993d814577a725a2c11b23b6 and 67b60845d4116bdd08e2194ad10d7855cb9fad34: generator and relevant cache/registration files are identical to the PR head at both tops. Later stack changes remove mapper cloning and restore direct use of BsonMapper.Global; that does not alter any retained finding.

## Findings

### 1. Ignored hidden members can redirect a mapped base property to the wrong CLR property

- **Severity: medium.** Head and both tops: `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:75` and `:103`; emission at `Emission/GeneratedExecutionEmitter.cs:49` and `:165` (under LiteDB.SourceGenerator).
- **Steps:** Declare a public base with mutable `int Value`; derive an annotated sealed class with `[BsonIgnore] public new int Value`. The analyzer selects the base Value and skips the ignored derived Value before its duplicate-name check. Its descriptor retains only `Value`, with no declaring type. Generated serialization and hydration access `entity.Value` using the derived static type, so both target the ignored derived property. With base Value=42 and derived Value=99, it stores 99; hydration leaves the mapped base property at its default. Expected: map the selected base property, or reject this shape with LDBSG003 before emitting a map.
- **Evidence:** Compiler repro `ReviewBCompilerEdgeTests.AcceptedModelMustCompile("hidden", ...)` changes the hidden property type to string and shows the same binding error as CS0029 at generated lines 29 and 52. Input compilation has zero errors and the analyzer emits zero diagnostics. The same-type runtime repro `ReviewBHiddenRuntimeTests.IgnoredHiddenPropertyMustNotReplaceMappedBaseProperty` fails: `Expected:<42>. Actual:<99>`. It inserts through GetGeneratedCollection and reads the stored raw BSON through GetCollection. See `B-sol-tests-2.log`.
- **Confidence: reproduced** (both compiler and persisted-value variants).
- **Fix:** Track each selected member's declaring type and emit access through that type, including setters and ID setters; alternatively diagnose all hiding declarations that would change generated name binding, including ignored/computed properties and fields.

### 2. Required properties pass validation but generated construction fails with CS9035

- **Severity: medium.** Head and both tops: `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:42` and `LiteDB.SourceGenerator/Emission/GeneratedExecutionEmitter.cs:35`.
- **Steps:** Annotate `public sealed class R { public int Id {get;set;} public required string Name {get;set;} }`. This valid C#11 type meets the sealed/top-level/default-constructor/public-mutable-scalar checks. The generated deserializer emits `new global::R()` and assigns Name later. Required-member enforcement rejects that constructor call regardless of the following assignment. Expected: compilable mapping or a specific model diagnostic.
- **Evidence:** `ReviewBCompilerEdgeTests.AcceptedModelMustCompile("required", ...)` first asserts clean input compilation and zero analyzer diagnostics, then fails on generated `CS9035: Required member 'R.Name' must be set in the object initializer or attribute constructor.` First focused run: 3 failed / 0 passed; log `B-sol-tests.log` alongside this report.
- **Confidence: reproduced.**
- **Fix:** Generate construction that satisfies required members, respecting constructor SetsRequiredMembers, or reject unsatisfied required members with LDBSG001/002. Include inherited and ignored required members in validation.

### 3. File-local model types are accepted but cannot be referenced from the generated file

- **Severity: low.** Head and both tops: `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:37`.
- **Steps:** Annotate `file sealed class R { public int Id {get;set;} }`. Roslyn reports Internal accessibility, so it passes validation. Its generated `global::R` references appear in a different syntax tree, where a file-local type is inaccessible. Expected: an explicit unsupported-model diagnostic.
- **Evidence:** `ReviewBCompilerEdgeTests.AcceptedModelMustCompile("file", ...)` asserts zero input errors and zero analyzer diagnostics, then fails with generated CS0400 (`R` not found in the global namespace) at lines 21, 33, 37, 49 and other references. First focused run: 3 failed / 0 passed; `B-sol-tests.log`.
- **Confidence: reproduced.**
- **Fix:** Reject `INamedTypeSymbol.IsFileLocal` with LDBSG001 and a clear instruction to remove the file modifier; check file-local base types too.

## Already gone at the top

None of the retained findings.

## Review coverage and limits

Read the complete generator implementation (analysis, emission, diagnostics, semantic models, equality utilities and packaging), its compiler/incrementality/composition tests, mapper registration/cache/clone and serialization call sites, generated collection/query consumers, package validation scripts and release workflow changes, AOT/package documentation, repository rules and v6 decisions. Skimmed the broad PR diff; did not deeply review every smoke fixture, native admission/platform change, AOT host or test adjustment outside focus B. This is not a full storage-safety review.

Incrementality uses value-equal records and an element-wise EquatableArray; semantic descriptors retain no Roslyn nodes/symbols/locations. Registration builds fresh complete EntityMapper objects for each mapper, publishes through instance ConcurrentDictionaries, and keeps ordinary and generated mapping caches separate. Execution maps contain immutable delegates. Duplicate registration is explicitly rejected, and documentation requires registration once before use; overlapping registration and use was not treated as a supported initialization contract. Ordinary cache publication/initialization and its failure semantics predate this PR, so no unrelated race finding is claimed here.

Local runs at the PR head, using SDK 10.0.400, the net8.0 test target and Roslyn 4.8.0:

```bash
flock /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 dotnet test LiteDB.AotTests/LiteDB.AotTests.csproj -c Release -p:TestingEnabled=true --filter FullyQualifiedName~ReviewBCompilerEdgeTests
# 3 failed, 0 passed, 0 skipped: required/file-local/hidden compiler cases (B-sol-tests.log).

flock /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 dotnet test LiteDB.AotTests/LiteDB.AotTests.csproj -c Release -p:TestingEnabled=true --filter 'FullyQualifiedName~ReviewB|FullyQualifiedName~GeneratorIncrementalityTests|FullyQualifiedName~GeneratorAssemblyCompositionTests'
# 4 failed, 9 passed, 0 skipped, 13 total, 2 seconds (B-sol-tests-2.log).
```

The latter failures are the three compiler cases plus the persisted-value case. Positive compiler controls cover a normal model, keyword namespace/type/member names plus multiple partial declarations, and a public nested enum property. Existing four incrementality tests and the assembly-composition test passed; eight concurrent workers also passed ordinary mapper first use plus generated collection use on independent in-memory databases sharing one registered mapper (three iterations per worker).

Not run: full suites, Native AOT publish, actual NuGet pack/restore, old SDK/IDE hosts, platform matrices or exhaustive registration/configuration mutation interleavings. Package discovery and older-host support were inspected, not independently qualified. Existing ownership tests were read but not executed. Later top-of-stack removal of mapper cloning was inspected; head-only clone isolation coverage is not claimed for the top. A supplementary run of the existing ownership tests was cancelled while still waiting for the shared lock; no additional result is claimed. The lead subsequently corrected the lock command to `flock -o`; the queued run was restarted with that option, then cancelled without entering dotnet. No source fixes, pushes, remote comments, CI changes or delegates. Reproduction source and logs are retained alongside this report; temporary repository test source and reviewer-created bin/obj outputs are removed at completion.
