# Slice 8: generator coverage

Work log of the implementation sub-agent. Branch `v6/wip-perf-s8`, base `65313afa2`. Decisions here are the sub-agent's, not the owner's.

8a and 8b have been rewritten after their reviews. The reviewed commits were `0e32f30d5` and `254eab821`, the fixed ones
`57089e61c` and `84cd21c00` on the old base. On the integrated head they are the commits named in "On the integrated head". The sections "8a" and "8b" describe the reviewed commits; where the reviews changed something, the section "After the reviews" at the end is right.

## 8c: generated collections on transaction handles (`0d98c0e30`)

**New public API:** `ILiteGeneratedCollectionProvider` with `GetGeneratedCollection<T>(string, BsonAutoId)`, and the extension
`ILiteTransaction.GetGeneratedCollection<T>(string, BsonAutoId)`. `ILiteTransaction` itself is unchanged.

- LiteDB's own handles implement the interface. Another implementation gets `NotSupportedException` that names its type.
- The collection is built by the same factory as `LiteDatabase.GetGeneratedCollection` and wrapped in the same `TransactionCollection<T>` as
  `GetCollection<T>`, so lock, lifetime, abort and thread rules are the existing ones.
- A refusal for a missing map or an unsupported mapper setting happens before the operation starts, so the handle stays usable.
- Queries read directly (slice 6), in Direct and Shared mode. The dispatch point `UnboundEngine.Query` was extended for that.
- Extra finding, fixed because the wrapper made it reachable: vector extensions on a wrapped collection cast to `LiteCollection<T>` inside
  the operation, so a wrong call aborted the handle. They now unwrap first and throw `ArgumentException`.

Tests: `TransactionHandleGenerated_Tests` (14), two allocation rows, `SourceGeneratedMappingTransactionTests` (3), a published step in the
parity script, the `transaction-handle` fuzz target. Deliberate breaks: without the direct path 6 tests fail; with the old vector cast, or
with the map refusal inside the operation, the misuse test fails.

Files outside the slice's own: `LiteCollectionVectorExtensions.cs` (`Unwrap` is internal now), `.github/safety/markers.json` (two smoke markers).

## Runtime mapping against refused shapes (before 8a)

Measured with a small program against `65313afa2` (default `BsonMapper`), plus reading `BsonMapper.Serialize/Deserialize/Constructors`.

| Shape, refused today | What runtime mapping does | Decision |
|---|---|---|
| Nested class, exact type | Fields in reflection order: the class's own properties, then the base's. Null members omitted, `_id` always written. Unannotated getter-only properties are stored and not read back. The id rule applies to nested types too | **Support.** Same order, same id rule, getter-only properties stored as well |
| Nested class, more derived instance | Stores `_type` first, plus the derived members; reads the derived type back | Writing: **exception** naming both types. Reading: `_type` that names the declared type is accepted, any other is an **exception** |
| Member declared as interface, abstract class or `object` | Always stores `_type` | Refuse (diagnostic) |
| Self-containing type | Works. Every document, array, dictionary and scalar counts as a level, the 21st fails with `DOCUMENT_MAX_DEPTH`; also for reference cycles. Reading has no limit of its own | **Support** with the same limit and error code. A container on level 20 must be empty |
| `T[]`, `List<T>` of supported scalars | Array; null items stored as null; string options apply to items; byte enum arrays are arrays | **Support** |
| `IList<T>`, `ICollection<T>`, `IEnumerable<T>`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>` | Enumerates any instance; reads a `List<T>` | **Support** |
| `HashSet<T>`, `ISet<T>` | Reads a `HashSet<T>` with the default comparer | **Support** (same code as a list) |
| Null stored for an item of a value type | `List<T>` fails (`ArgumentNullException`); `T[]` and `HashSet<T>` hold the default value | Same three results |
| Null, missing, empty collection | Null: omitted, or null with `SerializeNullValues`. Empty: empty. Missing: the member keeps its initial value | Same |
| `sbyte[]`; interfaces of `byte`, `sbyte`, `char` | Binary or string, depending on the instance | Refuse; `List<byte>` and so on work |
| `Dictionary<string, V>`, `IDictionary<string, V>` | Document. Keys that differ only in case fail. Read as `Dictionary<string, V>`, `_id` first. Null for a value type fails | **Support**, same results |
| Dictionary with a string under the key `_type` | Written, but reading fails (taken for a type name) | Read as data |
| Dictionary with other keys | Keys through `TypeDescriptor` | Refuse: the conversion is not trim safe |
| `IReadOnlyDictionary`, `IReadOnlySet`, `Queue`, `T[,]` | Written, but cannot be read back | Refuse |
| `SortedDictionary`, `Collection<T>`, `ObservableCollection<T>`, own collections | Work through `Add` | Refuse (not in the brief) |
| Structs | Work; `P?` stores a needless `_type` | Refuse (not in the brief) |
| `TimeSpan`, `Uri`, `Regex` | Work through built-in converters | Refuse (not in the brief) |
| `BsonRef`, also in a nested type | Reference document | Refuse, as today |
| Init-only properties, constructors | A `[BsonCtor]` constructor, else the public parameterless one, else the first public one whose parameters all match a member by type and name; then an internal parameterless one. Remaining members are set by setter | 8b. In 8a a nested type needs the parameterless constructor to be the one runtime mapping chooses |

Existing differences that stay, because roots have them today: a root stores base properties first and leaves out unannotated getter-only
properties; scalars are converted by the `BsonValue` properties (`AsInt32` and so on) where runtime mapping would fail with a cast error;
null stored for a member of a value type leaves the initial value.

## 8a: nested entities and collections (`0e32f30d5`)

**Supported now:** any concrete, non-generic class as a member, an item or a dictionary value (not annotated, found by the generator, also from
another assembly, inside another class, or containing itself); `T[]`, `List<T>`, `HashSet<T>` and the interfaces they are read into;
`Dictionary<string, T>` and `IDictionary<string, T>`; nested in each other to any depth.

**Refused with a diagnostic that names the member and the reason:** see the table above. 41 refused shapes are tests.

**New public API, all for generated code only (5 members):**

- `GeneratedEntityMap<T>(serialize, deserialize, string[][] entities, int[][] nested, read)`
- `GeneratedDocumentReader.ReadDocument(int)`, `ReadItems(int, out int)`, `NextItem(int)`
- `BsonMapper.RegisterGeneratedNestedMap<T>(EntityMapper, GeneratedEntityMap<T>)`: lets expressions use nested members and select a nested
  sealed entity. It does not make a generated collection available. The first registration of a type stays, so several assemblies can
  hold the same type.

**How it works.** The reader keeps one list of slots. The fields of a nested entity and the items of an array are appended to it and
have positions like the root's fields, so every `Read...` method works on them unchanged. A document in a described field is read into slots at any
array depth. Dictionaries go through `BsonDocument`, because their keys are not known in advance.

### Decisions (mine)

1. Nested types need no attribute. The brief does not name one, and a missing attribute on a type of another assembly could not be fixed.
2. A nested class follows runtime mapping in the two points where annotated roots differ today: derived members first, and
   getter-only properties are stored. Roots keep their form (condition 4). An annotated type has both forms; if its ID would differ
   between them, it is refused as a nested type.
3. A more derived instance is refused when it is stored, a foreign `_type` when it is read (`NotSupportedException`, both types named).
   Storing `_type` would need the type back by name, which is not trim safe.
4. An item null for a value type fails in a `List<T>` as in runtime mapping, but with `InvalidCastException` and a message instead of
   `LiteException` around `ArgumentNullException`.
5. A string under the key `_type` in a typed dictionary is read as data. Runtime mapping writes it and then cannot read it.
6. Not in the brief and left refused: structs, `TimeSpan`, `Uri`, other keys than `string`, other collection classes, composite IDs.

### Existing defect fixed on the way

`List<string?>` and `Dictionary<string, object>` members (without `?`) gave CS8619 and CS8620 in generated code when nullable was on. The generated output
of all models that existed before is otherwise byte-identical, except for a pragma that silences obsolete members, a nullable ID (written as null also without `SerializeNullValues`, as by
runtime mapping), and the helper for `Dictionary<string, object>` (since the review it refuses keys that are the same field name).

### Tests

| What | Result |
|---|---|
| Solution, all targets | 0 errors, the same 307 distinct warnings as the parent |
| `LiteDB.AotTests` | 174 passed (107 before 8a) |
| `LiteDB.Tests`, net8.0 and net10.0 each | mapped reads 208, compact 458, mapper 288, query 1170, BSON 474, transaction 550, allocation 218, handle processes 42: all passed |
| `LiteDB.Fuzz.Tests` | 146 passed |
| Fuzz `mapper`, `transaction-handle`, seeds 2947, 51, 8 | passed; the new members are drawn after the recorded ones, from the derived random |
| Native AOT, net8.0 and net10.0 | 437 of 538 selected tests passed; the other 101 only report that Shared mode is refused on Unix |
| Feature-parity script, net8.0 and net10.0 | passed, no IL warning, same transcript in all four builds |
| Guards against the parent | passed |

New: `NestedMappingTests` (both directions, both storage forms, four mapper settings, field order as text), `NestedMappingRulesTests`, `NestedMappingQueryTests`,
`NestedCompatibilityVectorTests` (fixed documents), 41 refused shapes, incrementality with a nested type in another file, two assemblies that hold
the same nested type of a third, C# 8 to 12, `MappedNestedDecoder_Tests` (every block split, damage at every byte, every truncation, 256 levels), `GeneratedNestedRead_Tests`.

Allocated bytes per row, 64 bits: without lines 1348 through documents and 445 directly; with 10 lines 6581 and 1418 (compact). With emitted code and 5 lines 6316 and 1621.

**Rules removed one at a time** (`perf-s8-evidence/8a-rules-broken.txt`): 12 rules, each is noticed by at least one test. Removing the reset for a repeated BSON
name was noticed only at the root at first; the nested test has been extended (run 8 was repeated and fails now).

Evidence: `perf-s8-evidence/`.

Tests changed: `GeneratorDiagnosticTests` used `int[]` as its unsupported type in two tests. It is supported now, so they use `int[,]`; no
assertion changed. Ledger entry `perf-s8a-unsupported-property-example`; the check notes that it needs none.

### Files outside the generator and the slice's own

`LiteQueryable*.cs` (a projection or group key that is a nested entity), `BsonMapper.Clone.cs`, `BsonMapper.GeneratedExecution.cs` (constants),
the slice 6 files in `Engine/Query/Mapped/`, `markers.json` (4 markers), `coverage-ledger.json`, `LiteDB.AotTests.csproj` (links `ThreadAllocation.cs`).

## 8b: constructors, init-only and required properties, records (`254eab821`)

**Supported now**, for annotated types and for types they hold: positional and other records, immutable classes, `[BsonCtor]`, init-only properties,
`required` members, private, protected and internal setters, non-public parameterless constructors.

**New public API:** none.

### The five points

**1. Which constructor.** Measured on 45 small types (`perf-s8-evidence/8b-runtime-constructors.txt`), then read in `BsonMapper.GetTypeCtor`:

1. the first public constructor with parameters that has `[BsonCtor]` and matches; 2. the public parameterless one; 3. the first public one that matches, in
declaration order; 4. a parameterless one that is not public. "Matches" means that each parameter has a mapped member of exactly its type with its name, or else
with its name as BSON field name, ignoring case. The generator (`ConstructorAnalyzer`) applies the same rule to the same members in the same order.

| Case | Runtime mapping | Generated |
|---|---|---|
| Copy constructor of a record made by the compiler | not public, never used | same |
| Public copy constructor written by the user | used only if a member has the type and the name of the parameter | same |
| Primary constructor beside an explicit one | the primary one is declared first and is used, unless a public parameterless or a marked one exists | same |
| Marked, but no match or not public | passed over without a message | same |
| `[BsonCtor]` on a parameterless constructor | no effect | same |
| `int?` for `int`, `in`/`ref`, ignored or private members, fields | no match | same |
| `string?`/`string`, `dynamic`/`object`, `params` | the same type, matches | same |
| Two parameters that match one member | both get the value | **refused** |
| None left | `LiteException` when reading | **refused** |
| Type of another assembly that needs a non-public constructor | used | **refused**: the compiler does not show it |
| `BsonMapper` subclass that overrides `GetTypeCtor` | asked | not asked, as for every other overridden mapping method today |

The test holder `ConstructorChoices` has 26 types, one for each rule. Every one records which constructor ran, and is read with every field missing in turn by both
mappers. A second test compiles types into another assembly and compares the generated text with that for the same types in one assembly.

**2. Missing and null fields of a parameter.**

| | Value type | Reference or nullable type |
|---|---|---|
| Missing | default of the type | null |
| Missing, parameter has a default value | default of the type; the parameter's value is **not** used, as in runtime mapping | null |
| Null stored | runtime: `NullReferenceException` if the member has a setter, else default. Generated: like a missing field | null, and the setter runs unless the member already is null |

The one difference is the existing rule for null in a value type (see the note under the first table). It is lenient, loses nothing and is tested as a difference.

**3. Set by the constructor and again by a setter.** As in runtime mapping, after the constructor the members run in order. A member that was an argument and
whose field is stored is set again only if its getter does not return an equal value; a getter that throws counts as not equal. A missing field never causes a setter
call. A member without a setter is left as the constructor made it. `LoggedRecord` compares the log of the constructor and of all setters between both mappers.

**4. `required` and init-only without `[SetsRequiredMembers]`.** An object initializer cannot be used: it has to set every required member, so it would replace the initial
value where the field is missing. The generated code calls the constructor and these setters through `UnsafeAccessor` methods. They compile in every C# version from 8, need no unsafe
context, and trimming and Native AOT understand them. A missing field therefore keeps the initial value, also for a required member. If the constructor has
`[SetsRequiredMembers]`, it is called directly. `UnsafeAccessor` needs .NET 8, so for an older target the members get a diagnostic (LDBSG002) that says so; what needs no accessor, such
as an immutable class with a public constructor, works there too.

**5. Models of 8a.** The generated code of every model in the test, smoke, fuzz and benchmark projects is byte-identical to `0e32f30d5`.

**Exceptions** of a constructor reach the caller as the same object, on the direct and on the document path, called directly or through an accessor. The test throws a
`LiteException` with `INVALID_DATAFILE_STATE`, which would close the database if it were thrown inside the engine; the database stays usable. A constructor can
also read and write the collection whose query is creating its entity.

### Decisions (mine)

1. An annotated type keeps its two known differences from runtime mapping (base members first, computed getter-only properties left out) in the new shapes as well, so that a type
   does not change its documents when it gets a constructor. A computed property is stored if the chosen constructor takes it; otherwise the entity could not be read back.
2. A type that was accepted before and whose runtime constructor would add a computed property to its documents keeps `new T()`: condition 4 wins over condition 1. In all other cases
   an accepted type changes to the runtime constructor (a matching `[BsonCtor]`, or a public matching constructor beside an internal parameterless one). Its documents stay
   the same; what the entity holds can change, to what runtime mapping gives.
3. **Tightened after 8a:** a nested type of another assembly is refused if it has a mapped property without a visible setter. The compiler does not show
   private setters of references, so 8a stored such a property and silently did not read it back, where runtime mapping calls the private setter. `[BsonIgnore]` or a
   visible setter removes the refusal. If you prefer this change in the 8a commit, it moves with the review fixes. For a base class of an annotated type the same property has always been left
   out without a message; refusing it would be a new error, so it stays and is documented.
4. An empty ID that is getter-only gives the runtime mapper's `LiteException` (`PROPERTY_READ_WRITE`) in `GeneratedLiteCollection`. Without the check it would be a null reference after the insert.
5. The message for a property that cannot be filled no longer says "public non-init getter and setter", because that is not the rule any more.

### Tests

| What | Result |
|---|---|
| Solution, all targets | 0 errors, the same 307 distinct warnings as the parent |
| `LiteDB.AotTests` | 201 passed (174 after 8a) |
| `LiteDB.Tests`, net8.0 and net10.0 each | mapped reads 208, compact 458, mapper 288, query 1170, BSON 474, transaction 550, allocation 218, handle processes 42: all passed |
| `LiteDB.Fuzz.Tests` | 146 passed |
| Fuzz `mapper`, `transaction-handle`, seeds 2947, 51, 8 | passed |
| Native AOT, net8.0 and net10.0 | 437 of 538 selected tests passed; the other 101 only report that Shared mode is refused on Unix |
| Feature-parity script, net8.0 and net10.0 | passed, no IL warning, same transcript in all four builds |
| Guards against the parent | passed |

The solution build, `LiteDB.Tests` and `LiteDB.Fuzz.Tests` ran one amendment earlier (`1aa01329f`); only one test and its model were added after it.
Not run: 32-bit Windows, macOS, ARM64. They come with the hosted Full CI after the rebase.

New: `ConstructedMappingTests` (11; both directions, both storage forms, four mapper settings), `ConstructedCompatibilityVectorTests` (3 fixed documents), `GeneratedConstructorSourceTests` (12: other
assembly, hidden members, older runtime, incrementality), C# 8 to 12 with the new shapes, six new refused shapes, smoke step `[3.10c]` in the parity script, two members for the `mapper` fuzz target, drawn last.
Records are read directly with 472 B per row, 1437 B through documents (64 bits).

**Rules removed one at a time** (`perf-s8-evidence/8b-rules-broken.txt`): 21 rules, each is noticed by at least one test. The order in which arguments are read was not noticed at first; `Arguments_AreReadInTheOrderOfTheParameters` was added for it.

Tests changed: five rows and one test of `GeneratorDiagnosticTests` expected shapes to be refused that are supported now; they use shapes that still are. Three message fragments changed
(decision 5). Ledger entry `perf-s8b-constructors-and-init-only-properties`.

Files outside the generator: `GeneratedLiteCollection.cs` (decision 4), `docs/AOT.md`, `coverage-ledger.json`.

## After the reviews: 8a `57089e61c`, 8b `84cd21c00`

Reviews: `r-perf-s8ac.md` and `r-perf-s8b.md`. 8c is unchanged. For every fix the rule was removed again and at least one test fails without it
(`perf-s8-evidence/8a-review-rules-broken.txt`, `8b-review-rules-broken.txt`).

### Generated code and hidden members (B2 of 8a, B1 and B2 of 8b)

One class, `MemberUseAnalyzer`, decides for annotated types, nested types and constructors what generated code may use.

- **Hidden property.** A mapped property is refused if a more derived class has any member of its name (property, field, method, nested type, static or not, ignored or not) that generated
  code can access: `entity.X` means that member. It is also refused if the hiding member is not accessible but makes reflection drop the base property. Measured rule of reflection: only an
  instance property of the same type hides, a private one only if it is declared in the mapped class itself. What is left is accepted, and there `entity.X` reaches the base property.
- **Accessor that the compiler does not show.** A property of another assembly without a visible getter or setter is refused, for nested types, for base classes of annotated types, and also if it is only
  computed, because metadata does not show the difference. `[BsonIgnore]` or a visible accessor removes it. Protected and init-only setters are visible and work.
- **Editor and build agree.** With a project reference the compiler does show private members of the other assembly. They are treated as if it did not, for properties, accessors and constructors.
- **Not detectable, named in `docs/AOT.md`:** a class of another assembly hides a public property of its base by an *internal property of the same type*, or the nested class itself does so by a private one.
  Runtime mapping then does not store the base property, generated code does. Nothing is lost. The runtime could detect it when the map is registered, but only by reflection over non-public members, which trimming
  removes unless every model type is kept completely, and which would cost start-up time for every type. So it is only documented.
- An attribute derived from `[BsonIgnore]`, `[BsonRef]` or `[BsonCtor]` counts like its base. One derived from `[BsonId]` or `[BsonField]` is refused, because its values are not known when the code is compiled.

**This refuses annotated types that were accepted before slice 8** (a property hidden by an ignored member or a field; a base class of another assembly with a computed or privately settable property). They stored a wrong value
or lost one without a message. The coordinator asked for this for the hidden property; the second one follows from "refuse them too, wherever the metadata shows that something is there".

### Always the constructor of runtime mapping (M2 of 8b)

The exception that kept `new T()` is gone, as the coordinator decided. An annotated type whose constructor takes a computed property stores it. `docs/AOT.md` has a note with an example.
Never released, checked on 2026-12-23: nuget.org has no package `LiteDB.SourceGenerator`; no tag, local or remote, contains the project; no GitHub release of either repository has it as a file; `origin/dev`, from which the
6.0.0 prereleases on nuget.org are built, does not contain it. The list of GitHub Packages could not be read (missing permission), but the publish workflow sends packages only to nuget.org.

### The other findings

| Finding | Change |
|---|---|
| 8a B1, selected value in a wrapper document | Only a typed query unwraps it. A document that a caller gets from a reader or SQL maps like any other |
| 8a B3, dictionary keys that are the same field | Refused at the root too, by the exception that other dictionaries throw |
| 8a M1, `float[]` | Stored as an array, as by runtime mapping; a stored vector is read as well (new `GeneratedDocumentReader.ReadSingleArray`) |
| 8a M2, depth of a string list | Counted like in runtime mapping |
| 8a M3, memory for nested classes with many fields | A field that is not stored takes 4 bytes. 1000 items with 42 members, one stored: 0.91 MB directly, 0.76 MB through documents, 3.31 MB before |
| 8a M4 | Tests for every rule named there |
| 8b M1, CS8604 on older targets | `entity.X!`; the language test compiles against an `EqualityComparer<T>` without annotations. The reviewer's `old` project builds for netstandard2.0, net481 and net6.0 |
| 8b M3 | Tests for the five rules |
| `[Obsolete(..., true)]` | On a property, getter or type: diagnostic. On a constructor or setter: called through an accessor |
| Own warning IDs of `[Obsolete]` and `[Experimental]` | Disabled in the generated file |
| `[OverloadResolutionPriority]` | The constructor is called through an accessor, which names it exactly |

**Left:** `Enum.Parse<T>` gives CS0308 for `netstandard2.0` (older than this slice, not counted by the reviewer). `RegisterGeneratedNestedMap<T>` does not check `entity.ForType`; only generated code calls it, and it passes the right type.

### The reviewers' programs on both commits together

| Program | Result |
|---|---|
| 8a random models, 2,400 (seeds 70000 to 75399) | all compile without diagnostics; 26,576 documents and 106,304 reads equal, except the known `_type` key in a dictionary, which runtime mapping cannot read. 212,608 changed documents: direct and document path always agree, values equal wherever both mappers read |
| The same without my change to the program, 400 | 197 run and equal, 203 refused: the library class has a getter-only property |
| 8b random models, 5,600 on net8.0 and 700 on net10.0 | 4,317 equal, 1,966 refused, 17 not valid C#, **0 different** (1 before: the dropped exception) |
| 8b language versions, 2,000 models for each of C# 8 to 12 | no warning in generated code |
| 8b fixed shapes | every hidden-member shape is refused; nothing that was equal before differs now |
| 8b calls back into the database (`eng`) | 140 runs, 0 differences, no page in use |
| 8b other assembly (`lib`), `app` | the silent losses are diagnostics now |
| 8a LINQ, index, order and update | 107 equal; the 7 that differ are listed below |

My changes to the programs: library classes of the 8a program get `[BsonIgnore]` on getter-only properties, because the models would be refused otherwise, and refused models are counted instead of ending the program.

**What still differs from runtime mapping:**

1. Annotated types: base members first; computed getter-only properties are left out unless the constructor takes them.
2. A more derived instance is refused, stored, captured in an expression, or assigned in an update. Foreign or differently written `_type` as well.
3. `Select` of a whole array, list or unsealed class needs a registered map and is refused.
4. `Select(x => x.Home.Id)` with `Home` null: runtime mapping fails, generated code gives 0.
5. Null for a value type: runtime mapping fails for a member, generated code takes it as missing. In a list or dictionary both fail, with other exceptions.
6. A document or binary value where an array is declared, or an array where a dictionary is declared, can be read by runtime mapping in part; generated code throws `InvalidCastException`. `List<string>` gives a
   `NullReferenceException` there, on both paths.
7. A string under `_type` in a dictionary is data. Runtime mapping cannot read it back.


## On the integrated head `80d1dc0d6`, then `9bce86772`

| Commit | On the old base | On `80d1dc0d6` | On `9bce86772`, **now** |
|---|---|---|---|
| 8c | `0d98c0e30` | `72f0e1929` (same patch) | `f1f3ef7a2` |
| 8a | `57089e61c` | `571bf60c1` | `9cb773d7e` |
| 8b | `84cd21c00` | `40a9b106f` (same patch) | `77ddf8b8e` |

The last step only adds two commits for the fuzz budget (five files, none of them of this slice), so the local results for the third column count for the last one, except `LiteDB.Fuzz.Tests`, which ran again.

The only conflict was in the coverage ledger (both entries kept). The integrated branch has a new cache for LINQ translations of generated collections. A nested member adds nothing that the
cache does not already check: the choice between the nested and the root form follows from the types in the expression, captured values are converted on every call, and the first nested map of a type stays. 8a has one new
test for that, `RepeatedQuery_UsesTheCurrentNestedValues`.


## Slice 6b: read a filtered row once when most rows match

Commit `aaa78e3d0` on top of 8b `77ddf8b8e`, local branch `s8-6b`, not pushed. 151 lines added in the engine, no public member, no change to `BorrowedPredicateEvaluator`, `BorrowedDocumentReader`,
`FullDocumentScanStrategy` or the filtering of documents.

- `BasePipe.FilterMappedRows` (new) uses `FullDocumentScanStrategy` as it is: 32 rows with two reads; if all match, the row is read first and `MappedFilter` (new) gives its values to the existing evaluator. The
  strategy goes back to two reads when too many rows are rejected.
- Used only when the strategy may be used for documents too (no sort, offset, `ForUpdate`) and every path of the filter is a top-level field of the map without a nested entity.
- **Repeated field (BSON only):** the filter on stored bytes judges the first value, the entity gets the last one. `MappedValues` notes the repetition and such a row goes through the two reads.
- **Damaged row:** a row that cannot be read goes through the two reads as well. If it is returned, the second read reports the damage as today. If the filter rejects it, today's behavior stays (BSON passes over it,
  compact storage reports it). An `IOException` is never caught.
- **Value the filter cannot judge:** judged by the document, as today; the row itself is not read again.

My decision: today's two reads are the reference, not the document path. They differ. Queries for documents, which this commit does not touch, have two older inconsistencies after their own switch, checked with a
throw-away test on `77ddf8b8e` plus this commit (90 rows, filter `Score > 0`):

| Row 60 | `ForUpdate` (always two reads) | Normal query |
|---|---|---|
| has `Score` twice, 7 then 0 | returned | not returned |
| rejected, with a damaged text in another field | passed over | the query fails |

The same rows at position 5 are treated like with `ForUpdate`, so the result depends on the position.

**Tests:** `GeneratedReadFilter_Tests` (29 cases). `ForUpdate` always reads twice, so it is the reference in all of them. The random comparison has 4 combinations of storage and collation with 600 filters each; the test
requires more than 150 filters that switch and more than 70 that reject rows as well. Allocated bytes per row on 64 bits: 462 and 468 before, 359 and 358 after for a filter on a text; the test requires 40 saved.
The filter of the older allocation test (a number and a bool) went from 420 to 358.

**Rules removed one at a time:** 22, each fails at least one test (`perf-s8-evidence/6b-rules-broken.*`). My first run was stopped by a time limit during number 10; the source was restored and 10 to 21 ran again.


## Second round: F1, F2, base classes from packages, damaged filter fields, 6b

| Commit | Reviewed as | **Now (local, not pushed)** |
|---|---|---|
| 8c | `f1f3ef7a2` | `f1f3ef7a2`, unchanged |
| 8a | `9cb773d7e` | `224406b78` |
| 8b | `77ddf8b8e` | `23518341c` |
| damaged filter fields (new) | | `ba839488e` |
| 6b | `aaa78e3d0` | `7af00fe3a` |

Base is still `9bce86772`. To look at the changes only: `git diff 9cb773d7e 224406b78` (8a), `git diff 77ddf8b8e 23518341c` (8a and 8b together, the generator and its tests; nothing in `LiteDB/`).

### F1: members that another source generator adds (8a, the constructor part in 8b)

- The generated file ends with a comment that lists the mapped members. The analyzer of the same assembly analyses the finished classes and compares. Each difference is the error `LDBSG004`, once per class and property. The
  generated code is otherwise the same, checked for every project in the repository that uses the generator.
- The comparison is a compilation-end action. An IDE runs those only on a build, so typing costs nothing more and generator output that is older than the code gives no false error.
- `RunAnalyzers=false` turns it off, like the other diagnostics. The docs say so.
- If no class at all can be generated, there is no `LDBSG004`: the call that registers the generated class does not compile then.
- Tested with an own generator (`PropertyGenerator`), in the packed NuGet package (`validate-source-generator-package-consumer.sh` requires the error), and by hand with CommunityToolkit.Mvvm 8.4.0 (`f1-mvvm.txt`).

### Base classes from packages (8a)

- `ReferencedTypes` imports one referenced assembly alone with all its members and keeps it per reference, also between compilations. The members of a class are read only when a property lacks a visible accessor or could be hidden.
- A property without any setter follows the usual rules now, so `ObservableValidator.HasErrors` does no harm. A hidden setter or getter is refused, and the message names the class.
- The hiding `internal` or `private` property that I had called undetectable is found by the same helper.
- **Reference assemblies, my decision:** they do not have these members, so a property without a visible setter stays refused there. The message names the class and the ways out. NuGet packages normally give the compiler the
  complete assembly. The limit concerns packages with a `ref` folder and references between projects, where `ProduceReferenceAssembly=false` helps. The hiding property stays unreported only there; the docs say so.
- An editor that refers to a project says the same as for a reference assembly.
- Nit: `[assembly: Experimental]` is suppressed in the generated file.

### F2: no visible setter needed if the constructor takes the property (8b)

The decision of the orchestrator. What remains and is documented: with a hidden setter, the ordinary mapper sets the stored value again after a constructor that changes it, and generated code keeps the changed one.

### Damaged filter fields (own commit, decision of the orchestrator)

- **Repeated field:** the filter reader leaves the row to the document, so the last value decides at every position.
- **What stays as in LiteDB 5:** a query that needs only some fields (`Count`, `Select` of a field) reads them with `ReadDocument(fields)`, which takes the first value, in 5.0.21 and here. So `Count(filter)` and `Find(filter)` can
  differ for such a row, at every position alike. The test pins it. Making the last value count there too means deleting one line (`remaining?.Remove(name)`), and differs from 5.0.21.
- **Date beyond the range:** `>=` and `<=`, like the other readers.
- **Docs:** the repair sample in `recovering-unreadable-dates.md` never worked as written: a LINQ filter refuses `DateTime.MinValue` inside the expression, also in `dev`. It uses variables now, and the test runs it.
- **No ledger entry:** the three cases that expected the first value were in my unpushed 6b commit only. No test of the parent changes.

### 6b: failed reads

- `DataService.IsReadingPage` is true while pages are read for a document, the schema pages included, and stays true if that fails. Only a failure outside of that, and of a kind that the decoders throw, leads to the second read. So the
  code tells the two apart by the place, not by the exception, which can be the same: a compact document whose bytes end too early gives an `EndOfStreamException`, which is an `IOException`.
- What it cannot tell apart: a bug that ends in a failed `ENSURE` while decoding looks like damage. The second read reports it if it happens again.
- Test: every read after the switch fails once, as `IOException` and as a wrong checksum, in both storages. All are reported, with the same exceptions and the same state of the engine as with two reads.
- `HasRepeatedField` is gone. The reviewer's collation test is in.
- An unknown BSON type leads to the second read too. A type byte of zero is "not supported" for the decoder and a damaged file (999, which stops the engine) for the filter. I had removed that for a moment; the reviewer's damage test found it, and an own test has it now.

### Results of the second round

| Check | Result |
|---|---|
| Rules removed one at a time | 19 for the generator, 28 for the filter field commit and 6b; each fails at least one test |
| Programs of the 8a and 8b reviewers on 8b | no new difference of any kind; 4,287 random constructor models equal, 0 differ |
| Tests of the 6b reviewer, `ba839488e` against 6b | 312 failed reads all reported; 45,000 random queries and 93,600 queries on damaged data: identical output |
| Local runs per commit, solution build | `round2-local-runs.txt`: all passed on net8.0 and net10.0, no new warning. The widest selection ran on `01ee630c9`, whose library code differs from the final 6b head in a comment only |
| Native AOT, final 6b head | 101 of 578 fail per framework, all with the refusal of Shared on Unix, as before; parity passes |
| Package consumer script on 8b | passes, with the new required error |
| Guards against the parent, each commit | pass |

Not done: no Full CI on the new heads (not pushed), no benchmark. Full CI 51438273808 ran on the old `77ddf8b8e`. I cancelled it on 2026-12-24 at the orchestrator's request, because that head will be replaced: 57 jobs had passed (56 when I reported), none had failed, 5 were skipped and 78 did not finish. Passed: the builds on Linux, macOS and Windows, all six .NET Framework test jobs (net462 and net481), released databases, oracle smoke, Native AOT smoke, 17 of 20 Native AOT parity jobs (Linux, Alpine, ARM64, macOS, Windows) and 23 reproductions. Not finished: every ordinary test job on .NET 8, 9 and 10 (Linux, ARM64, macOS, Windows x64 and x86), so also the allocation tests on x86. It says nothing about the new heads.

Decisions of the orchestrator after the report (2026-12-24): queries that read only some fields keep the first value of a repeated field, as in 5.0.21; reference assemblies stay refused as I chose; no ledger entry. The reviewed commits stay as they are until the reviews are back.

Open for then: the docs do not say yet that `Count(filter)` and `Find` can differ for a row with a repeated field. Sentence for `docs/compact-document-storage.md`, after "It never returns a damaged document without an error.": "If a damaged BSON document holds a field twice, the document has the last value, but a query that reads only some fields, such as `Count` with a filter, takes the first one, so `Count` and `Find` can differ for it."


## Third round: the reviews of F1, F2, package base classes and 6b (2026-12-24)

| Commit | Reviewed as | Now |
|---|---|---|
| 8c | `f1f3ef7a2` | unchanged |
| 8a | `224406b78` (approved) | `b31fa011c` |
| 8b | `23518341c` (small changes) | `68f678597` |
| Damaged filter fields | `ba839488e` (approved) | `26373d5e2`, only docs changed |
| 6b | `7af00fe3a` (approved) | `049a949d1`, only docs changed |

**8b, N1: hidden setters.** A new kind of setter, `SetterKind.Hidden`: the constructor takes the property and the compiler shows no setter. Generated code then calls `set_X` through `UnsafeAccessor`, at the place where it already asks whether the property holds the argument.
`MissingMethodException` means that there is none, which is remembered for each property. The setter itself can throw the same exception. So on that exception a call with a null entity decides: it gives `NullReferenceException` before the setter starts if there is one. Checked with the JIT (tiered, not tiered), trimmed and Native AOT, net8.0 and net10.0.
- If the complete assembly says that there is no setter, nothing is generated for it. If it says there is one, or if nobody knows, the call above is used.
- `init` setters and base classes work. Generic owner types cannot occur: they are refused as models and as base classes.
- Without `UnsafeAccessor` (before .NET 8): refused with a diagnostic if the setter is known, else accepted and documented.
- **N5** follows from it: the ID mapper has a setter only if the runtime finds one, so the message "it has no setter" is right now.
- New project `LiteDB.AotTests.Library` (test models, not packed). It is used by the tests and by the smoke program, so the parity gate runs both cases on every platform. It must be built with `ProduceReferenceAssembly=true`, which is not the default for netstandard2.0. My first version lacked that and did not test the missing setter; a test asserts it now.

**8a, N2:** as in the reviewer's diff. `[SuppressMessage]` that names the rule still works; I left it, because it is written on purpose. Generated files are analysed, so a class that only another generator annotates is reported too.
**N3:** documented, with `TreatWarningsAsErrors` as a second way (checked with `IsImplicitlyTriggeredBuild=true`).
**N4:** one sentence in the docs. The change itself is two lines, but the documented `using LiteDB.Generated;` stops the compiler before analyzers report, so it would not help there, and 45 tests that run the analyzer without the generator would need changes.
**Editor:** a reference to a project uses the symbols of that project. Checked with the reviewer's projects and `dotnet format analyzers`.

### Last suggestions of the 8b reviewer (S1 to S3), taken into 8b (`aa691b586`)

`Has…()` asks once per program whether there is a setter, and reading asks it before it calls the getter. S3 is a half sentence in `docs/AOT.md`.
The test that counted `extern void Call…` counts `Has…()` now: the name is gone, the numbers are the same. `MissingSetter_IsLookedForOnce` also covers the getter calls and a second `Register`.

| Measured | Before | Now |
|---|---|---|
| 200 documents without a setter: exceptions / additional getter calls | 200 / 200 | 0 / 0 |
| Exceptions per `Register`, ID without a setter | 1 in every call | 1 in the first call of the program |
| 4,800 random models, setters that throw, getters with side effects | 176 differ | 4 differ (two models on both runtimes). The one I looked at: same exception, but runtime mapping calls another getter first |
| 4,800 random models without these | 0 differ | 0 differ |

Rules removed: the six that the change touches or replaces, each fails at least one test (`mutn4.out`).

### Results of the third round

| Check | Result |
|---|---|
| Final stack with the two commits of #3211 (`c891c61d5`), `final.txt` | 0 errors, no new warning; `LiteDB.AotTests` 315, `LiteDB.Fuzz.Tests` 152, fuzz seed 2947; parity on net8.0 and net10.0; package script; guards for each commit: all passed |
| Session limit of 5 minutes (`tests.runsettings`, unchanged) | reached by `query` on net8.0 (8b `68f678597`) and `transaction` on net8.0 and net10.0 (6b `049a949d1`). No test failed. The machine was busy, with my checks and with programs of others (load 25 on 24 cores). The same 580 `transaction` tests took 4:08 to 4:32 before, with the same library. Both ran again in two halves: `query` 1,125 + 125, `transaction` 360 + 220 on each framework, all passed |
| Local runs per commit, `verify-r3.txt` | 8a `b31fa011c`, 8b `68f678597`, 6b `049a949d1`: all else passed, no new warning |
| Native AOT, 6b | 101 of 578 fail per framework, all with the refusal of Shared on Unix, as before |

### Pushed (2026-12-24)

`v6/perf-sourcegen` (#3209) went from `9bce86772` to `c891c61d5` as a fast-forward: 8c `f1f3ef7a2`, 8a `b31fa011c`, 8b `aa691b586`, filter fields `5bc9b2668`, 6b `3be68710b`, and the two commits of #3211, `17c38df04` and `c891c61d5`.
Full CI: 51497121832. Pull request runs: CI 51497128868, Fuzz 51497128695, Regression proof 51497128680, Index migration 51497128603, Transaction handles 51497128684, Safety section 51497129049.
The text of #3209 is updated, and `v6/wip-perf-s8` (last head `77ddf8b8e`) is deleted. No benchmark was run.

### Full CI 51497121832 on `c891c61d5`: failed

140 jobs: 127 passed, 7 failed, 6 skipped. The six Windows x86 jobs (.NET 8, 9, 10) fail with the same two tests of `GeneratedReadAllocation_Tests`, and `Safety evidence` fails because of them.
- `Find_by_id_builds_no_document(Compact)`: 100 bytes saved on x86, more than 100 required. The limit is unchanged and the same test passed on x86 on `80d1dc0d6`. On 64 bits the saving is 336 now; the comment in the test says 368. So the new commits seem to cost about 32 bytes per lookup there; the cause is not examined.
- `Nested_entities_and_items_build_no_documents(Compact, 0 lines)`: 832 bytes through documents and 280 directly; my limit of 900 comes from 64-bit values.
The 74 PR checks (60 passed, 14 skipped) contain neither Full CI nor .NET 8 to 10 on x86. Nothing fixed or pushed yet.

### Fix for x86: `9e938ed3d` (pushed 2026-12-24, Full CI 51535625897)

**Cause:** 8a, `b31fa011c`. The state of a direct read (`MappedValues`, one per query) got larger:

| Bytes per lookup | x64 | x86 |
|---|---|---|
| `_missing`, a whole `MappedValue` in the object, read for a nested field that is not stored | 32 | 32 |
| `Next` in each slot, for linked array items (7 fields): padding on x64, 24 to 32 bytes per slot on x86 | 0 | 56 |
| `_entityFields` and its count instead of the item list and its count | 0 | 4 |
| Sum | 32 | 92 |

The x86 sizes are calculated; they match the uploaded test results (saving 192 on `80d1dc0d6`, 100 on `c891c61d5`). No correctness fix needs these bytes.

**Fix:** one shared read-only `Missing` value (reading gives `ref readonly`, writing goes through `Edit`), and `Next` in unused bits of arrays and nested entities. After any other item the next one follows directly. The 4 bytes stay.

| Saving of `Find_by_id_builds_no_document` | `80d1dc0d6` | `c891c61d5` | `9e938ed3d` |
|---|---|---|---|
| x64 compact / BSON | 368 / 808 | 336 / 776 | 368 / 808 |
| x86 compact / BSON | 192 / 512 | 100 / 420 | 188 / 508 expected |

**Tests:** the nested test requires less than half of the document path (x64 0.18 to 0.33, x86 0.18 to 0.34 before the fix). It fails if the whole document is built (1459 of 1346) or only the nested ones (874 of 1346). New: `State_of_a_direct_read_is_a_slot_per_field_and_little_else`, from type sizes; it fails on x64 with one more slot in the object. Six rules broken one at a time, each noticed (`x86/mut5.out`).

**Other limits on x86** (values from the uploaded results, `x86/`): only `Single_value_keys_are_evaluated_without_an_iterator_and_a_hash_set` can be tight. It needs more than 300; x64 gives 520 and x86 was not printed. It passes. It prints its numbers now, assertion unchanged. All other lower bounds have room: filter 74 to 79 (more than 40), LINQ list 28 (more than 14). Upper limits only get looser on 32 bits.

Local: solution without new warnings; per framework 249 mapped, 229 allocation, 330/332 mapper, 461 compact, 1,260 query, 44 handles and damaged fields; 315 generator tests on the .NET 8 and the .NET 10 runtime; 249 in Debug; four fuzz seeds; parity on both. All passed.

`9e938ed3d` is approved without a finding (`r-perf-s8ac.md`). **Kept for the move onto the v6 stack, no push before:** `MappedValues.Edit` could check in Release too that a nested field has its place (`position > 0`), if that costs nothing measurable per field. Now only Debug builds check it.

### Full CI 51535625897 on `9e938ed3d`: failed

140 jobs: 131 passed, 3 failed, 6 skipped. Nothing was run again and nothing was pushed.

**The x86 fix is confirmed.** All six x86 jobs (.NET 8, 9, 10 on two Windows versions) print the same values, also the one that failed later:

| x86 | Compact | BSON |
|---|---|---|
| `Find_by_id_builds_no_document`, saved per lookup | 188 | 508 |
| Nested entities, 0 lines: through documents / directly | 832 / 280 | 968 / 280 |
| Nested entities, 10 lines: through documents / directly | 3,836 / 870 | 4,807 / 875 |

State of a direct read: 212 bytes, 24 per slot. `Single_value_keys…`: 191 and 507 bytes, so 316 fewer; more than 300 are required.

**Failed:**
1. `Released databases (macos-latest, ICU)`: download refused with HTTP 429.
2. `Test (Windows windows-latest - x86 - .NET 10)`: the partition `remaining` reached the session limit of 5 minutes. No test failed; 822 of 1,139 results were there. Not infrastructure as far as the data shows, and not explained:
   - `GeneratedReadFilter_Tests.Random_documents_and_filters…(Legacy, en-US/IgnoreCase)`, a test of 6b, took 108.5 s. Its seeds are fixed, and it took 1.8 to 4.7 s in the 23 other Windows jobs of this run and the last. The next test did not end in the remaining 87 s.
   - The slowdown began suddenly, 98 s into the partition, at `Setter_can_move_the_filtered_query…(direct: True)`. Everything before had normal times. From there every test was slow, also those in `:memory:` without files.
   - In the `:memory:` tests the extra time follows the number of entities returned, not of rows inserted: +0.285 s for 180, +0.115 s for 98, so 1.2 to 1.6 ms for each entity.
   - The LINQ fuzz tests are not the cause: the 36 s after them were normal.
   - Six local runs of the class on .NET 10 x64 were normal. x86 cannot run here. There is no dump.
   - The same tests passed on x86 .NET 10 on Windows 2022 in this run and on both Windows versions in the last run. The last run was before `9e938ed3d`, so that commit is not ruled out.
3. `Safety evidence`: because of these two; it reports 129 discovered tests without a result.

Evidence: `perf-s8-evidence/ci-51535625897/`.

### Cause of the x86 slowdown (2026-12-24, diagnostic runs on the fork)

**Cause:** the test counters of `LiteDB/Utils/Reachability.cs`, not the direct reads. `Sometimes` does `Interlocked.Increment` on a `long[1]`. In a 32-bit process such an array is only aligned to 4 bytes, so it can lie across two cache lines. An atomic operation there is a split lock. Release builds do not have these calls (`Conditional` on `DEBUG`/`TESTING`).

| One increment on x86, microseconds | Aligned | Across two lines | Machines |
|---|---|---|---|
| Intel Xeon 8573C | 0.015 | 100 to 130 | 3 |
| Intel Xeon 8370C | 0.014 | 25 to 32 | 3 |
| AMD EPYC (three models) | 0.006 to 0.010 | 0.9 to 1.7 | 24 |

- Only the position of the counter changed (`9e938ed3d`, filter class, 8573C): `HasValue` aligned 24 to 25 s (6 of 6 runs); across two lines more than 232 s, session aborted (3 of 3).
- Whole group in the order of the failed job, 8573C: natural positions 4 of 12 aborted, all counters aligned 0 of 9 (190 to 201 s).
- Natural runs with 107 to 111 s for the random test (4) are exactly those where `HasValue` lay across two lines. 1,137,644 hits at 91 to 94 us each. The failed job took 108 s.
- Onset: a collection moves the counter, in 3 of the 4 in `ParsedExpressionCache_Tests`, which calls `GC.Collect` and ran just before the slow tests in the failed job.
- Not the cause: memory (at most 118 MB private, 459 MB virtual), collections (67, 76 ms in the 104 s), JIT (0.8 s), exceptions (same number as normal).
- Not new in `9e938ed3d`: `c891c61d5` up to 56 s in the filter tests (median 21), `80d1dc0d6` up to 51 s in the read tests (median 11). 79 whole runs: 35, 28, 16; one aborted, of `9e938ed3d`.

**Not known:** the processor of the failed job. **Not measured:** the same pattern in the library itself, `MemoryCache._hits` (`long`, one atomic increment per page cache hit, also in release builds, in `dev` since September 2026). 5.0.21 has one on `page.Timestamp`.

**Own mistake:** I started the small timing program for the increments once on this workstation, about 2 seconds, to see whether it starts. Result not used.

**For the move:** `Single_value_keys_are_evaluated_without_an_iterator_and_a_hash_set` has only 16 bytes of room on x86 (316 fewer, more than 300 required). `Reachability` counters should not need 8-byte alignment.

Runs: 51581809193, 51583470562, 51583739140, 51589088988 on `JKamsker/LiteDB`; the branch `v6/wip-probe-x86-slow` is deleted. Evidence and the probe: `perf-s8-evidence/x86-slowdown/`.

## Follow-up to the x86 slowdown (2026-12-24)
- Point 3: texts of litedb-org #3209 and `perf-pr-body.md` name the cause (test counters, not this PR), how it was shown, and that Full CI on `9e938ed3d` has not passed.
- Point 1: issue litedb-org #3221, draft PR litedb-org #3222 on `dev` (`0ddd6076f`): counters of `Reachability` and `BorrowedQueryDiagnostics` are 32-bit; a full counter stays at `int.MaxValue`, never reads as "not hit". 3 of 4 new tests fail without the change.
- Point 2: inventory read from the compiled Release assemblies (Mono.Cecil), measured on hosted x86 runners from the throwaway branch `v6/wip-probe-x86-library` of the fork; no library change.
- #3222 after its review: `f659898c9` (size test without `Marshal.SizeOf`, stored value checked), out of draft, CodeRabbit without comments, 33 checks passed, 7 skipped. The 4 tests pass as Native AOT on .NET 10.
- Point 2 result: issue litedb-org #3224, no fix started. `MemoryCache._hits` across two cache lines: find by id 1159 instead of 17 us (Xeon 8573C), 1047 instead of 14 (6973P-C), 281 instead of 20 (8370C), 32 to 35 instead of 10 to 21 (AMD). 142 of 2,400 processes had it there. Fork runs 51602811567 and 51617499239 (60 machines), throwaway branch deleted. Evidence: `perf-s8-evidence/x86-library/` (program, table, `hunt.txt`, raw results).
- Seen on the side, not looked into: one insert per transaction on x86 takes 3 to 5 times as long as in 5.0.21, also with a well placed counter (597 against 156 us on the 8573C).
- Fix of #3224: PR litedb-org #3225 on `dev`, `0685fe9ee` (all checks green) + `e642783e8` (test only: the reader starts before the counting). `SplitCounter` for `MemoryCache._hits` (upper part counts steps of 2^31, so a reader sees a carry under way), `MeasuredSharedReader._ticks` not atomic, `CoordinatorClient` counters `int`. Applies to `v6/compat-5021` and `v6/fix-3208-lease-once` without a conflict; nothing else needed there.
- Hosted x86 comparison, fork run 51638655403, 15 machines: field across two lines, find by id, `dev` against fix: 1476/17 us (8573C), 1054/15 (6973P-C), 279/19 (8370C), 30 to 35/10 to 21 (AMD). Table: `perf-s8-evidence/x86-library/table-fix.txt`. Throwaway branch deleted.
- Review of #3225 (`r-fix-3225.md`), one finding, correct: `SortDisk.HasSpilled` did an `Interlocked.Read` on a `long` once per warm Shared query. Fixed in `02c4167ed` with a plain read; the test over the compiled code checks it and fails without the change. My inventory had said "when a snapshot advances", from the file name, without following the callers. The callers of all remaining places are followed now; list in the report to the orchestrator.
- The three commits of #3225 apply to `v6/compat-5021` (d178ff7d2) and `v6/fix-3208-lease-once` (15992ab07). A merge of the whole branch conflicts there only through the 14 commits of `dev` that v6 lacks: the same 1 and 8 files with `dev` alone.
