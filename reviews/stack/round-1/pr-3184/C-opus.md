# PR #3184 (phase 6, Native AOT and source-generated mapping): review C, Opus

Focus: trimming and AOT correctness, public API, users who do not use AOT, docs.

- Head `b4bd009b5`, base `39a63f931`.
- Top `bce0a5431`, and `67b60845d` (#3210) on top of it. "At the top" below means `67b60845d`; the cited lines are the same in `bce0a5431`.

**Count: 0 critical, 1 high, 5 medium, 2 low.**

"Trial fix" means that I made the change in a scratch copy of the top, outside every worktree, and ran my probes again. I did not run the repository's tests on it.

---

## F1 (high): on .NET Framework 4.6.2 and 4.7, a LINQ query with a captured value cannot run

**Where (same lines at head and at the top)**
- `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.Mapping.cs:118` (`Evaluate`)
- `LiteDB/Client/Mapper/Linq/LinqBindingEvaluator.cs:27`
- `LiteDB/Document/Expression/BsonExpressionCompiler.cs:53` (used only without dynamic code, so harmless on .NET Framework)

**Steps**
1. Run an app on a machine where the installed runtime is .NET Framework 4.6.2 or 4.7.
2. `int min = 18; col.Find(x => x.Age > min)`.

**Wrong result:** `Evaluate` calls `Expression<T>.Compile(bool preferInterpretation)`. That method does not exist in those versions, so the call must fail with `MissingMethodException`. Every captured local goes through `Evaluate`.

**Expected:** the query runs, as in 5.0.21 and at the base of this PR, which call `Compile()`.

**Evidence**
- I compared every member reference of the built netstandard2.0 `LiteDB.dll` with the .NET Framework reference assemblies. `Expression<T>.Compile(Boolean)` is missing in 4.6.1 and 4.6.2, and present in 4.7.2.
- The base has no `preferInterpretation` in the client LINQ code. This PR adds it.
- The docs promise these versions: `docs/migration-v6.md:389` at head; `:19`, `:511` and `:547` at the top. `:547` says that the build adds the parts 4.6.2 to 4.7.1 lack. It cannot add a missing method on a framework type.
- The net462 test target probably does not show this: .NET Framework 4.x updates in place, so a machine with 4.8 runs those tests on 4.8. I did not check the runners.

**Confidence:** traced, with metadata proof. Not run on a real 4.6.2 or 4.7. I had no 4.7 or 4.7.1 reference assemblies; a web search suggests that the method starts at 4.7.1.

**Fix:** call `Compile()` in the two LINQ files. Runtimes without dynamic code interpret by themselves. In the trial fix only the harmless reference in `BsonExpressionCompiler` remains.

**Related, older than this PR:** `Enumerable.Prepend` (`StringResolver.cs:26`, used for `string.Format` in LINQ) is also missing in 4.6.2.

---

## F2 (medium): a closed sub-expression with a span call now throws on the normal JIT

**Where:** `LinqExpressionTranslator.Mapping.cs:118` (same at the top).

**Steps:** .NET 10, C# 14 (the default there), no AOT. C# 14 binds these array calls to span overloads.
- `col.Find(x => x.S == Helper(ids.Contains(3)))`, with `int[] ids`
- `col.Find(x => x.B == ids.SequenceEqual(ids2))`

**Wrong result:** `NotSupportedException`, with an inner `TypeLoadException`: `ReadOnlySpan<int>` violates the constraint of `FuncCallInstruction`. The interpreter cannot call methods with span parameters.

**Expected:** 1 row each, as in 5.0.21.

**Evidence:** reproduced at head and at the top; 5.0.21 returns 1 row for both with the same source. With the trial fix (`Compile()`) both return 1 row at the top. Plain `ids.Contains(3)` and `ids.Contains(x.N)` work in all versions.

**Confidence:** reproduced.

**Fix:** the same as F1.

---

## F3 (medium): file storage with a class as file ID can no longer be queried with LINQ on the ID

**Where (same at the top)**
- `LiteDB/Client/Storage/LiteStorage.cs:91`: `Find(Expression)` now always uses `GetGeneratedExpression`
- `LinqExpressionTranslator.Mapping.cs:87`
- `LiteDB/Client/Mapper/BsonMapper.GeneratedExecution.cs:269`

**Steps:** no AOT. `var fs = db.GetStorage<FileKey>()`, where `FileKey` is a class with `Tenant` and `Name`. Upload one file.

| Call | 5.0.21 | Head and top |
|---|---|---|
| `fs.Find(x => x.Id == key)` | 1 file | `NotSupportedException`: captured a value of type 'FileKey' |
| `fs.Find(x => keys.Contains(x.Id))` | 1 file | the same |
| `fs.Find(x => x.Id.Tenant == 1)` | 1 file | `InvalidOperationException`: no source-generated entity mapper for 'FileKey' |
| `fs.Find(x => x.Id.Name == "a")` | 1 file | the same |

**Expected:** the results of 5.0.21. `GetStorage<TFileId>` still accepts such a type, and upload and `FindById` still work.

**Evidence:** reproduced at head and at the top. It compiles without a warning. I found nothing about it in the migration guide, and `docs/AOT.md` limit 2 names only `BsonDocument` and generated collections.

**Confidence:** reproduced.

**Fix:** when the ID type needs runtime mapping (`IsMappingFreeFileId` is false), use the ordinary `GetExpression`. In the trial fix, `x.Id == key` and `x.Id.Tenant == 1` return 1 file again, and the other ID types I tried still work.

---

## F4 (medium): `Connection=shared` is refused in .NET iOS apps on Mono full AOT, and the message blames Native AOT

**Where:** `LiteDB/Client/Shared/SharedMutexFactory.cs:15-41`, called from `SharedEngine.cs:46` (same at the top).

**Steps:** a .NET iOS app (Mono full AOT, the normal Release build) opens `Filename=app.db;Connection=shared`. Mac Catalyst and tvOS are probably the same.

**Wrong result:** `PlatformNotSupportedException`: "not supported under Native AOT on Unix...". `IsSupported` returns `RuntimeFeature.IsDynamicCodeSupported` on every system except Windows, and that flag is false under Mono full AOT too.

**Expected:** it opens, or the docs say that it does not.

**Evidence**
- `docs/ios-aot-validation.md` records the flag as false under Mono full AOT. It also lists "shared connections" as passed (`:124`, `:309`), from commit `d774a4167`, which did not have this check.
- The current smoke scenario expects the refusal, so report and code disagree.
- `docs/AOT.md:150-152` (top `:152-154`) limits the refusal to "Unix Native AOT", although the same file says that Mono full AOT is a different runtime. The migration guide at the top does not mention it.

**Confidence:** traced, not run on iOS.

**Fix:** decide whether shared mode is allowed on Mono full AOT. If not, name that runtime in the message, in `AOT.md` and in the migration guide, and correct the iOS report.

---

## F5 (medium, gap in proof): the iOS "verified" claim does not cover the v6 code

**Where:** `docs/AOT.md:216` and the Mono section from `:222` (top `:218`, `:224`); `docs/ios-aot-validation.md:3-4`.

**Problem:** the runs were made on 2026-09-17 at `d774a4167`. File admission, the path fence and the current shared-mode code came later. `AOT.md` still says that the "complete current-commit smoke suite" is verified.

**Evidence**
- F4 is one place where the result has already changed.
- By reading: `DatabaseFileIdentity.PlatformSupported` is false on iOS, so a direct open skips native admission there. `NativeFileSync` uses `F_FULLFSYNC` only for `OSPlatform.OSX`, so iOS gets a plain `fsync`. No iOS run covers either path.
- I found no iOS or Unity job in the workflows.

**Expected:** the claim names the commit it holds for, or the runs are repeated.

**Confidence:** traced (docs and code read; no iOS run).

**Fix:** repeat the validation scripts on the final commit. Until then, state in `AOT.md` that the result is for `d774a4167` and list what changed since.

---

## F6 (medium): `Find(query, skip, limit)` and `FindOne(query)` on a generated collection change the caller's `Query`

**Where:** `LiteDB/Client/Database/GeneratedLiteCollection.cs:349-350`; `FindOne` at `:361` (same at the top).

**Steps:** a collection with 3 documents and one `Query q` object.
1. `col.Find(q)` returns 3.
2. `col.FindOne(q)`.
3. `col.Find(q)` and `col.Count(q)`.

**Wrong result:** step 3 returns 1 and 1, without an error, because `Limit = 1` stays in `q`. `Find(q, skip, limit)` leaves its values behind in the same way.

**Expected:** 3 and 3, as with the ordinary collection, which copies the query (`LiteCollection` `Find.cs:40-65`).

**Evidence:** reproduced at head and at the top, with the ordinary collection as the control.

**Confidence:** reproduced.

**Fix:** copy the query before setting `Offset` and `Limit`, with the code the ordinary collection uses.

---

## F7 (low): `EnsureIndex(expression)` on a generated collection builds a second index for the same expression

**Where:** `GeneratedLiteCollection.cs:289-294` (same at the top).

**Steps:** `EnsureIndex("idx_n", x => x.N)`, then `EnsureIndex(x => x.N)`.

**Wrong result:** the second call returns true, and `$indexes` lists both `idx_n` and `N`. This costs file space and write time.

**Expected:** false and one index, as with the ordinary collection.

**Evidence:** reproduced at head and at the top. The refusal of a unique index over a non-unique one works in both collections.

**Confidence:** reproduced.

**Fix:** use the ordinary collection's lookup for an existing index on the expression.

---

## F8 (low, docs): the README gives a wrong DLL size

**Where:** `README.md:13` (same at the top).

**Problem:** the line says "a single DLL (less than 450kb)". The number is older than this PR, but the PR rewrote the line and kept it. The built DLLs at head are 1.37 MB (netstandard2.0) and 1.53 MB (net8.0, net10.0).

**Confidence:** reproduced (measured Release builds).

**Fix:** correct the number or remove it.

---

## Already gone at the top
- A cloned mapper reused `LiteFileInfo` maps that belonged to the source mapper. The top removed `BsonMapper.Clone`. Read only, not reproduced at head.

## What I read
- The LINQ translator and evaluator, the expression compiler, generated execution in `BsonMapper`, `GeneratedLiteCollection`, file storage, the shared mutex factory, and the change in `Transaction.cs`.
- `NativeFileSync`, the stat offsets and open flags for Linux x64/arm64 and Darwin, and `LockReplacement`. I found no defect in them.
- The suppression justifications in those files. I found no false one.
- `AOT.md`, `SourceGeneratorPackage.md`, `ios-aot-validation.md`, `direct-process-host.md`, the project files, and the workflow changes.

## What I ran (Linux x64, net10.0, JIT)
- My own probe programs against 5.0.21, head and top.
- Ordinary against generated collection: apart from F6 and F7, the results were equal for Min/Max, Contains, null comparison, DeleteMany, FindById, Upsert, OrderBy/Skip/Limit, GroupBy, Select and Single.

## What I did not read
- The inside of the source generator, the AotTests project, most test changes, and the `validate-*` scripts (skimmed at most).
- The full difference between head and top. I compared only the files above.

## What I could not check
- No Native AOT or trimmed publish by me, so "no warning, same result" for published code rests on CI and on reading.
- No run on Windows, macOS, iOS, ARM or real .NET Framework.
- No repository tests.
- The contents of the `.nupkg` files; I read only the project files and workflows.
- `SharedCoordinationFilesOfflineUpgrade` on platforms without native admission.
