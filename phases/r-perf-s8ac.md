# Review: slice 8c and 8a

| Commit | Verdict | Blocking | Minor | Nit |
|---|---|---|---|---|
| 8c `0d98c0e30`, generated collections on transaction handles | **Approve** | 0 | 0 | 0 |
| 8a `0e32f30d5`, nested entities and collections | **Changes needed** | 3 | 4 | 6 |

Compared with parent `65313afa2`. Evidence: `/tmp/litedb-proto/phases/r-perf-s8ac-evidence/` (names below are relative to it).

## 8a, blocking

### B1. Ordinary code breaks: documents selected with a `BsonExpression` keep an internal marker

`LiteDB/Client/Database/LiteQueryable.cs`, `ReadGeneratedRows` (about line 392). 8a removed `row.IsProjectionValue = false` with the comment "no row
reaches the caller". `Select(BsonExpression)` (line 271) returns `ILiteQueryable<BsonDocument>` with the deserializer `document => document`, so rows do
reach the caller. No generated mapping is involved; this is an API of 5.0.21.

    var doc = db.GetCollection("c").Query().Select("Name").ToList()[0];
    BsonMapper.Global.ToObject<Row>(doc);

- Expected, and the result on the parent: `Row { Name = "bob" }`.
- Actual: `InvalidCastException: Unable to cast object of type 'System.String' to type 'Row'`.
- The same for `First()`, for typed collections and on a transaction handle. `ToDocuments()` and `Select("{Name}")` are not affected.

Reproduced with `pj/`: 4 of 6 lines fail on the slice, none on the parent (`out-projection-marker.txt`).
Fix: reset the marker when the result is a `BsonDocument`. I tried this (`f1-trial-fix.patch`): all 6 lines are right, my 100 query comparisons do not
change, `LiteDB.AotTests` (174) and 353 mapped, generated and handle tests pass. No existing test notices the defect, so one is needed.

### B2. A property hidden with `new` in a nested class: wrong value stored, an ignored value stored, or code that does not compile

`LiteDB.SourceGenerator/Analysis/NestedModelAnalyzer.cs:31-36` skips ignored members before it checks names, and `GetReadableProperties` (line 139)
does not see members that hide a property without being readable public properties. The emitted `entity.Secret` then means the hiding member.

| Nested class `D : Base`, `Base` has `public string Secret` | Runtime mapping stores | Generated code stores |
|---|---|---|
| `[BsonIgnore] public new string Secret` = "hidden" | nothing | `"Secret":"hidden"`: the value the user excluded |
| `internal new string Secret` = "internal" | the base value | `"internal"` |
| `public new string Secret` as a field = "field" | `"public"`, the base value | `"field"` |
| `[BsonIgnore] public new string Secret`, base property is `int` | works | CS0029 in generated code |
| `public new string Secret { set; }` | works | CS0154 in generated code |

Reproduced with `rt/ probes` (`out-probes.txt`). The parent refuses every nested class, so all of this is new.
Fix: refuse a class with a diagnostic when any mapped property is hidden by another member of a more derived class. Add these five shapes to the tests.
The first row also happens for an annotated root on the parent; see "Existing".

### B3. `Dictionary<string, object>` in the new nested positions silently loses a value

`LiteDB.SourceGenerator/Emission/GeneratedMappingsEmitter.cs:115` assigns `result[pair.Key]`. For `{ "a": 1, "A": 2 }` as a member of a nested entity
or as an item of a `List<Dictionary<string, object>>`:

- Expected (runtime mapping, and `docs/AOT.md`: "storing two keys that differ only in case throws"): `LiteException`.
- Actual: `{"a":2}` is stored. The value 1 is lost without an error.

`Dictionary<string, int>` is correct. Reproduced with `rt/ f5` (`out-f5.txt`); the random comparison also found it. The helper is older and does the same
for a root member on the parent, but these positions are new and the new documentation promises the opposite. I count it as blocking because data is lost
silently. Fix: the `ContainsKey` check that the typed dictionaries have; it repairs the root as well.

## 8a, minor

### M1. `float[]` is accepted but only half supported

The parent refused `float[]`. Now a stored `BsonVector` in such a member fails with `InvalidCastException: A stored Vector cannot be read as an array.`
(root and nested, both storage forms, direct and through documents); runtime mapping reads it. `Query().Select(x => x.Emb)` on a stored array fails with a
cast of `List<BsonValue>` to `Single[]`, because `GeneratedScalarConverter.cs:53` uses `AsVector`; runtime mapping works.
Reproduced: `out-probes.txt`, `out-q.txt`. Fix: read both kinds in both places, or refuse `float[]` with a diagnostic.

### M2. The depth limit misses `List<string>` and `string[]`

`GeneratedExecutionEmitter.cs`, branch for `StringList`/`StringArray` in `AppendSerializeProperty`. In the chain `V.Next(x17).Tags = ["t"]` the item is at
level 21. Runtime mapping throws `DOCUMENT_MAX_DEPTH`; generated code stores the document. `List<int>` is correct. Reproduced: `out-probes.txt`, "Tags 18"
and "Arr 18". Fix: pass the depth and check it for items, as `GeneratedCollectionEmitter` does.

### M3. `FindById` on wide, sparse nested entities allocates about five times more than the document path

`LiteDB/Engine/Query/Mapped/MappedValues.cs`, `Add` (line 71), keeps a slot for every field of every item, present or not, and grows by doubling. With a list of 1000 entities that have
60 string fields and one stored value, `FindById` allocates 4.6 MB directly and 0.9 MB through documents (20 items: 144 KB and 25 KB). A scan of many
rows reuses the slots and is fine (733 KB and 869 KB per row), and narrow entities gain (334 KB and 440 KB). Not a regression against the parent, which
refuses the shape, but the commit says such a row "costs little more than its entities". Measured with an allocated-byte count, `out-alloc.txt`.
Fix: grow the slots without copying, or use the document path when a document is mostly empty; at least state the limit.

### M4. Four rules that no test notices

I broke 18 rules (`out-mutations.txt`; `mutate.py` has the exact changes). 14 were noticed. Unnoticed by `LiteDB.AotTests`:

- A selected nested member that is null is no longer unwrapped. `Select(x => x.First)` then returns an empty object instead of null. This is the
  behaviour for which the marker of B1 was kept. The mapped and generated tests of `LiteDB.Tests` do not notice it either.
- Field names of a nested class are compared with case. `[BsonField("a")]` and `[BsonField("A")]` would then overwrite each other.
- The accessibility of a nested class is not checked.
- An ignored `Id` no longer counts when the ID of a nested class is chosen.

The code is right in all four cases; only the tests are missing.

## 8a, nits

- A getter-only member of an *annotated* class held as a nested object is stored but cannot be used in an expression: `x => x.Who.Up == "P1"` gives
  `NotSupportedException ... Member Up not found on BsonMapper`. It works for a class without the annotation.
- `[Obsolete("x", true)]` and `[Obsolete(DiagnosticId = "ZZ1")]` members give CS0619 and an unsuppressed warning in generated code instead of a
  diagnostic. Roots do this on the parent too.
- A too deep `Dictionary<string, object>` throws `InvalidOperationException`; `docs/AOT.md` promises `LiteException` with `DOCUMENT_MAX_DEPTH`.
- `_type` in other spellings that runtime mapping accepts (`"M.N,Asm"` without the space, or with a version) is refused.
- An array stored where a `Dictionary<string, object>` is declared gives a `NullReferenceException` instead of the clear message other members have.
- The work log says that output for older models is byte-identical except for the pragma and the nullable fix. A nullable ID also changed: `_id` is now
  written as null without `SerializeNullValues`. That is what runtime mapping does, and inserts with a null `string`, `ObjectId`, `Guid?` or `int?` ID
  behave as before. Only the text is wrong.

## Suspicion, not reproduced

- `RegisterGeneratedNestedMap<T>` does not check that `entity.ForType` is `T`. Generated code always passes the right one.

## Existing on the parent, not counted

- `[BsonIgnore] public new string Secret` in an annotated root stores the hidden value (`out-hidden-parent.txt`). `docs/AOT.md` promises `LDBSG003` only
  for mapped hidden members. The fix of B2 should cover roots.
- `Dictionary<string, object>` with keys that differ in case in a root member (see B3).
- `Dictionary<string, object>` needs C# 9 (CS8400 with C# 8). The language test says so; I did not find it in `docs/AOT.md`.

## Checked and found correct

**8c**
- The same operations on a generated and an ordinary typed collection of a handle, in Direct and Shared mode: results, exceptions and handle state are the
  same. Covered: duplicate key, null arguments, bad expressions, re-entry, other threads, failing sources, interleaved readers, writes during reads, use after
  commit, rollback and dispose, system collections, `Into`, `ForUpdate`, vector index (`ZReviewHandle_Tests.cs.txt`).
- `Include` and unsupported projections throw and end the handle, as every failing call does.
- The public API is additive: an optional interface and an extension method; `ILiteTransaction` is unchanged.
- All 5 rules I broke are noticed: map lookup inside the operation, vector unwrap inside the operation, no mapped fields, reader not registered with
  the handle, configuration not checked.

**8a**
- 1,500 random models (second assembly, inheritance, overrides, self references, nested collections, four mapper settings, three storage modes) compiled
  without diagnostics. 16,668 documents and 66,672 reads compared, in both directions. The only differences are string values under the key `_type` in a
  dictionary, which runtime mapping cannot read (documented decision). Every derived instance was refused when stored.
- 133,344 changed documents: direct reads and the document path always agree, and generated and runtime values are equal wherever both can read.
- 700 rounds of 1 to 4 damaged bytes: 95,934 readable and equal, 280,882 refused with the same exception, 104 with the same type and code but another text.
- Over 100 LINQ, index, order, group and update comparisons. The differences are the refusals documented by the author, M1, the first nit, and
  `Select(x => x.Home.Id)` with a null `Home` (runtime mapping fails, generated gives 0).
- Nested and root form: member order, ID rule (also ignored, inherited and renamed IDs), getter-only members, captured objects.
- Two assemblies that both hold a type of a third one, registered in either order.
- C# 8, 9 and 12, nullable on and off, with and without a namespace, internal constructor: no warning. Keyword names and names that differ only in case.
- Incremental runs: an unrelated edit and an edit of a method body are cached; a changed nested type is noticed.
- Generated output for 400 random models of shapes the parent accepts differs only as described above.
- The author's `LiteDB.AotTests` (174) and 353 tests of `LiteDB.Tests` (mapped, generated reads, generated handles) pass on net8.0.

## Not checked

- net10.0, .NET Framework, 32 bits, Windows, macOS, Native AOT and trimming.
- The whole test suite, the repository guards and the fuzz targets. I rely on the author's results.
- User code that queries the database from a nested setter or `GetHashCode` during a read: I only read the author's tests.
- Timing. No benchmarks were run.
- Anything after `0e32f30d5`.

---

# Check of the fixes

Checked: 8a `b15b548a8` (parent 8c `7a5816802`), against the reviewed `0e32f30d5`. Evidence: `r-perf-s8ac-evidence/fixes/`.

**Verdict: approve.** 0 blocking, 1 minor (new), 2 nits. All three blocking and all four minor findings are fixed.

## New finding

### N1, minor. An annotated class over a base class of a package can no longer be used, and neither way out in the message is open to the user

`LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs`, branch `IsComputedProperty`, and `MemberUseAnalyzer.GetHiddenAccessorError`.

    [BsonSourceGenerated] public sealed class C : CommunityToolkit.Mvvm.ComponentModel.ObservableValidator { public int Id { get; set; } public string Name { get; set; } }

- Parent `7a5816802`: accepted, stores `{"_id":1,"Name":"n"}` and reads it back. `HasErrors` is a computed property and is left out, as documented for annotated classes.
- Now: `LDBSG002 ... property 'HasErrors' is declared without a visible setter in another assembly ...; mark it with BsonIgnore or give it a public setter`.
- The user can do neither in a package. `[BsonIgnore] public new bool HasErrors` in the own class does not help. If the property is virtual, an ignored override does.

Reproduced with the real package 8.4.0 (`mvvm.txt`) and with small models (`third.txt`, `third-parent.txt`). Nothing is lost silently and the generator was never released, so it does not block.

Fix: ask the metadata when it has the answer. `INamedTypeSymbol.ContainingModule.GetMetadata()` gives a `MetadataReader`, and there `PropertyDefinition.GetAccessors()` lists private setters too.
I tried it (`meta.txt`): for an implementation assembly, which is what packages normally provide, it tells a computed property from a private setter. Only an assembly with `ReferenceAssemblyAttribute` leaves the question open,
and there the error should stay. Otherwise, say in `docs/AOT.md` that such base classes are not supported.

## Nits

- The message for a base class of an annotated type names the property but not the class that declares it: "property 'HasErrors' is declared without ...". The message for hidden members does name it.
- In an entity that contains itself, a computed member of an item inside a lambda is not found: `x => x.Kids.Any(k => k.Up == "K1")` gives `NotSupportedException ... Member Up not found`, while `x.Next.Up` and
  `x.Kids[0].Up` now work. The same for `g => g.Key.Up` after `GroupBy(x => x.Next)`. `IsHeld` cannot tell such a parameter from the root. Clear exception, no wrong result. One line in the docs is enough.

## 1. B1, projection marker

- The marker stays on the documents, but only a typed query looks at it, for the time of one conversion. This also repairs what was wrong before slice 8.
- `ways/`: 26 ways out (lists, readers, SQL, sort, group, `Into`, index scans, transaction handles, vector scores, system collections) with 18 selected expressions, in memory, compact, with a read transform, in a file and in Shared mode. Every
  document was mapped to four types and compared with a plain copy: **61,900 comparisons, 0 different.** Parent: 5,520 different (readers, handles, scores). Reviewed version: 29,200.
- Typed queries still get the value, also a null nested object, with ordinary and generated mapping, in projections, group keys and vector scores. The results are the same as on the parent.

## 2. B2, hidden members

- All five shapes are refused, nested and as a root, and the message names both classes.
- `rt/ hide`: 2,976 combinations of accessibility, kind of member, type, attributes, inheritance and one or two assemblies. 1,848 are accepted and compared with runtime mapping, stored and read. **12 differ, all of them the case that `docs/AOT.md` names as
  not detectable** (an internal property of the same type in another assembly). None fails to compile.
- False refusals: of the combinations that the parent accepts and maps like runtime mapping, 2 are refused now. Both have a computed property in another assembly (N1).
- Ways out: `[BsonIgnore]` on the property of the base class works, also in a library. Overriding a virtual property works.

## 3. B3 and M1 to M4

- **B3:** fixed for members, items and roots, and for captured dictionaries. The exception is the one of runtime mapping.
- **M1:** arrays and vectors are read, in the root and nested, both storage forms, directly and through documents, and with `Select`.
- **M2:** lists, arrays and dynamic dictionaries end at the same level as runtime mapping, with `LiteException`.
- **M3:** 60 fields, one stored, 1000 items: `FindById` 1.16 MB (before 4.60, documents 0.90); a scan 560 KB per row (before 733, documents 869). 20 items: 36 KB (before 144, documents 24). Narrow entities need less than before as well: 226 KB instead of 334 KB. (`alloc.txt`)
- **M4:** the rules for case, accessibility, the ignored ID and the selected null value are now noticed when broken. I broke 12 rules in all (`mut.txt`); 11 are noticed. The twelfth, the null check in `ReadSingleArray`, changes nothing, because `AsDouble` of null is 0.
- Earlier nits: getter-only members of annotated classes in expressions, obsolete members, the exception for an array where a dictionary is declared and the depth exception are fixed; the `_type` spellings are documented.

## 4. Random comparisons, fresh seeds

- 1,200 models (seeds 200000 to 203299): 1,180 run, 20 refused because of a property without a visible setter in the library. As the author did, I put `[BsonIgnore]` on getter-only properties of the library classes. 13,155 documents and 52,620 reads: the only
  differences are the known string under `_type` in a dictionary, which runtime mapping cannot read.
- 105,240 changed documents: direct and document path always agree; values are equal wherever both mappers read.
- 1,800 rounds of damaged bytes in two runs, 0 failures. The second run (seeds from 700000): 122,257 readable and equal, 361,520 refused alike, 123 refused with the same type and code but another text.

## 5. The other slices

- **Slice 5, cached translations:** `ca/` runs each query shape three times with different captured nested values on one mapper, and compares with a new mapper and with runtime mapping, both storage forms, enums as text and as numbers. 1,378 comparisons;
  the cache never changed a result or an exception. This includes captured null, derived, too deep and refused values. Settings changed between queries take effect. 4,000 parallel queries on one shape gave no wrong result.
- **Slice 10, late compilation:** the 114 LINQ, index, order, group and update comparisons were repeated on the merged code: 107 equal, 7 different, all documented refusals or the known `Select(x => x.Home.Id)` with a null `Home`.
- **8c on the new base:** my handle comparison gives the same results as in the first review.
- `LiteDB.AotTests` (218) and 414 selected tests of `LiteDB.Tests` pass on net8.0.

## Not checked

The constructor part (`d233172be`), net10.0, .NET Framework, 32 bits, Windows, macOS, Native AOT and trimming, the whole test suite, the repository guards and the fuzz targets. The allocation numbers are byte counts of my own program on net8.0; no benchmarks were run.

---

# Check of 224406b78

Scope: base classes from packages in `git diff 9cb773d7e 224406b78`. The check for members of other source generators (`LDBSG004`) and the constructor part (`23518341c`) are left out.
Evidence and programs: `r-perf-s8ac-evidence/round3/`.

**Verdict: approve.** 0 blocking, 1 minor, 3 nits. The minor finding of the last round (N1) and its nit about the message are fixed.

## Minor

### N2. An editor reports an error that the build does not have

For a reference to a project, the generator always answers as for a reference assembly. The build often gets the complete assembly instead, and then the two disagree:

| Library with `public bool H => N != null;`, annotated class derived from it | `dotnet build` | Roslyn workspace, as in an editor |
|---|---|---|
| `net8.0`, defaults | `LDBSG002` | `LDBSG002` |
| `net8.0`, `ProduceReferenceAssembly=false` (the way out in the docs) | **no error** | **`LDBSG002`** |
| `netstandard2.0`, defaults | **no error** | **`LDBSG002`** |

So who follows the docs keeps an error in the editor, and the mapping of that class is missing there. `dotnet format analyzers --verify-no-changes`, which loads projects the same way, reports the error too, also on a build server.
Before this change both refused, so this is new. Reproduced with real projects (`editor.txt`, `projects/`), with the workspace of `dotnet format`; I did not start an IDE.

The message is not true there either: the compiler shows the private members of a project, so it does know that there is no other setter.
Two ways to fix it:

- Use the project's own symbols when the reference is a project: no setter means computed. Then the editor accepts what the build refuses with a reference assembly. That error is real and comes with a way out.
- Or keep it and correct the docs: "an editor shows the same result" and the sentence about `ProduceReferenceAssembly` need the exception. Only .NET 5 and later libraries get a reference assembly by default, not `netstandard2.0`.

## Nits

- **Reference assembly without its attribute.** A `ref` folder made by hand does not always have `ReferenceAssemblyAttribute`; `Microsoft.Data.SqlClient` is a real example (all versions here). The generator then takes the missing private setter for a computed property,
  accepts the class and does not read the value back (`noattr.txt`; refused before). The local package cache has 1,293 such assemblies. For 239 I could compare with the `lib` folder of the package: only `Microsoft.Data.SqlClient` loses accessors, in classes nobody would store. The framework's own have the attribute, except those that
  only forward types. One sentence in the docs is enough.
- **Hidden members in a package.** The message says "mark it with BsonIgnore or rename one of the two". The user of a package can do neither; the ending of the other message (`GetCollection<T>`) would help. The one for a `protected` setter still does not name the class.
- **Editor and hiding properties.** With a default `net8.0` project, the editor reports an `internal` hiding property and the build does not (`editor.txt`). That is the documented limit, but "an editor shows the same result" is not true in this case either.

## Existed before

- An annotated class is refused if a base class from a package has a `protected`, static or indexed property without `[BsonIgnore]`. Runtime mapping leaves those out, and the user of a package has no way out. The same rule is in the parent. Nested classes accept them.

## 1. Generated against runtime mapping

- **39 kinds of base class** (`r3.txt`), each as an annotated class and as a nested one, against the complete and the reference assembly: computed properties, also with an attribute, as the ID and with an unsupported type; every accessibility of the setter; `override` and
  `abstract` over two packages; generic base classes; fields; attributes on private members; explicit interface members; `InternalsVisibleTo`.
- **3,264 combinations** (`r3d.txt`) of accessibility, form, attribute, place and one or two packages, with and without `InternalsVisibleTo`.
- **A hiding property of 39 types**, three accessibilities (in `r3.txt`), because the helper compares types by name: `decimal?`, nested enums, generic collections, types of a third assembly. No type is missed. The two lines marked different there come from a value that my program put into a dynamic dictionary.
- **The earlier `hide` matrix**: 1,842 accepted, 0 different, 0 not compiling. Last time 12 differed; they are refused now.
- **1,000 random models** with fresh seeds, getter-only properties of library classes now without `[BsonIgnore]`: none refused, 11,100 documents and 44,400 reads. The only difference is the known string under `_type`.

**No unexpected difference in stored or loaded data.** One is by design: an annotated class does not store a computed property and runtime mapping does, for own and package base classes alike. The docs say so. Generic base classes are refused, as before.
The real `ObservableValidator` and `ObservableObject` of CommunityToolkit.Mvvm 8.4.0 work.

## 2. The way real projects reference packages

| Reference | Result |
|---|---|
| Package with `lib` only | complete assembly, exact answer |
| Package with a `ref` folder, two target frameworks | property without a visible setter refused; hiding property not reported, as documented |
| Project, `net8.0` | the same |
| Project, `netstandard2.0`, or `ProduceReferenceAssembly=false` | exact answer in the build; see N2 for the editor |
| `InternalsVisibleTo` | right: an internal setter is refused, internal hiding members are found |

If the metadata has no answer, the user gets a normal `LDBSG002` with the class, the property, the assembly and the ways out. No exception of the generator or analyzer in any run. The message does not mention `ProduceReferenceAssembly`; the docs do.

## 3. Build and editor time (by reading, no measurement)

I expect nothing noticeable.

- Only assemblies that hold a base class or a nested class of a model are imported, and only when a property lacks an accessor or is inherited. The number of other references does not matter for that.
- The import uses metadata that the compiler has already loaded, and reads types when they are asked for. The result is kept per reference, so an editor imports once until the reference changes. The table does not keep a reference alive.
- `GetMetadataReference` searches the list of references for each inherited property and level. With 200 references and a few thousand such properties that is some hundred thousand comparisons of references, per analysis.

## 4. Tests

- `GeneratedMemberUseTests`: 42 pass (net8.0).
- I broke nine rules one at a time (`mutate.txt`): seven fail tests, two stop the build of the test project because its models are refused. None goes unnoticed.

## Not checked

An IDE, Visual Basic or obfuscated libraries, net10.0 test runs, .NET Framework, Windows, macOS, Native AOT and the whole test suite. No benchmarks.

---

# Check of 9e938ed3d

Scope: `9e938ed3d` (parent `c891c61d5`), the smaller state of a direct read. Evidence and programs: `r-perf-s8ac-evidence/round4/`.

**Verdict: approve.** No blocking, minor or nit finding. One optional suggestion at the end.

## 1. The position of the next item

**Nothing is packed.** The position is a complete `int` in bytes 8 to 11 of the 16 value bytes. An array uses bytes 0 to 7 (first item and count), a nested entity 0 to 3. So there are no neighbouring bits to overflow into.

- **Largest value:** a document has at most 16,683,050 bytes and an item takes at least one, so positions stay below 2^24. Fields of nested entities have numbers from 2^30, and their addition is `checked`, as before.
- **No damaged number gets there.** The position is the place in the list that the decoder just added, never a number from the file. All reads go through that list with a bounds check; nothing points into a page.
- **"The next one follows directly"** holds for every other item: numbers, texts and null add nothing to the list, and a document without a description becomes one complete object. A position is written only after the previous item is finished, so its kind is final.

Checked:

- `big.txt`: 8 shapes in both storage forms, close to the most items that my program could insert (1.6 million null items, 1.1 million empty arrays, 1.2 million empty entities, mixtures of containers, null and numbers, arrays of arrays of entities). Direct and runtime reads are equal.
- `damage-big.txt`: 1,400 reads of a document with 6,000 items, mostly with 1 to 3 changed bytes, as BSON and compact with a schema: 431 readable and equal, 969 refused alike.
- `damage.txt`: my earlier damage test, fresh seeds, **Debug** build: 123,459 readable and equal, 360,732 refused alike, 129 refused with the same code and another text (known). The new assertion in `Edit` never failed.

## 2. The shared value

No path writes to it. It is `static readonly`, reading returns `ref readonly`, so the compiler refuses a write, and there is no `Unsafe` in these files. The decoders write through `Edit`, which returns places in the own list only.
A kept reference shows an empty value forever. It never leaves the engine and the reader: the public methods of `GeneratedDocumentReader` return values and positions.
I read its content by reflection after the damage tests and after 12,000 reads on up to six threads with missing nested fields: unchanged, all results right.

## 3. The earlier comparisons on this head

| Program | Result |
|---|---|
| Fixed shapes (`probes`, `f5`, `lang`, `nullid`, `ignid`, `orders`) | output identical to the last review |
| Queries (`q`), cached translations (`ca`), marker (`pj`), ways out (`ways`, 61,900 comparisons) | output identical to the last review |
| 250 random models with 22,224 changed documents, same seeds on parent and head | output identical |
| 1,000 random models, fresh seeds: 11,100 documents, 44,400 reads, 88,800 changed documents | only the known differences |

The known differences are the string under `_type`, and changed documents that hold another kind of value than the class declares: runtime mapping converts some of them, generated code refuses. In two of those the refusal is a `NullReferenceException` (a stored non-array value for a `List<string>`). The parent does the same.

## 4. The limits

Rules broken one at a time, x64 (`mutate.txt`); the unchanged commit passes:

| Change | Result |
|---|---|
| Direct reads switched off | `Nested_entities...` and `Find_by_id...` fail in both forms (among 44 tests) |
| A document built for each nested entity as well | `Nested_entities...` fails in 3 of 4 cases (762 of 1346 bytes, limit 673) |
| One slot more per query | `State_of...` fails (336 bytes instead of 304) |
| Next item always follows directly / containers not linked / scalars linked too / arrays not counted as containers | all noticed |

The case that still passes is BSON without lines: 762 of 1554 bytes, limit 777. The other three catch it.

**32 bits, calculated:**

| | x64 | x86 |
|---|---|---|
| Slot | 8 + 16 + 2, rounded to 32 (measured) | 4 + 16 + 2, rounded to 24 |
| State without its slots | 56 + 24 = 80 (measured), limit 104 | 32 + 12 = 44, limit 52 |
| The same with one slot more | 112, fails | 68, fails |
| `Next` back in the slot | still 32, **not noticed** | 28, fails |
| Nested test without lines, compact | 442, limit 673 | about 280, limit 416 |
| The same with a document for the address | 762, fails | at least 280 + 184 = 464, fails |
| The same with whole documents | 1346, fails | 832, fails |

So the limits hold on x86, and each kind of regression fails on at least one of the two. A field of 4 bytes in the slot costs nothing on x64 and only x86 can notice it. The x86 values for the nested test (832 and 280) come from the author's CI results.

## Optional

- `Edit` trusts that a nested field has its place. If a later change breaks that, a Release build writes into slot 0, the first field of the root (usually the ID), without an error; only Debug asserts. No path does it today. Leaving entry 0 of the value list unused would cost a slot, so a test run in Debug, as you did, is a fair answer.

## Not checked

x86 (no run possible here), net10.0, .NET Framework, Native AOT, the whole test suite, no benchmarks. Full CI 51535625897 was still queued when I looked, without a result of an x86 job. Its one failed job then, "Released databases (macos-latest, ICU)", got HTTP 429 from a download, which has nothing to do with this commit.
