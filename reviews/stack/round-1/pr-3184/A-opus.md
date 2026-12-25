# PR #3184, focus A: generated mapping equals the reflection mapper (Opus)

Head `b4bd009b5`, top `bce0a5431` (+ `67b60845d`).
`LiteDB.SourceGenerator/`, `GeneratedLiteCollection.cs`, `LiteFileInfoMapping.cs` and `GeneratedScalarConverter.cs`
are identical at the head and at both top commits, so **every finding below still exists at the top, at the same
lines**. Nothing was found that is already gone at the top.

Evidence: tests in `LiteDB.AotTests` (net8.0, Debug) that run the same steps on `GetCollection<T>` ("reflection")
and `GetGeneratedCollection<T>` ("generated"). The output below is taken from those runs, shortened. Test sources:
`/tmp/litedb-proto/reviews/stack/round-1/pr-3184/A-opus-tests/ZReviewA.cs` and `ZReviewB.cs` (copy into `LiteDB.AotTests/`).

Summary: 3 high, 5 medium, 5 low.

---

## 1. HIGH: Insert or Upsert with an empty string/byte[] Id throws after it has committed, and the collection can then no longer be read
- `LiteDB/Client/Database/GeneratedLiteCollection.cs`: `Insert(T)` (setter at line 59), `Upsert(T)` (setter at line 164), `RemoveEmptyId` (line 108)
- Steps: model `{ string? Id; string Name }`. `Insert(new RString { Name = "x" })`. With the default options a null, `""` or whitespace Id becomes BSON Null.
- What happens: auto-id for a string Id is ObjectId. `RemoveEmptyId` drops `_id`, the engine stores and commits the
  document with an ObjectId, and only then does `_id.Setter` cast ObjectId to string and throw. The stored document
  cannot be read, so every later `FindAll` throws.
- Expected: as in `LiteCollection.RemoveDocId` (`Collections/Insert.cs`), refuse before writing. The reflection path also
  sets the id while the engine enumerates, so a failing setter rolls back.
- Confidence: reproduced (string). byte[] Id takes the same path (traced).
```
reflection Insert(null id): THROWS LiteException: Data type System.String is not assignable from data type LiteDB.ObjectId
reflection count after failed insert: 1        reflection FindAll: 1
generated  Insert(null id): THROWS InvalidCastException: Unable to cast ... 'LiteDB.ObjectId' to type 'System.String'.
generated  count after failed insert: 2
generated  raw: {"_id":"ok","Name":"good"} {"_id":{"$oid":"6b2d..."},"Name":"x"}
generated  FindAll: THROWS InvalidCastException
generated  Upsert(null id): THROWS InvalidCastException     generated  count after failed upsert: 3
```
- Fix: port the ObjectId/DataType check of `RemoveDocId` into `RemoveEmptyId`, and make `Insert(T)` and `Upsert(T)`
  go through `SerializeForInsert`, so that the setter runs before the commit.

## 2. HIGH: `<EntityName>Id` declared in a base class is not the id, unlike the v6 reflection mapper
- `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:127` compares only with `ContainingType.Name`. Reflection:
  `LiteDB/Client/Mapper/BsonMapper.GetEntityMapper.cs:201` tries `ReflectedType.Name + "Id"` first (#2867). The v6
  release notes (`docs/release-notes.md:723`) name this shape, `class Invoice : InvoiceBase`.
- Steps: `abstract class CustomerBase { int CustomerId; string Name }`, `[BsonSourceGenerated] sealed class Customer : CustomerBase`.
- Wrong result: no diagnostic. The generated map has no id, so CustomerId is an ordinary field, duplicates are accepted,
  `FindById` finds nothing, `Update` throws and `Upsert` always adds a document. A collection written with
  `GetCollection<Customer>` reads back with CustomerId = 0.
```
reflection raw: {"_id":5,"Age":1,"Name":"a"}
reflection FindById(5): a      Insert same again: THROWS duplicate key   Update: True   count: 1
generated  raw: {"_id":{"$oid":"..."},"CustomerId":5,"Name":"a","Age":1}
generated  FindById(5): null   Insert same again: OK   Update: THROWS Invalid BSON data type 'Null' on field '_id'.   count: 3
generated reads reflection file, CustomerId: 0       generated Find(CustomerId==5): 0
```
- `docs/AOT.md` says the ID selection "follows the reflection mapper's precedence" and then lists only `<DeclaringTypeName>Id`.
- Same cause, but reported at compile time: `Employee { EmployeeId } : Person { PersonId }` is refused with `LDBSG003` (reproduced),
  while the reflection rule picks EmployeeId (traced).
- 5.0.21 used the declaring type only, so the generated path matches 5.0.21 files and differs from what v6 `GetCollection<T>` writes.
- Confidence: reproduced.
- Fix: pass the annotated type's name into the analyzer, try `<ModelName>Id` before `<DeclaringType>Id`, correct the doc sentence, add a parity test.

## 3. HIGH: file storage ignores a registered DateTime (or string/int/long) converter, so existing files cannot be opened after the upgrade
- `LiteDB/Client/Storage/LiteFileInfoMapping.cs:95` (write) and `:128` (read). The other scalar members (`Filename`, `MimeType`, `Length`, `Chunks`)
  also bypass registered converters. Only the Id and the whole `LiteFileInfo` type honour them.
- Why it is real: 5.0.21's `LiteStorage` uses `db.GetCollection<LiteFileInfo<TFileId>>`, and 5.0.21's `Serialize` checks
  `_customSerializer` before the native types. An application that registers a DateTime converter (for example an ISO
  string, to keep UTC and full precision) therefore has `_files` documents with `uploadDate` as a string.
- Steps: `mapper.RegisterType<DateTime>(d => d.ToUniversalTime().ToString("o"), b => DateTime.Parse(...))`, write the file
  record through the reflection mapper as 5.0.21 does, then use `db.FileStorage`.
```
stored by reflection: {"_id":"a.txt",...,"uploadDate":"2026-12-24T16:46:39.5742397Z","metadata":{}}
reflection read: Utc
FileStorage.FindById: THROWS InvalidCastException: Unable to cast 'System.String' to type 'System.DateTime'.
FileStorage.FindAll: THROWS InvalidCastException
```
- `FindById` is the entry to `OpenRead` and `Download`, so the content of those files is unreachable through file storage. The chunks are intact.
  With a converter that still stores a BSON DateTime but fixes the Kind, nothing throws but the Kind is lost (traced).
- Expected: same document and value as the reflection mapper, as the class comment promises.
- Confidence: reproduced with the current reflection mapper as writer. The 5.0.21 writer was read in source, not run.
- Fix: for each scalar member, use `TrySerializeRegistered<T>` / `TryDeserializeRegistered<T>` first, as is already done for the Id.

## 4. MEDIUM: `FindOne(Query)` and `Find(Query, skip, limit)` change the caller's Query; later uses return too few documents
- `LiteDB/Client/Database/GeneratedLiteCollection.cs:349-350` (`query.Offset = skip; query.Limit = limit`), called by `FindOne(Query)` with limit 1.
- Steps: `var q = Query.All("Name"); col.FindOne(q); col.Find(q)` on 5 documents.
```
reflection Find(q) after FindOne(q): 5   Count(q): 5   Find(p) after paging: 5
generated  Find(q) after FindOne(q): 1   Count(q): 1   Find(p) after paging: 2
```
- Expected: 5. `LiteCollection.Find(Query)` copies the query for this reason ("without mutating a caller's query").
- Confidence: reproduced. Fix: share the copy code of `LiteCollection.Find(Query, ...)`.

## 5. MEDIUM: a dictionary with keys that differ only in case silently loses an entry
- `LiteDB.SourceGenerator/Emission/GeneratedMappingsEmitter.cs:96` (`result[pair.Key] = ...`). `BsonDocument` keys are
  case-insensitive. The same pattern for captured values: `BsonMapper.GeneratedExecution.cs:250` (traced).
- Steps: insert `Dictionary<string, object> { ["id"] = 1, ["ID"] = 2 }`.
```
reflection Insert: THROWS LiteException: Error serializing 'Dict.Data': Dictionary keys serialize to the same BSON field name 'ID'.
generated  raw: {"_id":1,"Data":{"id":2}}
```
- Confidence: reproduced. Fix: throw when `result.ContainsKey(pair.Key)`, as `SerializeDictionary` does.

## 6. MEDIUM: out-of-range numbers are cut to a wrong value instead of being refused
- `LiteDB.SourceGenerator/Emission/GeneratedExecutionEmitter.cs:215-221` (byte, sbyte, short, ushort, uint) and `:264`
  (enums; the uint enum just above has the same cast); also `GeneratedScalarConverter.cs:55-56` for projections and Min/Max (traced).
- Steps: the stored number is larger than the member type, for example after a member was narrowed from int to byte or short.
```
reflection Level=300 / S=70000 / U=-1 / E=300: THROWS LiteException ... too large or too small
generated  Level=300: 44    S=70000: 4464    U=-1: 4294967295    E=300: B
```
- The wrong value is written back by the next `Update`, so the stored value is lost. An enum can turn into another valid name.
- Confidence: reproduced. Fix: emit `checked((byte)...)` and the like. Keep `unchecked` only for ulong and ulong enums.

## 7. MEDIUM: an ignored `Id` changes which member becomes `_id`
- `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:75` drops ignored members before the id is chosen. The reflection
  mapper chooses the id among all members (`BuildEntityMapper` calls `GetIdMember(members)` before the ignore check).
- Steps: class `Account` with `{ [BsonIgnore] string Id; int AccountId; string Name }`.
```
reflection raw: {"_id":{"$oid":"..."},"AccountId":7,"Name":"a"}
generated  raw: {"_id":7,"Name":"a"}
```
- Effect: no diagnostic, and a collection written by one path does not match the other. Reading the ObjectId as `int AccountId` throws (traced).
- Confidence: reproduced (documents). Fix: choose the id over all members first, then drop ignored ones, or report LDBSG003 for this shape.

## 8. MEDIUM: `EnsureIndex` without a name fails for non-ASCII member names and builds a second index for an expression that is already indexed
- `LiteDB/Client/Database/GeneratedLiteCollection.cs:289-295`: the name keeps only `[a-z0-9]` and existing indexes are not looked up.
  `LiteCollection.EnsureIndex(BsonExpression)` keeps all letters and looks up existing indexes.
```
reflection EnsureIndex(名前): True    EnsureIndex(住所): True    unnamed after named, same expression: False
generated  EnsureIndex(名前): THROWS ArgumentNullException (Parameter 'name')    same for 住所
generated  unnamed after named, same expression: True      indexes: _id,ix_mail,Email
```
- Partly non-ASCII names give another index name than reflection (`Größe` becomes `Gre`), so moving to a generated collection
  adds a duplicate index to a file that already has it (traced).
- Workaround: pass a name. Confidence: reproduced. Fix: share `GenerateIndexName` and the existing-index lookup.

---

## 9. LOW: a `required` property makes the generated file fail to compile, without an LDBSG diagnostic
- `BsonModelAnalyzer.cs:42` accepts the constructor; `GeneratedExecutionEmitter.cs` emits `new T()`.
- `public required string Name { get; set; }` gives `CS9035 Required member 'R.Name' must be set` in generated code. The docs do not list `required` as unsupported.
- Reproduced. Fix: use an object initializer for required members, or report LDBSG002.

## 10. LOW: `[BsonCtor]` is silently ignored, although the docs promise an error
- `docs/AOT.md`: `[BsonCtor]` constructors are unsupported and "Unsupported annotated shapes produce an **error** diagnostic".
- A class with a parameterless constructor and a `[BsonCtor]` constructor gets no diagnostic. State set only by that constructor is
  missing after a read (`reflection Slug: abc`, `generated Slug: null`). Reproduced. Fix: report LDBSG001.

## 11. LOW: overriding only the getter of a mapped virtual property removes the field from the document without a diagnostic
- `BsonModelAnalyzer.cs:90` and `IsComputedProperty`: `override string Name { get => ... }` over a base get/set property counts as a computed projection, though it can still be assigned through the base setter.
- `reflection raw: {"_id":1,"Name":"ABC"}`, `generated raw: {"_id":1}`. Neither path reads it back, so only the stored field is lost.
- Reproduced. Fix: treat a property as computed only if no overridden declaration has a setter; otherwise report LDBSG002.

## 12. LOW: a failing `InsertBulk` leaves the earlier batches committed
- `GeneratedLiteCollection.InsertBulk` runs one engine insert per batch; `LiteCollection.InsertBulk` runs one in total.
- Five items, batchSize 2, duplicate in the last batch: `reflection count: 0`, `generated count: 4`. With the default size this needs more than 5000 items.
- Batching looks intended (a test asserts it), but I found no documentation of the difference. Reproduced. Fix: one engine call, or document it.

## 13. LOW: supported nullable shapes give compiler warnings in generated code
- With nullable enabled, `Dictionary<string, object>` gives CS8620 and `List<string?>` gives CS8619 in `LiteDbGeneratedMappings.g.cs`. A project with `TreatWarningsAsErrors` would not build and cannot fix the generated file.
- Warnings reproduced; the failed build was not run. Fix: emit `#pragma warning disable CS8619, CS8620`, or cast with `!`.

---

## Checked and equal, or different by design
- Same result on both paths: `Select` of nullable, bool, double, self and object initializer; Min and Max with nulls; GroupBy with items, Count
  and Sum; typed `UpdateMany`; `EnsureIndex(unique)` over a non-unique index (both refuse); `EnsureIndex` of an existing index on a read-only connection.
- More lenient than reflection, not reported: `Select(x => (long)x.Id)` and `Select(x => x.Id / 2)` work on the generated path and throw on the reflection path.
- Refused loudly per the analyzer or runtime guard code (read, mostly not run): init/private setters, structs, generic and nested types,
  `BsonRef`, `Include`, other collection types, nested entities, custom registered types, naming conventions, `ResolveMember`, attribute registrations.
- Documented and silent: getter-only properties are not written by the generated path but are written by reflection.

## Read
Generator (analysis, emission, models), `BsonMapper` (Serialize, Deserialize, GetEntityMapper, GeneratedExecution, Attributes, part of
Constructors), `LiteCollection` and most of its Collections parts, `GeneratedLiteCollection`, `LiteQueryable`, the LINQ translator main files,
`LiteFileInfoMapping`, most of `docs/AOT.md`, and parts of `LiteDB.AotTests`.

## Not read
The rest of the diff: Shared admission and lock files, expression compiler, CI and scripts, iOS/Unity, smoke tests, test host, fuzz,
`docs/SourceGeneratorPackage.md`, the changes in `LiteQueryable.Vector.cs`.

## Could not check
Nothing was run as Native AOT or trimmed. No file written by a real 5.0.21 process was used (finding 3). Tests ran at the head, not at the
top; the top was compared by file content.
