# Review: slice 8b, constructors, init-only and required members, records

**Commit:** `254eab821`, compared with its parent `0e32f30d5` and with runtime mapping.
**Verdict: changes needed.** Blocking 2, minor 3, nit 5.

The core of the slice is right: which constructor is chosen, its arguments, and which setters run afterwards. In 5,600 random models I found no
unexplained difference from runtime mapping. Both blocking findings are models that should be refused but are accepted, and then lose data without a message.

Evidence: `/tmp/litedb-proto/phases/r-perf-s8b-evidence/` (names below are relative to it). `app/` is an ordinary project with warnings as errors. It builds without
any diagnostic and shows both blocking findings on net8.0 and net10.0, with the JIT, trimmed and as Native AOT.

## Blocking

### B1. A property hidden in a derived class: the wrong value is stored

`BsonModelAnalyzer.cs:67-107` and `NestedModelAnalyzer.cs:28-61` skip ignored members before they check for duplicate names, and do not see hiding fields or non-public members.
`GeneratedReadEmitter.cs` and `GeneratedExecutionEmitter.cs` then read `entity.X`, which means the hiding member. The new setter accessor writes the base property.

    public class Priced { public decimal Total { get; private set; } ... }
    [BsonSourceGenerated] public sealed class Invoice : Priced
    { public int Id { get; set; } [BsonIgnore] public new string Total => "EUR " + base.Total; }

| Base property `X` without a public setter, hidden by | Runtime mapping stores | Generated code |
|---|---|---|
| `[BsonIgnore] public new string Total => "EUR " + ...`, base `decimal` 12.5 | `12.5`, reads 12.5 | stores `"EUR 12.5"`; reading throws `FormatException` |
| `public new int X;` (a field), base value 42 | `42`, reads 42 | stores `0`, reads 0 |
| `[BsonIgnore] public new E Status => (E)base.Status` | the number | insert throws `InvalidCastException` |
| `[BsonIgnore] public new string Name`, base `string` | nothing | stores the value the user excluded |
| `[BsonIgnore] public new int N`, base `int?` | works | CS0037 in generated code |
| `[BsonIgnore] public new int X`, with a constructor `(int x)` and an internal one without parameters | uses `()` | uses `(int x)` |

- **Relation to 8a:** this is B2 of `r-perf-s8ac.md`, but 8b makes it larger. The parent refuses every shape above, as a root and as a nested type. With a public setter, some of
  them did not compile; the accessor now makes them compile and lose data. A fix only in `NestedModelAnalyzer` leaves annotated types open.
- **Reproduced:** `app/` (`out-dataloss-net8.txt`, "Invoice" and "FieldHides"); `diff/`, shapes H1 to H9 and "hidden ..." (`out-fixed-net8.txt`, parent in `out-fixed-parent.txt`).
- **Fix:** in both analyzers, refuse with a diagnostic if any more derived class declares a member with the name of a mapped property and does not override it. This must include ignored, static and
  non-public members and fields, and must happen before the constructor is chosen.

### B2. Types of another assembly: a member is left out without a message

The commit message says a type is refused "also when a member of another assembly is hidden from the compiler". That holds for setters of nested types only.

**a) A nested type with a getter that is not visible.** `NestedModelAnalyzer.cs:145` drops a property whose `GetMethod` is null. In a referenced assembly that is every property with a private or internal getter.

    // library
    public class Account { public Account(int number, string pin) {...} public Account(int number) {...}
                           public int Number { get; set; } public string Pin { private get; set; } }

- Expected: `{"Number":7,"Pin":"1234"}`, read back through `(number, pin)`, or a diagnostic. The same class in the same assembly gives the diagnostic.
- Actual: `{"Number":7}`; `Pin` is lost, also when a file of runtime mapping is read, and the other constructor runs. A private getter on `Id` loses the ID.
- The parent already does this for types with a public parameterless constructor. Types with other constructors are new in 8b. The author's decision 3 closed only the setter half.

**b) An annotated type whose base class is in another assembly and has a private or internal setter.** The property counts as computed and is neither stored nor read.

    public abstract class Entity { public DateTime CreatedAt { get; private set; } }            // library
    [BsonSourceGenerated] public sealed class Order : Entity { public Order(int id, string name) ... }

- Expected (runtime): `CreatedAt` is stored and read. Actual: `{"_id":1,"Name":"n"}`, and `CreatedAt` is 0001-01-01 after reading.
- This is documented in `docs/AOT.md` and was so on the parent for models it accepted. `Order` was refused there, so for the shapes 8b adds there is no older behaviour to protect.
  A shared base class of this form is common, and brief condition 2 does not allow a silent loss.

**Reproduced:** `app/` ("Holder", "Order"); `diff/ lib`, with full and with reference assemblies (`out-other-assembly.txt`, parent in `out-other-assembly-parent.txt`).
**Fix:** a) refuse a public property without a visible getter in another assembly. b) Refuse at least every type the parent refused; for the rest see the note under decision (b).

## Minor

### M1. A supported shape does not build for older targets with nullable and warnings as errors

`GeneratedReadEmitter.cs`, `AppendHeldProperty` (line 103): `EqualityComparer<string>.Default.Equals(entity.Name, argument1)`. For `netstandard2.0` and .NET Framework 4.8.1 this gives CS8604 for each
`string?`, `byte[]?` or `ObjectId?` property that has both a constructor parameter and a setter. The parent refuses the shape. Condition 6 is not met, and `docs/AOT.md` says such classes work there.
The language test uses .NET 8 references only, so it cannot notice. Reproduced: `old/` (`out-old-targets.txt`). Fix: `entity.Name!` (tried, builds). Add a test with older reference assemblies.

### M2. Decision (b) lets an annotated type ignore its own `[BsonCtor]` and lose a value

    [BsonSourceGenerated] public sealed class Customer
    { public Customer() { } [BsonCtor] public Customer(int id, string name) {...} public int Id { get; set; } public string Name { get; } }

- Runtime mapping stores and reads `Name`. Generated code stores `{"_id":1}` and gives no message.
- Changing an unrelated property from `set` to `init` changes the documents: then `Name` is stored (shapes Q1 and Q2).
- The parent behaves the same for this type and it is documented, so I do not count it as blocking. See the opinion below.

### M3. Five rules that no test notices

I broke 8 rules; two were noticed by a test and one by the compiler. `LiteDB.AotTests` (201) passes with each of these, and my shapes show that each one is wrong (`mutate.py`, `mut2.py`):

- `required` members of a base class are not seen (CS9035 in generated code).
- `required` fields do not count (CS9035).
- An entity-typed member set by the constructor is compared by reference, not with `Equals`, so its setter runs once too often.
- An ignored property of an annotated type can match a parameter (the generator crashes).
- Setters of constructor-bound properties run after all others instead of in member order.

## Nits

- A constructor marked with a class derived from `BsonCtorAttribute` is used by runtime mapping and passed over by the generator. The attribute is not sealed.
- With `[OverloadResolutionPriority]` (C# 13), `new T(...)` can call another constructor than the one selected. Reproduced on net10.0.
- A constructor or setter with `[Obsolete(..., true)]`, and a constructor with `[Experimental]`, give an error in generated code instead of a diagnostic. An accessor would avoid it.
- `docs/AOT.md` says a class is refused if two parameters take the same property. An annotated type with a usable parameterless constructor is accepted and uses that one.
- With a source project reference, as in an IDE, private setters and constructors of the other project are visible. Such a nested type is then accepted, while the build refuses it. The build is the safe side.

## The author's decisions

**(a) Refuse a nested type of another assembly with a property without a visible setter: agree.** Reference assemblies do not contain private setters, so the generator cannot know, and 8a lost data here.
The cost is real: a computed property such as `FullName => ...`, or a fully immutable class in a shared library, is now refused. The diagnostic should name the ways out (`[BsonIgnore]`, an init-only setter), which only
the documentation does today. The rule needs its counterpart for getters (B2).

**(b) Keep `new T()` if the runtime's constructor would add a computed property: disagree in part.** It follows condition 4 to the letter, but the result is hard to explain and can lose a value the user explicitly
mapped (M2). No tag in the repository contains the generator (first commit `508928a7a`), so as far as I can see no released model depends on it. I would use the runtime's constructor in every case, and refuse base properties
of another assembly without a visible setter (B2 b). That relaxes condition 4, so it is the orchestrator's or owner's decision. If condition 4 stays, at least report a type whose matching `[BsonCtor]` is not used.
The other half, changing accepted models to the runtime's constructor, is right. One consequence belongs in the documentation: a constructor that rejects null now makes reading an old document without that field fail, as in runtime mapping (shape Q3).

**(c) Run the setter only if the property does not already return the stored value: agree.** It is exactly what runtime mapping does. I compared order, side effects, throwing getters, copied lists, changed arguments and an
`Equals` that throws. Number and order of getter calls are the same too.

## Existing, not counted

- An annotated type leaves out getter-only properties, stores base members first, and so runs setters in that order. Documented. This also applies to state such as `public DateTime Made { get; } = ...` in a record.
- Any enum property gives CS0308 (`Enum.Parse<T>`) for `netstandard2.0`. The emitted call is already in `ed0799232`.
- A public settable property hidden by a field or an ignored member of an annotated type stores the wrong value. The fix of B1 should cover it.

## Checked and found correct

- **Against runtime mapping:** 5,600 random models (bases, overrides, renamed fields, up to three constructors of any visibility, `[BsonCtor]`, `in`, wrong types, logged setters; half as annotated, half as nested types).
  3,840 accepted and equal, 1,752 refused, 7 not valid C#, and 1 difference, which is decision (b). Every accepted one was read with each field missing, null and present, directly and through documents, in compact and legacy
  storage, and stored with two null settings. For annotated types I left out the documented differences in order and computed members. `out-random.txt`.
- **Fixed shapes:** 131 shapes (2 are not valid C#), each as annotated and as nested type, on net8.0 and net10.0. All points of the task are covered: record extras, inherited and redefined members, `_id`, optional, nullable, `params`, `ref`, `dynamic`, primary constructors, private setters of base classes. `out-fixed-*.txt`.
- **Models accepted before:** of the random and fixed models that the parent accepts, none is refused now and none stores other documents. Generated code is identical except where the constructor changes. `out-accepted-before.txt`.
- **`UnsafeAccessor`:** private, protected and internal setters of a base and its base, an overridden protected setter, init-only and `required` members, a private constructor, and members declared in another assembly. Correct with JIT, full trimming and Native AOT on net8.0 and net10.0, without IL warnings. Generic model and base types are refused.
- **Older targets:** `netstandard2.0`, net481 and net6.0 report LDBSG001 or LDBSG002, also if the project defines its own `UnsafeAccessorAttribute`. No generated code for refused types.
- **Exceptions and calls back into the database:** 420 runs in Direct and Shared mode. A constructor, getter, setter or init accessor, at the root or nested, throws, reads the same collection, writes, updates its own row, advances or disposes the running query, starts a transaction, or runs a checkpoint. Results equal runtime mapping, no page stays in use in Direct mode, the database stays usable and reopens. `eng/`.
- **Language versions:** 2,000 random models with nullable enabled, overflow checks on, C# 8 to 12, .NET 8 references: no warning in generated code. `out-language.txt`.
- An empty getter-only ID gives the same `LiteException` as runtime mapping. `LiteDB.AotTests`: 201 passed.

## Not checked

- Windows, macOS, ARM64, 32 bits, and running (not only building) on .NET Framework.
- `LiteDB.Tests`, the fuzz targets, the feature-parity script and the repository guards. I rely on the author's results.
- Disposing the database itself from inside a constructor.
- Allocation and timing. No benchmarks were run.

---

# Check of the fixes

Checked: `d233172be` (parent `b15b548a8`), compared with `254eab821`. .NET SDK 10.0.400, runtimes 8.0.30 and 10.0.11, Linux x64. No benchmarks were run.

**Verdict: the fixes of slice 8b are correct. B1, B2, M1, M2, M3 and the nits are solved, and I found no new difference in accepted models.**
One silent data loss is left in the generator as a whole (F1). It is not new in this commit, but it is far more likely in real code than the documented gap, and the documentation now says there is no other case.
I would solve F1 before the performance PR is merged. It does not have to be part of this commit.

| | Blocking for 8b | To solve in the PR | Minor | Nits |
|---|---|---|---|---|
| New findings | 0 | 1 (F1) | 1 (F2) | 3 |

## Findings

### F1. Properties that another source generator adds are lost without a message (exists since before slice 8)

Source generators do not see each other's output. The LiteDB generator therefore misses a property that another generator adds to a partial class. Runtime mapping stores it. No error, no warning.
Reproduced with CommunityToolkit.Mvvm 8.4.0 (`othergen/`, `fixes-out-other-generator.txt`):

```csharp
[BsonSourceGenerated]
public sealed partial class Note : ObservableObject
{
    public int Id { get; set; }
    public string? Kind { get; set; }
    [ObservableProperty] private string? title;
}
```

```
runtime   {"_id":1,"Kind":"todo","Title":"Buy milk"}
generated {"_id":1,"Kind":"todo"}
```

- For annotated classes the parent of slice 8 (`7a5816802`) does the same. For nested classes it came with 8a. 8b changes nothing here.
- It is detectable, unlike the documented gap. The *analyzer* runs on the finished compilation and sees these properties: with `[ObservableProperty] private Uri? link;` in addition, the same build reports LDBSG002 for `Link`.
  So the generator could write the names of the members it mapped into the generated code, and the analyzer could compare them with its own result and report a difference, for nested classes too.
- Until then the documentation needs the case and the ways out. A partial property (`[ObservableProperty] public partial string? Title { get; set; }`) works, which I checked. So should a model in another project, whose generated members are then in the assembly.

### F2. Immutable classes of another assembly are refused, although their constructor fills every property

```csharp
public class Money { public Money(int id, string name) { Id = id; Name = name; } public int Id { get; } public string Name { get; } }
```

- This is the one ordinary shape I found that is refused and would work. `[BsonIgnore]`, which the message suggests, does not help: the constructor then no longer matches. Changing the class to `init` helps, but only its owner can do that.
- For a property that the selected constructor takes, nothing can be lost: the constructor receives the value. A hidden private setter makes a difference only if the constructor also changes its argument.
  I would accept a missing setter for such properties and document that remainder, or at least say `init` in the message for them. It is a decision, not a defect. The refusal is safe.
- The same rule refuses a computed property (`FullName => ...`) of a class of another assembly. That refusal is right: it looks exactly like a private setter, and `[BsonIgnore]` solves it.

### Nits

- **Undetectable case, wording:** in a *reference assembly* a `private protected` hiding property disappears as well, not only an internal one. Projects that reference each other get reference assemblies by default. Reproduced ("lib private protected hides /ref").
- **Undetectable case, editor:** with a project reference, as in an editor, the case is visible and is refused, while the build accepts it. The other rules avoid this difference with `IsPrivateElsewhere`; `FindHidingMember` does not use it. It is harmless, and arguably useful.
- **`[assembly: Experimental("ID")]`:** the search for warnings stops at the type, so using a class of such an assembly gives error `ID` in the generated file. A `#pragma` in the model does not help, `NoWarn` in the project does.

## The questions

**1. B1 and B2.** Every shape of round 1 that lost data is refused now, in the build and with a project reference. New shapes: 40 kinds of hiding member, each in the class itself, one and two levels up, as nested and as annotated class
(200 cases); generic bases; overrides that are hidden and hidden members that are overridden; partly overridden accessors; covariant return types; explicit and default interface members; `protected`, `private protected` and `protected internal`
members and setters in the same and in another assembly; `InternalsVisibleTo`; constructors, attributes and members split over two assemblies. Of the 200 hiding cases, 36 stored or read something else in `254eab821` and 66 did not build; all of these are refused now. 55 are accepted and equal, and one is not valid C#.
No accepted shape loses a value or gives it to another member. The remaining differences are the documented ones of annotated classes (order, getter-only members) and the undetectable case. `fixes-out-new-shapes.txt`.

**2. The remaining gap.** Of the rules for hiding, it is the only one, with the `private protected` addition above. As a statement about members that generated code misses, it is not: see F1.
The other side is harmless as the author says: generated code stores one property more than runtime mapping, and reads documents of both. A constructor parameter of that name could also select another constructor.
The reason against a check at registration convinces me. The check needs non-public members through reflection, and trimming removes them. In a trimmed application runtime mapping itself would then no longer see the hiding property.
The case is very unlikely: somebody must hide a public property with `new`, with the same name and type, and make the new one internal.

**3. Too strict?** No, apart from F2. In 9,100 new random models 2,854 are refused. For 2,100 of them I also ran runtime mapping on the refused ones: of 667, runtime mapping itself throws for 532 (80 %), because it finds no constructor.
The other 135 are annotated classes with a getter-only `[BsonField]` or ID that nothing can fill (83), classes with nothing that can be read back (48), and duplicate field names, IDs or parameters (4). All are documented, and no ordinary class is among them. `fixes-out-refusal-reasons.txt`.
Compared with `254eab821`, none of 4,800 other random models is newly refused or changes. The newly refused fixed shapes are the hidden properties and two parameters that take the same property.
One hiding member is refused without need: a generic nested type of the same name (`class X<T>`). Not worth a change.

**4. M1 to M3, nits, older targets, language versions.**
- M1: the shapes that gave CS8604 now build for `netstandard2.0`, net481 and net6.0 with nullable and warnings as errors.
- M2: the constructor of runtime mapping is always used, and a computed property that it takes is stored. This is documented with an example.
- M3: all eight mutations of round 1 are noticed now, seven by tests and one by the compiler (round 1: two and one). Of nine new mutations of the new rules, tests notice seven, and the other two stop the build of the test models. `fixes-out-mutations.txt`.
- Obsolete and experimental constructors, setters, properties and types, derived attributes and overload priority behave as described. The enum error CS0308 on `netstandard2.0` still exists, as before.
- LDBSG001 and LDBSG002 are correct on all three older targets, also with an own `UnsafeAccessorAttribute`. 3,000 random models with C# 8 to 12: no warning in generated code.

**5. Random comparison and calls into the database.** 9,100 models with new seeds (7,000 on net8.0, 2,100 on net10.0): 6,222 equal, 2,854 refused, 24 not valid C#, **0 different**.
Constructors, getters, setters and init accessors that throw, read, write, update their own row, advance or dispose their own query, begin a transaction or checkpoint: 420 runs on net8.0 (Direct, legacy storage, Shared) and 140 on net10.0, 0 differences, no page left in use, the file opens again.
JIT, full trimming and Native AOT give the same output on net8.0 and net10.0.

**6. The merged result.** I compared ordinary and generated collections of records with constructed nested classes in 19 kinds of LINQ filter, with sorting, limits, indexes on nested fields, counting, `FindOne`, projections, updates, bulk inserts and generated IDs.
Every query ran twice and with three sets of captured values, so the translation cache was used. Compact and legacy storage, with and without stored nulls, net8.0 and net10.0. 2,012 comparisons per runtime.
The only differences are 72 projections: lists and anonymous types are refused as documented, and a scalar projection reads a missing `int` as 0 where runtime mapping throws `NullReferenceException`. The last one is the same in `7a5816802`. `integ/`, `fixes-out-linq-net8.txt`.
`LiteDB.AotTests`: 259 passed. `LiteDB.Tests` with filter Generated, LinqCache, DecoderParity, Mapper on net8.0: 644 passed.

## Not checked in this round

- Windows, macOS, ARM64, 32 bits, and running on .NET Framework.
- The rest of `LiteDB.Tests`, the fuzz targets and the guards.
- Allocation and timing.
- Other source generators than CommunityToolkit.Mvvm.
- Classes whose assembly is newer at run time than at build time. Generated code cannot know their new members. This applies to every generator of this kind.

---

# Check of 224406b78 and 23518341c

Only F1 and F2 were checked, not the work for package base classes. .NET SDK 10.0.400, runtimes 8.0.30 and 10.0.11, Linux x64. No benchmarks. Evidence: `r-perf-s8b-evidence/third/`.

**Verdict: changes needed, all small.** The comparison behind `LDBSG004` is right: no missed difference and no false alarm in 3,000 random models. But ordinary project settings turn it off without a message (N2).
F2 accepts classes for which generated code silently changes stored data (N1). I would not only document that.

## Findings, most severe first

### N1. F2: a hidden setter and a constructor that changes its argument change stored data

The class is in a referenced project, so the compiler gets a reference assembly:

```csharp
public class User
{
    public User(string name, string password) { Name = name; Password = Hash(password); }
    public string Name { get; private set; }
    public string Password { get; private set; }
    public void Rename(string name) => Name = name;
}
```

Read, `Rename("Ann")`, `Update`:

```
runtime   {"_id":1,"User":{"Name":"Ann","Password":"30C952FA"}}      unchanged
generated {"_id":1,"User":{"Name":"Ann","Password":"E0B19BC2"}}      the hash of the hash
```

- `docs/AOT.md` describes the difference, but not that reading and updating then damages the document. The build says nothing. In LiteDB 5 the same class works.
- A constructor that takes an argument and does not store it is in the same group: the value is lost. `Tags = tags ?? []` gives an empty list for a stored null.
- It is accepted even if the generator *knows* the setter exists (complete assembly, for example from a NuGet package).

**Recommendation: neither refuse nor only document. Call the setter if it exists.** An `UnsafeAccessor` for `set_Password` works without the compiler seeing the setter. If there is none, the call throws `MissingMethodException`, which means "no setter".
Tried with a reference assembly on net8.0 and net10.0, each on the ordinary runtime, trimmed and as Native AOT: with a setter it sets the value, without one it throws that exception (`f2/`).
The generated code would call it only where it already checks whether the property holds the argument, and remember a missing setter per property. The result is then that of runtime mapping, and immutable classes stay accepted.

If that is too much for this PR: refuse when `ReferencedTypes` finds the setter, and accept when it finds none. Only for a reference assembly, where nobody knows, accept and document it with the example above.
The same applies before .NET 8, where there is no `UnsafeAccessor`. Refusing everything unknown would refuse every immutable class of a referenced project again.

### N2. F1: common settings turn `LDBSG004` off, and the loss is silent again

Each of these builds with 0 errors and then loses `Title`:

| Setting | Likely? |
|---|---|
| `dotnet_analyzer_diagnostic.severity = none` or `= suggestion` in `.editorconfig` | Yes, used in many repositories to quiet analyzers in general |
| Class in a file with an `<auto-generated/>` header, or `generated_code = true` (T4 templates, scaffolding) | Rare, together with another generator |
| `NoWarn=LDBSG004` | On purpose |

The other three diagnostics suffer too, but there the mapping is missing and the program fails loudly. Two changes solve it, which I tried (`f1-suggested.diff`): `WellKnownDiagnosticTags.NotConfigurable` as a second tag, and
`GeneratedCodeAnalysisFlags.Analyze | ReportDiagnostics` instead of `None`. With them all rows above report the error. 149 generator tests pass. The price is that `NoWarn` no longer works for `LDBSG004`; I think that is right for data loss.

### N3. F1: starting the program or the tests in Visual Studio skips the check

For builds that Visual Studio starts itself (F5, Run Tests), the SDK skips all analyzers unless `TreatWarningsAsErrors` is set (`Microsoft.Managed.Core.targets`, `IsImplicitlyTriggeredBuild`). Reproduced with that property on the command line, not in Visual Studio:
0 errors, and the program that then ran stored the document without `Title`. The next ordinary build reports the error. No tag or flag changes this. The documentation needs it, see question 2.

### N4 (nit). A class whose properties all come from the toolkit gets no explanation

`[ObservableProperty] private int id; [ObservableProperty] private string? title;` and nothing else is an ordinary view model. No mapping is generated, so the only error is CS0234, "`Generated` does not exist in the namespace `LiteDB`". Nothing is lost,
but nobody will guess the reason. The message "it is missing, because ..." exists already. It is only not given when no class at all is mapped.

### N5 (nit). F2: inserting without an ID fails if the ID has a hidden setter

An annotated class with a base `Entity(int id)` and `Id { get; private set; }` in a referenced project: the ordinary mapper generates the ID and sets it, generated code throws "Cannot generate an auto ID for read-only member 'Id': it has no setter".
It is loud, but the documentation says "as with the ordinary mapper" for this case, and the message is wrong. The accessor of N1 would solve it too.

## The questions

**1. F1: can a member still get lost, are there false alarms?** Not by the comparison itself.
- 59 fixed cases: properties, fields, classes in up to three files, base classes added or extended, two levels up, classes inside classes, equal names in two namespaces, overrides, hiding, required members, constructors, partial properties whose
  generated part has `[BsonIgnore]`, `[BsonField]`, `[BsonId]` or `[BsonRef]`, and types that the other generator declares. Every one that changes the mapping gives an error. `out-other-generator-fixed.txt` marks five as SILENT; I looked at each:
  the added `sealed` and the protected override change the code but not the result, an `[Obsolete]` with its own ID gives its warning, and in two cases a class is annotated only by the other generator and has no mapping at all.
- 3,000 random models with some members moved to another generator. The check was exact: the generated code is compared with the code for the same members in the user's own files. 0 silent differences, 0 false alarms.
- No false alarm: 897 edits with one generator driver, as in an editor; a CommunityToolkit.Mvvm project with partial properties, commands, notifications and `[ObservableObject]` for net8.0, net10.0 and netstandard2.0; six incremental builds with changed classes.
  A wrong change in between is reported for each of the three targets, also in a repeated build.
- The packed package: the author's script passes and requires the error.

**2. The documented limits.** `RunAnalyzers=false` is acceptable and clear: who sets it switches off all diagnostics. `RunAnalyzersDuringBuild=false` does the same and is not named. "An editor may show the error only after a build" is true but too weak,
because it does not say that a started program or test run stores incomplete documents. I suggest: "Visual Studio skips the check when it builds only to start the program or the tests. Build explicitly, or set `OptimizeImplicitlyTriggeredBuild=false`, before you rely on it."

**3. F2.** 2,400 random classes of another assembly with hidden setters and constructor parameters, half with a reference assembly. None refused, none with a build problem.

| Class | Equal | Different |
|---|---|---|
| Plain: fields set by the constructor, no other logic | 1,345 | 0 |
| Hidden setter with effects, or a getter that changes, copies or throws (not both) | 554 | 0 |
| Constructor changes, replaces or ignores a value | 0 | 372 |
| A getter that changes or throws, or a copied list, **and** a hidden setter with effects | 31 | 42 |
| Visible setter of another property changes the value after the constructor | 25 | 2 |
| Constructor that only copies a list | 29 | 0 |

So the documented difference is not the only one. The last two kinds of difference are rare. The accessor of N1 covers them all. N5 is a further one. For the recommendation see N1.

**4. Reference assemblies.** The unreported hiding property gives a silent *difference*, not a loss:

```
runtime   {"_id":1,"H":{"T":"t"}}
generated {"_id":1,"H":{"_id":5,"T":"t","Secret":"s"}}
```

- Generated code stores the values of the base class that the hiding class wanted to keep out, the ID included. Every value that runtime mapping stores is there too, and both read both documents.
- Very unlikely: a class in a referenced project must hide a public property with `new`, same name and type, and make it internal. The compiler asks for the word `new`, so it does not happen by accident.
- Documenting it is enough. One half sentence should say that the hidden value is then stored. With `ProduceReferenceAssembly=false` the case is refused, as documented; I checked it.

## Also checked

- 2,800 new random models against runtime mapping: 1,916 equal, 877 refused, 7 not valid C#, 0 different. All shapes of the earlier rounds: no new difference beyond the documented ones for annotated classes. The complete assembly now decides correctly in every case that was refused only because of it.
- Not checked: Visual Studio and Rider themselves, Windows, macOS, ARM64, other generators than CommunityToolkit.Mvvm and the test generators.

# Check of 68f678597

`git diff 23518341c 68f678597`, checked in an own clone. The commit is not in the shared object store and on no remote; I took it, read only, from the author's clone (`scratchpad/split`, branch `s8b3`).
Evidence: `r-perf-s8b-evidence/fourth/`.

**Verdict: approve. 0 blocking, 0 minor, no real issue found.** N1, N2, N3 and N5 are fixed, N4 is documented. Three cheap suggestions, none needed for the merge.

## Cheap suggestions

**S1. Ask for the hidden setter before calling the getter, and remember the answer (`suggested.diff`).** For an immutable class behind a reference assembly there is no setter, but generated code still calls the getter and compares, for every document. Runtime mapping does neither.
Reading 200 documents: 200 additional getter calls; if that getter throws, 200 exceptions that are caught inside; if it returns a copy, one copy per document. The result is the same unless the getter has side effects.
A check of `isMissing...` alone is not enough: it is set only when a value differs, which never happens for an ordinary immutable class.
The diff replaces the wrapper by a `Has...()` that asks once per program, and reads `if (isStoredN && Has...())`. Result: 0 getter calls and 0 exceptions, with the JIT and with Native AOT, net8.0 and net10.0; the random models that differ go from 176 to 4 of 4,800 (two models, each on both runtimes).
310 of 315 tests in `LiteDB.AotTests` pass with it. The 5 others are cases of one test that counts `extern void Call\w+`, a name the diff removes.

**S2. `Register` throws and catches one exception per missing setter at every call**, for an annotated class whose base class is behind a reference assembly. Only visible to a program that creates many mappers, or in a debugger that stops at first-chance exceptions. The remembered answer in the diff of S1 should solve it too; I did not measure that.

**S3. Docs:** `[SuppressMessage]` that names the rule still hides `LDBSG004`. That is a good decision, but the docs list only what does not hide it.

## The questions

**1. The hidden setter is safe and right in every case I tried.** One program, compared with runtime mapping: setters that count before they touch the instance, a setter that never touches it, virtual, `internal`, `private protected` and `private init` setters, setters of a base class,
`DateTime`, `decimal`, `Guid`, `long?`, enum and list values, and missing setters.
- Same output on net8.0 and net10.0 with the JIT (tiered, not tiered, minimal optimization, without ReadyToRun), ReadyToRun, trimmed, Native AOT, and on Mono 8.0.30.
- The call without an entity never got into a setter: 0 setter calls, static state untouched.
- 16 threads at first use: one result, the right one.
- A setter that itself throws `MissingMethodException`, `NullReferenceException` or `InvalidOperationException` gives the same exception as runtime mapping, is called once, and works afterwards.
- Cost per document: with a setter, the getter call and the comparison that were there before. Without a setter, S1.
- F1/F2 of the third round again: the password hash stays as stored after read, rename and update; an insert without an ID generates one through the hidden setter.

**2. Random models agree, with new seeds.**

| Models | Runs | Different |
|---|---|---|
| Hidden setters, as members and as base classes, net8.0 and net10.0 | 4,800 | 0 |
| The same with setters that throw and getters with side effects | 4,800 | 176, all only by the additional getter call of S1 |
| General models | 3,500 (2,373 equal, 1,120 refused, 7 not valid C#) | 0 |
| Members made by another generator | 2,000 | 0 silent, 0 false alarms |
| Edits with one generator driver, as in an editor | 891 | 0 outdated, 0 false alarms |

The fixed shapes give the same as in the third round, also with a project reference as in an editor. `LiteDB.AotTests`: 315 of 315 pass.

**3. The report for classes that only another generator annotates is correct.** Such a class has no mapping, so using it through a generated collection failed at run time before.
It can newly stop a build only if the attribute was there without effect: no generated collection is used for the class. The same holds for `LDBSG001` to `LDBSG003` in files marked as generated, such as T4 output. The generator was never released, so no existing build is affected.
A correct CommunityToolkit.Mvvm project for net8.0, net10.0 and netstandard2.0 builds without errors.

**4. I found no untrue statement in the docs.** Checked by trying: `.editorconfig`, `NoWarn` and `#pragma` do not hide `LDBSG004`; `TreatWarningsAsErrors` and `OptimizeImplicitlyTriggeredBuild=false` bring it back in builds that an IDE starts itself;
the hidden ID and values are stored; a generated ID; and before .NET 8 a hidden setter is refused if the assembly shows it and accepted if it is a reference assembly.

## Not checked

Visual Studio and Rider themselves, Windows, macOS, ARM64, .NET Framework at run time, Mono AOT (iOS, Android, Blazor).
