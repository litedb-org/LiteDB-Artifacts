# D-opus: PR #3184, focus D (whole diff; do tests, gates and CI prove what they claim)

Base `39a63f931`, head `b4bd009b5`, top checked at `67b60845d` (#3210).
The files of findings 1-8 and 10-11 are byte-identical at head and top, so the line numbers hold for both; exceptions are given in the finding.

Counts: critical 0, high 2, medium 3, low 6.

Repro used for 1, 2, 3, 5, 10, 11: a net8.0 console project that references `LiteDB.csproj` and `LiteDB.SourceGenerator.csproj`
(as analyzer), run at head and again at top with the same output. "Ordinary" is `GetCollection<T>` and "generated" is
`GetGeneratedCollection<T>` for the same class in the same build. Finding 3 was also run against the 5.0.21 package.

---

## 1. HIGH - A generated insert with an unset string ID throws, but the row is committed, and the collection can then no longer be read

- `LiteDB/Client/Database/GeneratedLiteCollection.cs:54-59` (Insert), `:160-164` (Upsert), `:108` (`RemoveEmptyId`)
- Steps: `[BsonSourceGenerated] sealed class Cust { public string Id {get;set;} public string Name {get;set;} }`, then
  `GetGeneratedCollection<Cust>("c").Insert(new Cust { Name = "x" })`. The ID is null; an empty or whitespace string has the same path,
  because the default mapper turns it into BSON null.
- Why: `ResolveAutoId` gives `ObjectId` for a string ID. `RemoveEmptyId` removes the null `_id`, the engine creates an ObjectId and commits,
  and only then `_id.Setter` casts the ObjectId to `string`. The ordinary collection refuses before the engine call
  (`Collections/Insert.cs`, `RemoveDocId`, `DataTypeNotAssignable`); the generated copy of that method lost both checks.
- Output (head and top):
  ```
  ordinary  insert null string id: THROWS LiteException: Data type System.String is not assignable from data type LiteDB.ObjectId
  ordinary  rows after both failed:                      (none)
  generated insert null string id: THROWS InvalidCastException: Unable to cast 'LiteDB.ObjectId' to 'System.String'
  generated upsert null string id: THROWS InvalidCastException: (same)
  generated rows after both failed: {"_id":{"$oid":"..."},"Name":"x"} | {"_id":{"$oid":"..."},"Name":"y"}
  generated FindAll after: THROWS InvalidCastException
  ```
- Expected: refused before the write, as in the ordinary collection. Each retry adds another bad row, and one bad row makes every
  `FindAll` or query that returns it fail until it is deleted through the `BsonDocument` API.
- The bulk overloads run the setter inside the enumeration, before the commit, so by reading they roll back (not run).
- Test gap: AotTests cover auto IDs only for int, long, Guid, ObjectId and their nullable forms.
- Confidence: reproduced.
- Fix: copy the two refusals of `RemoveDocId` into `RemoveEmptyId` (or share the method). Add tests for a null string ID on Insert and Upsert that also check that no row was stored.

## 2. HIGH - A generated `Dictionary<string, object>` silently loses entries whose keys differ only by case

- `LiteDB.SourceGenerator/Emission/GeneratedMappingsEmitter.cs:96` (`result[pair.Key] = ...`).
  Same pattern for captured LINQ dictionaries in `LiteDB/Client/Mapper/BsonMapper.GeneratedExecution.cs:250` (that one only read, not run).
- Steps: insert `{ Id = 1, Values = { ["a"] = 1, ["A"] = 2 } }` through a generated collection.
- Output (head and top):
  ```
  ordinary  dict a/A insert: THROWS LiteException: Error serializing 'Bag.Values': Dictionary keys serialize to the same BSON field name 'A'.
  generated dict a/A insert: 1
  generated dict stored: {"_id":1,"Values":{"a":2}}
  ```
- Expected: the same refusal. `BsonDocument` ignores case, `Dictionary<string, object>` does not. The insert reports success and one value is gone.
- Test gap: the dictionary tests and the smoke scenarios use distinct keys only.
- Confidence: reproduced.
- Fix: check `ContainsKey` before the assignment in both places and throw the ordinary mapper's message.

## 3. MEDIUM - LINQ `Find` on file storage with a class as file ID worked in 5.0.21 and now throws

- `LiteDB/Client/Storage/LiteStorage.cs:91` (`GetGeneratedExpression`), then `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.Mapping.cs:87`
- Steps: `class Key { int Tenant; string Name; }`, `var fs = db.GetStorage<Key>()`, upload two files, then query.
- Output:
  ```
                                         5.0.21   head and top
  fs.Find(f => f.Id.Tenant == 1)         1        InvalidOperationException: No source-generated entity mapper is registered for 'Key'.
  fs.Find(f => f.Id == id)               1        NotSupportedException: A LINQ expression captured a value of type 'Key' ...
  fs.Find("_id.Tenant = 1")              1        1
  ```
- Expected: ordinary JIT applications keep working after a recompile. The code compiles and fails at run time, and the message speaks of
  source-generated mappers, which this application does not use. `docs/AOT.md` states the captured-object rule for `BsonDocument` and generated
  collections, not for file storage. `docs/migration-v6.md` does not mention it.
- Test gap: `Storage_Mapping_Tests` has `CompositeId` cases for upload, `FindById` and `FindAll`, but no LINQ predicate on the ID.
- Confidence: reproduced (5.0.21, head, top).
- Fix: for a `TFileId` that is not mapping-free, translate with the runtime mapper. `GetStorage<TFileId>` already carries the trim and AOT warnings. Add both predicates to `Storage_Mapping_Tests`.

## 4. MEDIUM - The AOT suite gate is green when a test fails in both modes, and for Alpine/musl no other job sees the failure

- `scripts/validate-aot-test-suite.sh:174` (only prints), exit code from `:193-207`; `docs/AOT.md:335` (head) / `:337` (top);
  `.github/workflows/_reusable-ci.yml:341-380` (the numbers are for head; the Alpine job is at the same lines at top)
- Claim: "Failures that also fail under the JIT are reported, not gated: they are ordinary test failures, which the regular test jobs gate
  (on macOS only in the full tier ...)."
- That is not true for musl. No workflow runs the ordinary suite on Alpine; besides `aot-parity-alpine`, Alpine appears only in the arm32
  storage subset at top. A LiteDB defect that shows on musl in both modes is therefore green in every job.
- The output already contains such failures. CI run 51477388458 (top of the stack, green), Alpine legs: 4 tests in shard 1 and 24 in shard 2
  fail in both modes, for net8.0 and for net10.0, and the jobs say "Passed". Today's 28 come from the container: `/tmp` on overlay is not
  qualified storage, and root ignores missing create rights. They are `TransactionHandleSharedProcess` Mapped_* (4),
  `DirectHostReadOnlyAdmission` (4), `SharedOneFileMutexStoreProcess` (2) and `TransactionHandleReviewSafety`
  Shared_handle_commit_death (18). A 29th with a real cause would look the same, and the artifact is uploaded only on `if: failure()`.
- `scripts/test-aot-test-suite-gate.py` fixes this behaviour: `retry=baseline_fail, gate exit=0` (run, passes).
- Confidence: reproduced for the gate; the CI output was read from the job logs. No real musl defect is known.
- Fix: fail on both-mode failures that are not listed. The TSV already names host-specific ones as comments; make them entries with a platform.
  Or add an ordinary JIT leg on Alpine. Correct the sentence in `docs/AOT.md`.

## 5. MEDIUM - Generated maps silently cut numbers that do not fit; the ordinary mapper throws

- `LiteDB.SourceGenerator/Emission/GeneratedExecutionEmitter.cs:215-221` (byte, sbyte, short, ushort, uint) and `:264` (small enums);
  `LiteDB/Client/Mapper/GeneratedScalarConverter.cs:55-56` (uint and enum projections, read only)
- Steps: the stored document has `Level: 300`, the class has `byte Level` (or a byte enum).
- Output (head and top):
  ```
  ordinary  byte prop from 300: THROWS LiteException: Error deserializing 'Nar.Level' from Int32: Value was either too large or too small for an unsigned byte.
  generated byte prop from 300: 44
  generated byte enum from 300: 44
  ```
- Expected: an error. A read followed by `Update` writes 44 back, so the stored value is lost. It needs a file whose writer used a wider type.
- Test gap: AotTests and the fuzz check only read values that the same type wrote.
- Confidence: reproduced (byte and byte enum); the other widths traced through the same table.
- Fix: emit `checked(...)` for the narrowing casts, and use the checked enum conversion of `DeserializeEnumNumber`. Leave the UInt64 bit pattern unchecked.

## 6. LOW - A failure that only Native AOT shows passes the gate if one retry succeeds, and the evidence is dropped

- `scripts/validate-aot-test-suite.sh:151-166` ("Flaky, passed on retry"); ledger entry `aot-parity-jobs-added`,
  `.github/safety/coverage-ledger.json:1955` (head) / `:2079` (top)
- The ledger says a leg "fails on any test that passes under the JIT and fails as Native AOT unless it is a listed known difference or" the
  exact rejection. The script has a third way out, the retry, which neither the ledger nor `docs/AOT.md` names. It also covers a test that
  crashed the process, because the supervisor records a crash as a normal Fail. The log survives only as one console line, as artifacts are
  uploaded only on failure.
- This matters for timing defects that appear only as Native AOT, such as the leaked read lease on ARM64 (#3207).
- The ledger also says the whole suite runs "under the JIT and as Native AOT"; the JIT build reruns only the failures, as its own `reason` says.
- No "Flaky" line appears in run 51477388458.
- Confidence: reproduced with the gate's own fixture (`retry=pass, gate exit=0`); the crash case is traced.
- Fix: do not retry crashes, upload the results whenever a retry was used, and describe the retry in the ledger and the docs.

## 7. LOW - The stable release workflow stops at its Test step, so the package gates this PR adds there never run

- `.github/workflows/publish-release.yml:79-81`, `tests.runsettings:4`; claims in `docs/SourceGeneratorPackage.md:69` and `docs/versioning.md`
- "Test" runs the whole solution unpartitioned with `timeout-minutes: 8` and a 300 s session limit. The same suite takes about 34-36 minutes
  (net8.0) and 25-32 minutes (net10.0) in CI, where `run-ci-tests.ps1 -PartitionSuite` splits it to stay inside that limit. The step fails, and
  every later step (generator tests, trimmed executable, package consumer, archive and version checks, push) is skipped.
- The docs say this workflow "runs those gates directly". It cannot reach them. It fails closed, so nothing wrong is published.
- The time limits are older than this PR; the PR adds the gates behind them and the claim.
- Confidence: traced from the measured CI times; the workflow was not run.
- Fix: use `scripts/run-ci-tests.ps1 -PartitionSuite` or call `_reusable-ci.yml`, as the prerelease workflow does.

## 8. LOW - The fuzz check for generated mappings cannot see a wrong number type

- `LiteDB.Fuzz/Targets/GeneratedMappingCheck.cs:32` (`document.Equals(expected)`)
- The comment promises "the same documents". `BsonValue.Equals` compares numbers by value across types, so a generator that writes `Score`
  as Double, or an enum as Int64, still passes. Run: a document with Int64 5 and Int32 1 `Equals` one with Double 5.0 and Decimal 1 -> `True`.
- The effect is small because `BsonCompatibilityAssert` in AotTests compares types strictly for fixed values.
- Confidence: reproduced.
- Fix: compare `BsonSerializer.Serialize` bytes (or type and value per field).

## 9. LOW - `docs/AOT.md` says the "complete current-commit smoke suite" is verified on iOS, but that run predates the v6 storage code

- `docs/AOT.md:237` (head) / `:239` (top); `docs/ios-aot-validation.md:3-4`
- The report names commit `d774a4167` (2026-09-17). `git ls-tree` of that commit has no `LiteDB/Client/Direct` and only four files in
  `LiteDB/Client/Shared`: no process host, no native admission, no path fence. On iOS the head takes the unsupported-platform route (D-23, D-27),
  which that run could not exercise. No CI job runs the iOS or Unity scripts.
- Confidence: traced. I found no iOS failure and cannot run iOS here.
- Fix: replace "current-commit" with the commit and date and say that v6 storage has not been run on iOS, or repeat the run.

## 10. LOW - The SQL sweep reports "every ... SELECT clause" but skips `EXPLAIN` and `FOR UPDATE`

- `LiteDB.AotSmokeTests/SqlSweepScenarios.cs:41` and its class comment; `docs/AOT.md:297` (head)
- `LiteDB/Client/SqlParser/Commands/Select.cs:33` and `:175` parse both. Neither word occurs in the sweep. Unlike the method and function
  tables, the statement list is written by hand and nothing compares it with the parser, so a new clause would be missed as well.
  The system collections are all covered today.
- Confidence: traced (lists compared by hand).
- Fix: add one `EXPLAIN SELECT` and one `FOR UPDATE` statement, and say in the message that the list is maintained by hand.

## 11. LOW - A model with a `required` property fails with CS9035 inside the generated file instead of an LDBSG diagnostic

- `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:42`; the emitted `new T()` is in `GeneratedExecutionEmitter.cs`
- Steps: `[BsonSourceGenerated] public sealed class Req { public int Id {get;set;} public required string Name {get;set;} }`
- Output (top): `LiteDbGeneratedMappings.g.cs(440,30): error CS9035: Required member 'Req.Name' must be set in the object initializer or attribute constructor.`
- Expected: `LDBSG001` or `LDBSG002` on the class. `docs/AOT.md` does not list `required` as unsupported. The build stops, so no data is at risk.
- Confidence: reproduced at top; the analyzer and emitter are unchanged from head.
- Fix: report a diagnostic for required members when the constructor has no `[SetsRequiredMembers]`, or emit `new T { Name = default! }`.

---

## Already gone at the top

Nothing. All findings above still exist at `67b60845d`.

## Checked, no finding

- Gate script: exit codes, `pipefail`, crash and timeout handling, a test missing from the AOT run, shard arguments, stale entries. The 16
  fixture cases of `test-aot-test-suite-gate.py` pass.
- `ExpressionsWithoutDynamicCode_Tests`: the private thunk counter it reads exists on .NET 8.0.30 and 10.0.11 (small probe), so the test is not empty.
- Method and function sweeps are compared with LiteDB's own tables and fail on a missing entry.
- NuGet push globs do not pick up the synthetic validation packages.
- iOS opens skip native admission before any native call, so the Linux constants in `AdmissionDirectory` are not used there.
- Minor, not counted: some path-fence tests `return` instead of reporting Skip on Windows, as root or without ACL support, so on Alpine (root) they count as passed.

## What I read

The diff has 232 files. Read in full (diff, and the surrounding code where needed):

- `.github/` (all 7), `.gitignore`, `LiteDB.sln`, root `README.md`
- `scripts/` (all 8), `integration/**` sources, project file, `link.xml`, manifest
- `LiteDB.AotTestHost/**`, `LiteDB.AotSmokeTests/**`, `LiteDB.AotTests/**`, `LiteDB.AotBenchmark/**`
- `LiteDB.SourceGenerator/**`, `LiteDB.SourceGenerator.PackageConsumer/**`
- `LiteDB.Fuzz/**` and `LiteDB.Fuzz.Tests/**` changes, all `LiteDB.Tests/**` changes
- `LiteDB/**`: all changed sources, including `Client/Shared`, `Client/Storage`, `Client/Mapper`, `Client/Database`, `Document/Expression`, `Utils`
- `docs/`: `AOT.md`, `SourceGeneratorPackage.md`, `ios-aot-validation.md`, and the changes in the other five files

Also, outside the diff: `full-ci.yml`, `Directory.Build.props`, `GitVersion.yml`, `tests.runsettings`, part of `docs/ci-partition-capacity.md`, and logs of CI run 51477388458.

## What I did not read

- The Unity `.meta` files (names only).
- Existing code called by the changes, except where a finding or a check above needed it.
- The top-of-stack versions of changed files, except those named in the findings and the diffs of `AdmissionDirectory`, `NativeAdmission.PathFence`, `BsonMapper.cs`, `Mapper/Linq` and `docs/AOT.md`.
- Other reviewers' files.

## What I could not check

- No Native AOT publish, no full suite, nothing on macOS, Windows, ARM64, Alpine, iOS or Unity was run here. Statements about those come from code, docs or CI logs.
- The release workflow was not run.
- `Client/Shared` changes (path fence, ACL copy) were reviewed by reading only; I found no defect there but ran no multi-process test.
