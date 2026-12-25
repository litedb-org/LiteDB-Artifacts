# PR #3184 (phase 6: Native AOT, source-generated mapping), round 1

Base `39a63f931`, head `b4bd009b5`, top `bce0a5431` (#3189) and `67b60845d` (#3210). Lines are for the top. #3210 changes none of the code
cited here (compared by file), except unrelated lines of `_reusable-ci.yml`.

## 1. Verdict

**Highest valid severity: high. 3 high, 12 medium, 17 low. 0 critical.** 54 reported items became 32 after merging duplicates. No item was
rejected as a whole; section 5 lists changed severities and corrected claims.

Seven reviewers finished normally. **C-sol** wrote its complete report and was then stopped by its provider's content filter before its
closing message. I did not restart it. Its last comparison (5.0.21) had already finished, and I read it from the logs.

Evidence in this folder:
- `tests/Round1Pr3184Tests.cs`: failing tests (copy into `LiteDB.AotTests/`). At `bce0a5431`: 25 cases, 23 fail as described, 2 controls pass (`lead-round1-top.log`).
- `tests/filestorage-5021-upgrade.cs`, `tests/storage-and-dictionary-5021.cs`, `tests/linq-closed-span-call.cs`: programs run against the real
  5.0.21 package and the top (`lead-run2-top.log`, `lead-run3.log`, `lead-run4.log`).

"Reproduced" means that I ran it myself at the top. "Traced" means that I followed code, metadata or CI output, but did not run it.

---

## 2. Valid findings

### High

**H1. A failed generated `Insert(T)`/`Upsert(T)` leaves a committed document, and the collection can then no longer be read**
- `LiteDB/Client/Database/GeneratedLiteCollection.cs:54-59` (Insert), `:160-165` (Upsert), `:108` (`RemoveEmptyId`)
- Steps: model with `string? Id` (or `byte[]? Id`), Id not set. `""` and blanks count as not set. Call `Insert` or `Upsert`.
- Wrong: `InvalidCastException`, but the document is stored with an ObjectId. Each retry adds one more. For a string Id, every later `FindAll` throws.
- Expected: as `GetCollection<T>`: `LiteException` before the write, nothing stored.
- Cause: the setter runs after the commit, and the two checks of `LiteCollection.RemoveDocId` are missing. Batch writes go through `SerializeForInsert`, which sets the id before the commit (traced).
- Evidence: reproduced, `F1_*`. `FindAll` failure in `lead-run2-top.log:77`.
- Fix: send single writes through `SerializeForInsert` and copy both checks of `RemoveDocId` into `RemoveEmptyId`.
- Found by: A-opus, A-sol, B-opus, D-opus.

**H2. File storage ignores registered converters, so files written by 5.0.21 cannot be opened or are read wrong**
- `LiteDB/Client/Storage/LiteFileInfoMapping.cs:89-96` (write), `:117-129` (read); used for every `LiteDatabase` since `LiteStorage.cs:27-32`
- Affects ordinary applications that never use AOT. Only converters for the ID and for the whole `LiteFileInfo` are honoured.
- Steps and results, same converter in both versions:

  | Converter | 5.0.21 | Top |
  |---|---|---|
  | `DateTime` as ISO text | `FindById`, `OpenRead`, `FindAll`, `Upload` work | all four throw `InvalidCastException` on the same file |
  | `string` with a prefix | file name `a.txt` | file name `encoded:a.txt`, no error |

- The content is intact, but cannot be reached through file storage. New records are also written in another form than 5.0.21 wrote.
- Evidence: reproduced with a file written by 5.0.21 (`DateTime`), and with a document in the form 5.0.21 writes (`string`).
- Fix: use `TrySerializeRegistered`/`TryDeserializeRegistered` for each member, as is done for the ID. C-sol also traced that
  `OnDeserialization`, custom member serializers and ignored members are bypassed; check those in the same change.
- Found by: A-opus, C-sol.

**H3. On .NET Framework 4.6.2 and 4.7 a LINQ query with a captured value cannot run**
- `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.Mapping.cs:118`, `LinqBindingEvaluator.cs:27`
- Steps: installed runtime 4.6.2 or 4.7, `int min = 18; col.Find(x => x.Age > min)`.
- Wrong: `Evaluate` contains a call to `Expression<T>.Compile(bool)`, which those versions do not have. A plain captured local does not
  execute that line, but the runtime resolves it when it compiles `Evaluate`, so the call fails with `MissingMethodException`.
- Expected: works, as in 5.0.21 and at the base of this PR (`Compile()`). `docs/migration-v6.md:19`, `:511`, `:547` promise 4.6.2 and later.
- Evidence: traced. Reference assemblies: absent in 4.6.2, present in 4.7.2 (`lead-run4.log`). Not run on a real 4.6.2 or 4.7. The net462 CI leg may run on 4.8 and then cannot show it.
- Fix: `Compile()` in both LINQ files, which also fixes M9. `Enumerable.Prepend` in `StringResolver.cs:26` is older than this PR and, per C-opus, also missing in 4.6.2.
- Found by: C-opus.

### Medium

**M1. `<ClassName>Id` declared in a base class is not the id**
- `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:127`, `:151-156`. Reflection: `BsonMapper.GetEntityMapper.cs:201`.
- Steps: `CustomerBase { int CustomerId }`, `[BsonSourceGenerated] sealed class Customer : CustomerBase`.
- Wrong: no diagnostic; duplicates are accepted, `FindById(5)` finds nothing, `Update` throws, and documents written by `GetCollection<Customer>` read back with `CustomerId = 0`.
- Related: `Employee { EmployeeId } : Person { PersonId }` gets `LDBSG003`, while reflection takes `EmployeeId`.
- Evidence: reproduced, `F3_*`. `docs/AOT.md:113` claims the reflection mapper's precedence but leaves out this step.
- Fix: try the annotated class's name before the declaring class's name; correct the doc.
- Found by: A-opus (high), A-sol (medium). Medium: an uncommon shape in a new opt-in API, and the first `FindById` shows it.

**M2. `[BsonIgnore]` on a `new` property is not honoured, and the ignored value is stored**
- `BsonModelAnalyzer.cs:75-78`, `:195-226`
- Steps: base has `Secret`; the model declares `[BsonIgnore] public new string Secret`.
- Wrong: `{"_id":1,"Secret":"s3cret","Other":"o"}`, no diagnostic. Expected `{"_id":1,"Other":"o"}`. With separate storage, the ignored value replaces the base value.
- Evidence: reproduced, `F4_*`. Fix: drop hidden base properties, or report `LDBSG003` for any hidden mapped property.
- Found by: B-opus, B-sol.

**M3. `[BsonField("_id")]` is taken as the id, but gets no auto-id and no setter**
- `BsonModelAnalyzer.cs:137-179`, `Emission/GeneratedMappingsEmitter.cs` (`AutoId`, `Setter`)
- Wrong: two inserts with `Key = 0` end in a duplicate key; reflection gives 1 and 2. With `BsonAutoId.Int32`: `NullReferenceException` after the document is stored.
- Evidence: reproduced, `F5_*`. Fix: treat the member stored as `_id` as the id, or report a diagnostic.
- Found by: B-opus.

**M4. Numbers that do not fit are cut instead of refused**
- `Emission/GeneratedExecutionEmitter.cs:215-221`, `:261-264`; also `GeneratedScalarConverter.cs:55-56` (traced)
- Wrong: 300 read as `byte` gives 44, 70000 as `short` 4464, -1 as `uint` 4294967295, and 300 as a byte enum gives another valid name. The next `Update` stores the wrong value.
- Expected: `LiteException`, as with reflection. Evidence: reproduced, `F6_*`.
- Fix: checked conversions; keep `unchecked` only for `ulong`.
- Found by: A-opus, A-sol, D-opus.

**M5. `Find(query, skip, limit)` and `FindOne(query)` change the caller's `Query`**
- `GeneratedLiteCollection.cs:349-350`, `:361`
- Wrong: after `FindOne(q)`, `Find(q)` and `Count(q)` return 1 instead of 5, without an error. Evidence: reproduced, `F7_*`.
- Fix: copy the query, as `LiteCollection.Find(Query, ...)` does.
- Found by: A-opus, C-opus.

**M6. A dictionary with keys that differ only in case loses an entry**
- `Emission/GeneratedMappingsEmitter.cs:96`; the same pattern in `BsonMapper.GeneratedExecution.cs:250` (traced)
- Wrong: `{ id = 1, ID = 2 }` is stored as `{"id":2}` and the insert reports success. The v6 reflection mapper refuses it.
- Evidence: reproduced, `F8_*`. Fix: refuse when the key already exists.
- Found by: D-opus (high), A-opus (medium). Medium: 5.0.21 dropped the entry in the same way (`lead-run3.log`), and the input is uncommon.

**M7. LINQ on a `BsonDocument` collection ignores registered converters**
- `BsonMapper.GeneratedExecution.cs:189-226`, used by `LinqExpressionTranslator.Bind.cs:17` and `LinqExpressionCache.cs`
- Affects ordinary applications. Steps: register a `Guid` converter to text, then `col.Count(x => x["Key"].AsGuid == id)`.
- Wrong: 0 rows, expected 1. With an `int` converter 5.0.21 finds the row and the PR does not (`C-repro-5021-list.log`, `C-repro-jit-list.log`).
- Evidence: reproduced, `F9_*`. Fix: look up registered converters before the built-in types, also for nested values.
- Found by: A-sol, C-sol.

**M8. File storage with a class as file ID can no longer be queried with LINQ on the ID**
- `LiteStorage.cs:91`, `LinqExpressionTranslator.Mapping.cs:87`, `BsonMapper.GeneratedExecution.cs:268`
- Affects ordinary applications. `fs.Find(f => f.Id == id)` and `fs.Find(f => f.Id.Tenant == 1)`: 1 file in 5.0.21, `NotSupportedException` and `InvalidOperationException` at the top. The text form works.
- Evidence: reproduced (`lead-run3.log`). Not in the migration guide.
- Fix: use the ordinary `GetExpression` when the ID type needs runtime mapping.
- Found by: C-opus, D-opus.

**M9. A closed sub-expression with a span call throws on the normal JIT (.NET 10, C# 14)**
- `LinqExpressionTranslator.Mapping.cs:117-118`
- Affects ordinary applications. `col.Find(x => x.B == ids.SequenceEqual(ids2))` and `x.S == Helper(ids.Contains(3))`: 1 row in 5.0.21, `NotSupportedException` at the top. `ids.Contains(x.Id)` works.
- Evidence: reproduced (`lead-run4.log`). Cause: the interpreter cannot call methods with span parameters. Fix: `Compile()`, as in H3.
- Found by: C-opus.

**M10. An ignored `Id` changes which member becomes `_id`**
- `BsonModelAnalyzer.cs:75`, `:143-167`; reflection chooses the id before it drops ignored members
- Steps: `{ [BsonIgnore] string Id; int AccountId; }`. Wrong: `_id` is 7; with reflection `_id` is an ObjectId and `AccountId` an ordinary field. No diagnostic, so the two mappers do not understand each other's files.
- Evidence: reproduced, `F10_*`. Fix: choose the id first, or report `LDBSG003`.
- Found by: A-opus.

**M11. The Safety evidence job can be green while the Native AOT jobs fail**
- `.github/workflows/_reusable-ci.yml:1119-1122` (`needs`), `.github/safety/ci-evidence.json`
- `aot-smoke-linux`, `aot-parity` and `aot-parity-alpine` are in neither list. `docs/rules/safety-evidence.md` names this job as the merge gate and says that it requires every declared job.
- Evidence: traced. The workflow as a whole still turns red. Fix: add the three jobs to both lists.
- Found by: D-sol.

**M12. Failures on Alpine/musl that also fail under the JIT are green everywhere**
- `scripts/validate-aot-test-suite.sh` (prints them, does not fail), `docs/AOT.md:337`
- The docs say the regular test jobs gate such failures. No job runs the ordinary suite on Alpine. In the green run 51477388458 the net8.0 legs
  had 4 + 24 such failures. D-opus attributes them to the container; a real musl defect would look the same.
- Evidence: traced; I checked the counts in the net8.0 job logs. Fix: list the known ones per platform and fail on others, or add an ordinary Alpine leg.
- Found by: D-opus.

### Low

| | Finding | Where | Evidence | Fix | Found by |
|---|---|---|---|---|---|
| L1 | Accepted models give generated code that does not compile, without an LDBSG diagnostic: `required` members (CS9035), `file` types (CS0400), members hidden by `new` (CS0200, CS0037), `[Obsolete(..., true)]` (CS0619). One such model breaks the generated file of the whole assembly | `BsonModelAnalyzer.cs:26-130`, `GeneratedExecutionEmitter.cs:35` | reproduced | support `required`, diagnose the rest | A-opus, B-opus, B-sol, D-opus, D-sol |
| L2 | The generated file raises CS8620, CS8619 and CS0618 for supported models, which breaks `TreatWarningsAsErrors` builds | `GeneratedMappingsEmitter.cs:20-21` | warnings reproduced | `#pragma warning disable` in the header | A-opus, B-opus |
| L3 | `[BsonCtor]` is ignored without the promised error; state set only there is missing after a read | `BsonModelAnalyzer.cs:42`, `docs/AOT.md:117,140` | reproduced | report `LDBSG001` | A-opus, A-sol |
| L4 | Overriding only the getter of a mapped property drops the field from the document | `BsonModelAnalyzer.cs:90,254` | reproduced | look for a setter in the override chain | A-opus |
| L5 | An unsupported model in a `*.g.cs` file gets no diagnostic and fails only at run time | `BsonSourceGenerationAnalyzer.cs:21` | reproduced | analyze and report in generated code | B-opus |
| L6 | `EnsureIndex` without a name throws for a non-ASCII member, and builds a second index for an expression already indexed. Workaround: pass a name | `GeneratedLiteCollection.cs:289-295` | reproduced | share name and lookup code with `LiteCollection` | A-opus (medium), C-opus |
| L7 | `InsertBulk` commits per batch, unlike `LiteCollection`, and this is not documented. The test named after the batch size would also pass if it were ignored | `GeneratedLiteCollection.cs:251-279`, `SourceGeneratedMappingOperationTests.cs:78` | reproduced; test traced | one engine call, or document it and test the batches | A-opus, D-sol |
| L8 | Listed AOT differences are excused by test name only, so a listed test may fail for any reason (195 entries) | `validate-aot-test-suite.sh:117-119,144-146` | reproduced by D-sol; code read | match the failure text as well | D-sol (medium) |
| L9 | A failure seen only as Native AOT passes after one good retry; the ledger does not say so and the results are not uploaded | `validate-aot-test-suite.sh:151-166` | code read | keep the evidence, do not retry crashes, document it | D-opus |
| L10 | The full suite never runs as Native AOT on Linux x64 with .NET 8, although the ledger claims it | `_reusable-ci.yml:289-290`, ledger `aot-parity-jobs-added` | traced | add the shards or correct the ledger | D-sol |
| L11 | The stable release workflow cannot get past its Test step (300 s limit, about 30 min suite), so the new package gates behind it never run. It fails closed | `publish-release.yml:79-81`, `tests.runsettings:4` | traced, not run | use the partitioned run | D-opus |
| L12 | The fuzz check cannot see a wrong number type, because `BsonValue.Equals` compares across types | `GeneratedMappingCheck.cs:32` | reproduced | compare serialized bytes | D-opus |
| L13 | The iOS "complete current-commit" claim is for `d774a4167` (2026-09-17), before native admission and the current shared-mode code | `docs/AOT.md:218,239`, `docs/ios-aot-validation.md:3-4` | traced | name the commit, or repeat the runs | C-opus (medium), D-opus |
| L14 | `Connection=shared` is refused under Mono full AOT (iOS) with a message about Native AOT. The iOS report lists shared mode as passed | `SharedMutexFactory.cs:15-42`, `docs/AOT.md:152-154` | traced | decide, then fix message and docs | C-opus (medium) |
| L15 | The SQL sweep says "every SELECT clause" but has no `EXPLAIN` and no `FOR UPDATE` | `SqlSweepScenarios.cs:41` | traced | add both | D-opus |
| L16 | `Query().Select(x => (Payload)(object)x)` on a document collection publishes trimmed without a warning and then fails. The suppression text says that this cannot happen | `LiteDatabase.cs:115-121`, `LiteQueryable.cs:288-310` | reproduced by C-sol; I read its logs | refuse mapped result types there, or annotate | C-sol (medium) |
| L17 | The README says the DLL is under 450 KB; it is about 1.4 to 1.5 MB. The number is older than this PR | `README.md:13` | measured by C-opus | correct or remove it | C-opus |

---

## 3. Already gone at the top
- Cloned mappers reused `LiteFileInfo` maps of the source mapper: `BsonMapper.Clone` was removed (D-35). Noted by C-sol, C-opus and B-opus; nobody reproduced it.

## 4. Known
- None of the 32 is on the known list. D-opus names #3207 only as an example for L9.

## 5. Rejected, and severities I changed
- Rejected as a whole: none.
- Corrected claim (H3): C-opus wrote that every captured local reaches the missing call. It does not execute it; the method that contains it fails to compile.
- Lowered, because the effect is small or loud, or the workaround is easy: M1 (from high), M6 (from high), L1 (B-sol and D-sol: medium), L3 (A-sol: medium), L6, L8, L13, L14, L16 (from medium).

## 6. Not read, not checked
- The reviewers together read all 232 files; D-sol says all, D-opus all except the Unity `.meta` files.
- Nobody published anything as Native AOT. C-sol made one trimmed publish. Nothing ran on Windows, macOS, iOS, ARM, musl or a real .NET Framework.
- The NuGet packages were not built or inspected, and SDK 8 was not available.
- The path fence, ACL copy and native bindings were read only. No defect was found, but no multi-process test was run.
- I did not run the tests at `67b60845d` myself, only at `bce0a5431`. A-sol, B-opus, C-opus and D-opus ran theirs at `67b60845d`.
- Resources: more than 8 GB of memory and 20 GB of disk were free before each batch. Free disk fell from 39 GB to 36 GB.
