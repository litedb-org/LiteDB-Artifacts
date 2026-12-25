# PR #3184 — mapping parity review

Summary: **1 high, 4 medium**, all reproduced at the final stack commit. Six focused repro tests fail on the documented mismatches; no product fixes applied.

Reviewed Head b4bd009b52201750fcf9f71e8bfe5b1dda2ac3e7; base 39a63f9314f6622f8a9a22caef151a1ed5129279. Findings below are retained only after checking the final stack state (67b60845d4116bdd08e2194ad10d7855cb9fad34).

## Findings (all reproduced at the top)

### 1. Single generated Insert/Upsert commits before auto-ID setter failure
- Severity: **high**. Head and top: `LiteDB/Client/Database/GeneratedLiteCollection.cs:54` (Insert) and `:160` (Upsert); the file is identical at final stack commit 67b60845.
- Steps: annotate a sealed model with writable `string? Id`, leave Id null, register generated mappings, call `GetGeneratedCollection<Model>("data").Insert(new Model())` with default auto-ID. Generated serialization emits null `_id`; RemoveEmptyId removes it; the engine inserts an ObjectId and commits. Only afterward line 59 casts that ObjectId to string via the generated setter, raising InvalidCastException. Retrying creates another row. The same ordering affects a valid int/Guid ID setter which throws, and single-entity Upsert.
- Wrong result: operation throws but the row remains committed and the caller's ID remains unset. Expected: fail before writing for an incompatible ID type, or roll back if a setter fails. Ordinary collection Insert prechecks ObjectId compatibility in `Collections/Insert.cs:107` and invokes setters while the engine enumerates, before commit; generated batch insertion already invokes setters during enumeration.
- Evidence: `Review3184_StringIdFailureCommits`: ordinary throws LiteException, count 0; generated throws InvalidCastException, count **1**. At the final stack commit, `Review3184_StringIdFailurePersistsAfterReopen` also confirms **1 insert row and 1 upsert row after closing and reopening the file**, although both calls threw. Test/log paths below.
- Confidence: **reproduced**. Proposed fix: use SerializeForInsert for single Insert and Upsert too, and mirror ordinary auto-ID assignability validation before writing. Retain tests for incompatible IDs and throwing setters, including reopened files.

### 2. Inherited <ConcreteTypeName>Id is not selected as the generated ID
- Severity: **medium**. Head and top: `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:150` (unchanged).
- Steps: base class declares `public int ReviewIdDerivedId { get; set; }`; annotated sealed `ReviewIdDerived : ReviewIdBase` inherits it. Insert an instance whose inherited ID is 42 using ordinary and generated collections.
- Wrong result: ordinary mapper stores `_id: 42`; generated mapper stores ReviewIdDerivedId as an ordinary field and invents an ObjectId `_id`. FindById(42), update/upsert identity and indexes consequently differ. Expected: match the reflection mapper's ID selection, including its `<ReflectedTypeName>Id` precedence before `<DeclaringTypeName>Id`.
- Evidence: `Review3184_InheritedId` failed: expected 42, actual ObjectId. `BsonMapper.GetEntityMapper.cs:201` selects `x.ReflectedType.Name + "Id"`; analyzer only tests `property.ContainingType.Name + "Id"` and records IsDeclaringTypeId. It can also prefer a base-named ID where reflection prefers the concrete-named one.
- Confidence: **reproduced**. Proposed fix: carry concrete-type ID matching into the descriptor and apply the same complete precedence as GetIdMember; test inheritance with both matching names present.

### 3. Models with an accessible default constructor silently bypass [BsonCtor]
- Severity: **medium**. Head and top: `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:42` and `LiteDB.SourceGenerator/Emission/GeneratedExecutionEmitter.cs:35` (unchanged).
- Steps: an annotated supported sealed class has a public parameterless constructor plus `[BsonCtor] public Model(string name)` which establishes additional object state. Read `{_id: 1, Name: "hello"}` through ordinary and generated collections.
- Wrong result: ordinary invokes the attributed constructor; generated always invokes `new Model()` and sets properties. Constructor state/validation is bypassed with no diagnostic. The docs call BsonCtor unsupported and promise error diagnostics for unsupported annotated shapes, but Analyze checks only for any default constructor and never inspects BsonCtor.
- Evidence: `Review3184_BsonCtor`: an ignored UsedBsonCtor flag is true for ordinary mapping and false for generated mapping.
- Confidence: **reproduced**. Proposed fix: emit a clear unsupported-model diagnostic when BsonCtor is present, or implement the selected constructor's binding semantics.

### 4. Generated narrowing conversions silently wrap out-of-range stored numbers
- Severity: **medium**. Head and top: `LiteDB.SourceGenerator/Emission/GeneratedExecutionEmitter.cs:215` (byte; also sbyte/short/ushort/uint and enum conversions nearby), unchanged.
- Steps: insert a raw document `{_id: 1, Value: 300}` and read it using an annotated model with `public byte Value {get;set;}`. Such a document can come from an older/wider DTO or a raw UpdateMany.
- Wrong result: generated mapping returns **44**, whereas ordinary mapping raises a contextual LiteException with OverflowException. Updating the generated object then persists the truncated value. Signed-to-unsigned casts and small underlying enum types have analogous unchecked conversions.
- Evidence: `Review3184_ByteOverflow`: ordinary error `Value was either too large or too small for an unsigned byte`; generated byte 44. The generator emits `(byte)value.AsInt32`; ordinary Deserialize uses Convert.ChangeType for these small scalar types, and checked enum conversion in DeserializeEnumNumber.
- Confidence: **reproduced**. Proposed fix: emit range-checked conversions that preserve ordinary mapper behavior (retaining intentional UInt64 signed-bit-pattern handling); cover scalar and enum limits with raw BSON inputs.

## Evidence so far
- Repro source: `/tmp/litedb-proto/reviews/stack/round-1/pr-3184/A-sol-repro.cs`.
- Head log: `/tmp/litedb-proto/reviews/stack/round-1/pr-3184/A-sol-tests.log`.
- Command: `flock /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 dotnet test LiteDB.AotTests/LiteDB.AotTests.csproj -c Release -p:TestingEnabled=true --filter FullyQualifiedName~Review3184 --logger 'console;verbosity=normal'`.
- At b4bd009b: 4 discovered, 4 failed on the asserted mismatches (expected for repro tests).

### 5. Document LINQ bindings ignore registered converters for native scalar types
- Severity: **medium**. Head and top: `LiteDB/Client/Mapper/BsonMapper.GeneratedExecution.cs:189` and `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.Bind.cs:17`; cached rebinding also selects SerializeGeneratedConstant in LinqExpressionCache.cs. These paths are unchanged at the top.
- Steps: register a Guid converter which persists Guids as `ToString("N")`; insert a raw document with Key set to `mapper.Serialize(guid)`; query `collection.Count(doc => doc["Key"].AsGuid == guid)` on a BsonDocument collection. Unlike generated typed collections, raw-document collections allow this mapper configuration.
- Wrong result: binding emits BSON Guid directly, so it cannot equal the stored string. Before this PR the binder used mapper.Serialize and therefore the registered Guid converter. The same issue applies to custom int/enum/etc. converters and nested constants. Expected: custom registrations retain precedence over built-in scalar conversion, just as in BsonMapper.Serialize.
- Evidence: full trace: Bind now selects SerializeGeneratedConstant for a BsonDocument root; its Guid case returns at line 202 before the custom serializer lookup at line 223. The query compares this Guid parameter with the string field and misses the row. The cache's Bind makes the same selection, so caching does not restore the registration.
- Runtime evidence: `Review3184_DocumentQueryHonorsRegisteredGuidConverter` at final stack commit: parameterized query count **1**, LINQ count **0** (assert expected 1, actual 0).
- Confidence: **reproduced**. Proposed fix: after the null/BsonValue guard, consult registered converters before the native scalar switch, including recursive calls. Preserve the existing direct-string LINQ binding semantics.

## Final validation
- Final stack revision: **67b60845d4116bdd08e2194ad10d7855cb9fad34** (includes bce0a54311c34aaa993d814577a725a2c11b23b6).
- Repeated the same lock-protected filtered test command at that revision: **6 discovered, 6 failed**, all on the expected finding assertions; test execution 0.8599 seconds. Four original comparisons were rerun, plus file reopen and converter cases.
- Final log: `/tmp/litedb-proto/reviews/stack/round-1/pr-3184/A-sol-top-tests.log`; supplemental source: `/tmp/litedb-proto/reviews/stack/round-1/pr-3184/A-sol-converter-repro.cs`.
- Removed the two temporary test files and this worktree's LiteDB/LiteDB.SourceGenerator/LiteDB.AotTests bin/obj build outputs after preserving source and logs. Returned the worktree to detached PR head.

## Already gone at the top
None of the retained findings. The generator, generated collection, generated-constant serializer, ordinary ID selection, and LINQ binding/cache files implicated above are byte-identical between PR head and final stack commit 67b60845.

## Review scope and limits
Read the reviewer brief, AGENT-RULES-sol, applicable repository rule files, v6 decision register, AOT supported-subset documentation, generator analysis/emission/model/diagnostic code, generated execution/configuration/collection/scalar paths, ordinary mapper member/constructor/serializer/deserializer/ID paths, LINQ binding/cache/member resolution and query projection/grouping/vector changes, clone and file-storage mapping changes. Inspected selected new mapping/diagnostic/inheritance/enum/operation/configuration test coverage and the broader production diff. No settled v6 decision is challenged here. Unsupported polymorphic entity classes, structs, init/private-setter members, BsonRef, arbitrary collections and custom mapper configuration are deliberately restricted; those documented restrictions alone are not reported as parity defects.

Did not exhaustively read every new test, platform integration fixture, workflow, packaging script or the whole 15K-line PR diff. Shared admission and unrelated storage changes received a lighter read. Did not run the full suite, native AOT publish, packaged-consumer validation, stress, benchmarks, platform matrix or crash/power-loss tests. Runtime evidence is focused managed net8.0 on Linux; the file reopen repro is graceful close/reopen, not crash recovery. No product fixes or external mutations were made. Temporary review test sources are retained with the report, not proposed as a repository change.
