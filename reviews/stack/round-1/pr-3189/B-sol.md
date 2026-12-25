# PR #3189 — source and binary compatibility with 5.0.21

Summary: **2 medium findings**, both reproduced by compiling the same small consumer against NuGet 5.0.21 and the PR head. Both are inherited v6 FileStorage regressions (already in this PR's base), remain at stack top, and contradict the broad mapper compatibility promised in the new migration guide. No critical/high finding. Head: `bce0a54311c34aaa993d814577a725a2c11b23b6`; top: `67b60845d4116bdd08e2194ad10d7855cb9fad34`.

## B1. FileStorage silently skips registered primitive converters

**Severity:** medium. **Confidence:** reproduced at head; unchanged code traced at top.

**Where at head and top:** `LiteDB/Client/Storage/LiteFileInfoMapping.cs:91` and `:124` (same lines at both revisions); selected by `LiteDB/Client/Storage/LiteStorage.cs:30`.

**Steps / wrong result / expected:** Assign a new mapper to `BsonMapper.Global`, open a database, register a reversible string converter on that mapper, and upload a file with `db.FileStorage.Upload("file1", "private.txt", stream)`. 5.0.21 stores `filename="ENC(private.txt)"` and calls the inverse converter when reading it. v6 stores `filename="private.txt"` directly. Thus a converter used to encode confidential file metadata stops running after a recompile, without an error. This also applies with an explicitly supplied mapper. The v6 deserializer likewise takes `AsString` directly, so it cannot decode a filename previously stored through such a converter. Expected: preserve the selected mapper's converter on these fields, just as on the file ID and on ordinary typed collections.

**Evidence:** `B-evidence/consumer/Program.cs` (default mode) is the same source in both builds. Completed builds have zero errors; `legacy-output.txt` prints `stored filename="ENC(private.txt)"`, while `current-output.txt` prints `stored filename="private.txt"`. Both print `file filename=private.txt`; a successful round trip alone would miss this change in persisted representation. Trace: the new storage constructor selects a generated collection; the handwritten map only checks a converter for the complete `LiteFileInfo<TFileId>` and for its ID, then writes strings through its own `SerializeString` rather than `BsonMapper.Serialize`. On read it uses `AsString` rather than `BsonMapper.Deserialize`. The guard `IsConfigurationIndependent=true` deliberately permits a customized mapper and therefore does not prevent this path.

**Proposed fix:** Have the handwritten map honor registered primitive and member converters in both directions before its fast path, or select the ordinary mapper path when relevant customizations are present. Add a differential persistence test, including reading a 5.0.21 file made with such a converter.

## B2. A late FileStorage field mapping is used for writes but ignored by LINQ reads

**Severity:** medium. **Confidence:** reproduced at head; unchanged code traced at top.

**Where at head and top:** `LiteDB/Client/Storage/LiteStorage.cs:91`; `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.Mapping.cs:87`; `LiteDB/Client/Storage/LiteFileInfoMapping.cs:134` (same lines at both revisions).

**Steps / wrong result / expected:** Open a database without a mapper, obtain `var storage = db.FileStorage`, then configure `BsonMapper.Global.Entity<LiteFileInfo<string>>().Field(x => x.Filename, "n")`. Upload `private.txt`, and run `storage.Find(x => x.Filename == "private.txt").Count()`. Both versions persist `{ "n": "private.txt", ... }`. 5.0.21 returns 1; v6 returns 0. No previous query or concurrent configuration is needed. This is a concrete exception to the new claim that later Global settings reach open databases: storage uses the late mapping for serialization but its generated member metadata still resolves Filename to `filename`.

**Evidence:** The `late-field` mode of the same consumer source, compiled once against each version. `legacy-output.txt` ends in `query hits=1`; `current-output.txt` ends in `query hits=0`; each prints the raw stored document with `n`. Trace: `EnsureRegistered` creates a generated EntityMapper at storage construction. `Serialize` dynamically consults `_entities` through `ResolveFieldName`, while `Find(Expression<...>)` unconditionally uses `GetGeneratedExpression`, whose translator consults `_generatedEntities` instead. Late `Entity<T>().Field(...)` updates only the runtime entity. The generated execution configuration guard permits this internal map and does not reconcile the two.

**Proposed fix:** Resolve FileStorage LINQ members through the same current mapper metadata that serialization uses, falling back to runtime metadata when configured. Test a mapping made after FileStorage creation and also the Global shared by two already-open databases.

## Compatibility audit and checks

Reflection inventory compared **all exported types and public/protected declared members** of the installed NuGet 5.0.21 `netstandard2.0` assembly with head builds for `net8.0` and `netstandard2.0`. It includes parameter names, optional flags/defaults, constant/enum values, base types, return types and virtual/abstract flags. Raw inventories: `B-evidence/api-v5.txt`, `api-v6.txt`, `api-v6-netstd.txt`; removed/changed entries: `api-removed.txt`. No existing enum/constant values or optional defaults changed in this comparison.

The inventory confirms the documented ABI changes: Select return types, ResolveCollectionName field/property, EntityMapper and AesStream constructors, Query.Order/OrderBy, and removal of BuildAddEntityMapper. Protected LiteQueryable `_engine` and `_mapper` fields also became properties (ordinary source reads survive). Deserialize becoming virtual is not a removed binary signature. New abstract members remain on ILiteQueryable (ThenBy/ThenByDescending, GroupBy, SingleOrDefaultById, changed Select signatures) and ILiteEngine (EnsureVectorIndex); these predate this PR and are disclosed in the migration guide. ILiteDatabase has no additional member requirement, and the repaired ILiteRepository additions have bodies on net8 and are absent from netstandard2.0. These known, disclosed source/ABI changes are audit observations, not additional findings.

Read target/dependency and signing changes: netstandard2.0/net8.0/net10.0; the old net45/netstandard1.3 assets are gone. D-36 restores the v5 public key token and stabilizes the major assembly version. D-37(b)'s System.Buffers shipped-assembly reference is present. D-35/D-37 behavior, durable defaults, admission restrictions, read-only scan behavior and legacy transaction warnings are settled decisions and were not reported as defects.

Reproduction commands (all builds/runs serialized through a shared `build-0.lock` and run with `nice -n 10`):

```sh
dotnet build LiteDB/LiteDB.csproj -c Release -f net8.0 -p:TestingEnabled=true
dotnet build LiteDB/LiteDB.csproj -c Release -f netstandard2.0 -p:TestingEnabled=true
# In B-evidence:
dotnet build consumer/consumer.csproj -p:Library=~/.nuget/packages/litedb/5.0.21/lib/netstandard2.0/LiteDB.dll -o legacy-consumer
dotnet build consumer/consumer.csproj -p:Library=~/.t3/worktrees/LiteDB/t3-743cac4d-57fed7dabefe5367/LiteDB/bin/Release/net8.0/LiteDB.dll -o current-consumer
dotnet legacy-consumer/consumer.dll
dotnet legacy-consumer/consumer.dll late-field
dotnet current-consumer/consumer.dll
dotnet current-consumer/consumer.dll late-field
```

All four consumer runs completed. Compiled consumer output directories and their LiteDB DLL hashes remain under B-evidence; source-project bin/obj folders created during review were deleted. Subsequent replay should use `flock -o` per the corrected reviewer brief (the original runs preceded that correction). Library builds completed with zero errors (existing warnings retained in logs). Tests are small in-memory behavioral consumers; no crash/power-loss or general database-safety qualification is claimed. Top check: `git diff --exit-code bce0a5431 67b60845d -- LiteDB/Client/Storage/LiteFileInfoMapping.cs LiteDB/Client/Storage/LiteStorage.cs LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.Mapping.cs` is empty.

## Already gone at the top

None of the retained compatibility findings is fixed by #3210. Its transaction/disposal changes do not touch the paths above.

## Scope and limits

Read the PR diff, the decision register, compatibility/mapping/development/workflow/validation rules, public interface definitions, mapper serialization and LINQ cache/member guards, connection-string parsing/rendering, FileStorage's handwritten mapping and storage constructor, the migration/release notes, and the signing compatibility harness. Checked relevant paths at the top via git, without changing branches. Did not read other reviewers' reports. Did not exhaustively read every unchanged implementation in the repository or run all possible overload-call shapes, third-party mocking frameworks, the whole test suite, or fuzz campaigns. Windows .NET Framework binding redirects, .NET Core 2.x loading, macOS, 32-bit platforms and Native AOT execution were not checked locally. No remote writes or repository source edits.
