# v6/review-fixes-generator

Base `origin/v6/fix-3208-lease-once` at `15992ab07`. Head `190ba5b80`, 6 commits. Scope after the owner's reduction: H1, M1 to M6 and M10 of pr-3184.
Dropped, not in the branch: L1 (except hidden members, see M2), L2 to L7, L12.

"Before" is `15992ab07`: the review's own tests (`Round1Pr3184Tests`) failed there for each finding below. The new permanent tests on that base:
93 of 276 fail (every test method named below, only for generated mapping; the reflection rows pass). Two shapes had to be left out there, because the base
does not compile them (`LDBSG003`): `IdOfBothNames` and `IdOfNearestBase`, the "related" part of M1.
"After" is this branch: `LiteDB.AotTests` 280 of 280 on net8.0.

## H1 – fixed (`9f3b93836`)
- Cause: the generated `Insert(T)` and `Upsert(T)` set the generated ID after the commit, and did not have the two checks of `LiteCollection`.
- Change: `CollectionOperations.WithGeneratedId` holds the code of `LiteCollection`. Both collections use it for single and batch writes.
  The setter runs before the commit, and an ID that cannot take the generated value is refused before the write.
- Test: `GeneratedCollectionParityTests.SingleWriteWhoseIdCannotBeSet_StoresNothing` (insert, upsert; generated, reflection).

## M1, M3, M10 – fixed (`ef16d8230`)
- Cause: the generator had its own ID rule. It left out `<MappedTypeName>Id`, dropped ignored members first, and did not treat `[BsonField("_id")]` as the ID.
- Change: `LiteDB/Client/Mapper/IdMemberRule.cs` is the one rule. The library and the generator compile the same file.
- `Employee { EmployeeId } : Person { PersonId }` no longer gets `LDBSG003`; `EmployeeId` is the ID, as in reflection.
- Tests: the shapes in `Models/MappingShapes.cs`, compared by `GeneratedMappingParityTests`.

## M2 – fixed by a diagnostic (`ef16d8230`)
- Change: a mapped base property that a `new` member hides gets `LDBSG002`. The message says to ignore or rename one of the two.
- A diagnostic and not silent dropping: reflection stores the hidden base property, so dropping it would give another document.
- Also closes the "members hidden by `new`" part of L1.
- Tests: `GeneratedModelRuleTests.HiddenProperty_IsRefusedUnlessItIsIgnored`.

## M4 – fixed (`692eee09c`)
- Cause: unchecked casts of `AsInt32`/`AsInt64`/`AsDouble`.
- Change: narrow types use `Convert`, like reflection. Enum numbers are checked. `ulong` stays unchecked, because it is stored as the `Int64` with the same bits.
  A failure is a `LiteException` that names the member. The scalar converter for query results has the same conversions.
- `int`, `long`, `double`, `decimal`: another BSON number is still read if it does not change. Reflection refuses it. This is documented in `docs/AOT.md`.
- New public type `GeneratedConversion`, called by generated code only. Its five markers are registered, and the `mapper` fuzz target got a `double` and a `decimal` member for them.
- Tests: `GeneratedMappingParityTests.GeneratedMapping_ReadsOddValuesLikeReflectionOrRefusesThem`, `GeneratedCollectionParityTests.ScalarResults_ConvertLikeTheMembers`.

## M5 – fixed (`8d9ce9c8d`)
- Change: `CollectionOperations.WithPaging` holds the copy that `LiteCollection.Find` made. Both use it.
- `FindOne(Query)` no longer adds a limit of 1. It takes the first result, like `LiteCollection`.
- Test: `GeneratedCollectionParityTests.Find_DoesNotChangeTheQueryOfTheCaller`.

## M6 – fixed (`39326217c`)
- Change: generated members and captured dictionaries in LINQ refuse keys that are one field, with the text of the reflection mapper.
- Test: `GeneratedCollectionParityTests.DictionaryKeysOfOneField_AreRefused`.

## Comparison test over model shapes (`190ba5b80`)
`GeneratedMappingParityTests` takes every annotated class of the test project, 16 mapper settings and 6 fill variants, and compares stored
documents and read objects with reflection in both directions. A second test reads values of the wrong type or range.

New differences, medium, fixed:
- An attribute class derived from `BsonIgnore`, `BsonId`, `BsonField` or `BsonRef` was not seen, so an ignored value was stored or another ID was chosen.
  Derived from ignore and ref: counts like its base. Derived from ID and field: `LDBSG002`, because the values are not known at compile time.
- Silent changes when reading: 1.5 as `int` gave 2, "xy" as `char` gave 'x', another type as `byte[]` gave null. Same consequence and same fix as M4.

New differences, low, not fixed (for the issue):
- Stored null for a non-nullable property keeps the initial value; reflection throws. `Select`, `Min` and `Max` give the default value for null.
- Fields are written base class first; reflection writes the derived class first.
- `[BsonField("a", Name = "b")]` and `[BsonField("")]` give other field names.
- A class with a non-public parameterless constructor and a public one with parameters is constructed differently.
- A base class in another assembly: a property with a non-public setter is treated as computed and left out.
- A stored value of the wrong type for a list or dictionary member gives `NullReferenceException` instead of `LiteException`.
- The depth limit of dictionaries is one level off, and the exception is `InvalidOperationException` instead of `LiteException`.
- Members added by other source generators are not seen (#3209 reports them with `LDBSG004`).
- Not from this PR: an `_id` such as 1e300 after an integer auto ID throws `OverflowException` in `Engine/Sequence.cs`.

## What #3209 must take over
- Its ID selection (`TrySelectId`, `NestedModelAnalyzer.SelectId`) → `IdMemberRule`, with `[BsonField("_id")]` as ID.
- Its unchecked conversions (`GeneratedReadEmitter`, fallbacks in `GeneratedDocumentReader`, scalar converter) → `GeneratedConversion`.
- Single writes and paging → `CollectionOperations`. Keep the duplicate-key check; it already has the same text.
- Its own rules for hidden members and derived attributes can replace the smaller ones here; the messages are the same.
- `GeneratedMappingParityTests` should run over its nested models too; it finds annotated classes by itself.

## Checks
- `LiteDB.AotTests`, Release, net8.0: 280 of 280. Run on the working tree that the six commits give; the commits were not built one by one.
- `LiteDB.Tests` net8.0, complete, local, `scripts/run-ci-tests.ps1 -PartitionSuite`: 45 of 45 partitions, 9,504 results passed, 24 skipped, 0 failed
  (the two guard tests run in every partition and are counted each time).
  An earlier run with plain `dotnet test` was cut off at the 300 s session limit after 949 passed tests and does not count.
- `LiteDB.Tests` net10.0, complete, hosted run 51673626799: `RESULT net10.0 ubuntu-latest: 9438 cases of 3932 methods, 9414 passed, 0 failed, 24 skipped`,
  methods without a result: 0.
- net481, Windows, hosted run 51648054794: namespaces `Mapper`, `Database`, `Issues`: 2,258 tests, 0 failed, 6 skipped. Not the complete suite.
- Native AOT, Linux x64, same run: feature comparison on net8.0 and net10.0 and the packaged generator consumer (net8.0) pass, no trim or AOT diagnostics.
- `LiteDB` builds for netstandard2.0, net8.0 and net10.0 with 0 errors.
- Fuzz target `mapper`, seed 3184, 400 cases: pass. All five new markers are hit (369 to 2,310 times).
- Guards with `--base 15992ab07`: csharp size, contracts, coverage regression, fault points, reachability pass.

## Not verified
- `LiteDB.AotTests` on Windows, macOS or as Native AOT. The new comparison test runs under the JIT only.
- `validate-aot-test-suite.sh` (the complete suite as Native AOT).
- Allocations and speed of `GeneratedConversion.Read` (a `try` and a cached static delegate for each scalar member). No benchmark on this machine by rule.
