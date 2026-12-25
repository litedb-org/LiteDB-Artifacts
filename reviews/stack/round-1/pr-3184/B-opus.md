# PR #3184, focus B (source generator, thread safety of the mapper) — Opus 5.6, round 1

Head b4bd009b5, top 67b60845d (#3210). `LiteDB.SourceGenerator/` and `GeneratedLiteCollection.cs` are byte-identical
at head and top, so every code `file:line` below holds for both. Findings: 0 critical, 1 high, 2 medium, 3 low.

"Reflection" = `GetCollection<T>` on the same model, same mapper, same database, in the same test run.

---

## B1. A generated `Insert`/`Upsert` commits before it copies the new id back: an unset string id throws, leaves a document with an ObjectId id behind, and from then on every `FindAll` of that collection throws
- **Severity:** high (one forgotten id makes the typed collection unreadable until the document is removed through the BsonDocument API;
  the call reported failure, so nobody expects a stored document). Medium if one counts the unset id as pure misuse.
- **Where:** `LiteDB/Client/Database/GeneratedLiteCollection.cs:46-63` (`Insert(T)`, setter at `:59`) and `Upsert(T)` (setter at `:164`);
  the guard is missing in `RemoveEmptyId`.
- **Steps:** `[BsonSourceGenerated] sealed class StrId { public string? Id {get;set;} public string A {get;set;} }`, then
  `db.GetGeneratedCollection<StrId>("s").Insert(new StrId { A = "x" })`. Id is null; `""` or blanks do the same, because the default mapper turns them into null.
- **Wrong result:** `InvalidCastException: Unable to cast object of type 'LiteDB.ObjectId' to type 'System.String'`, and the document
  **is stored** as `{"_id":{"$oid":"..."},"A":"x"}`. A retry stores one more. Afterwards `FindAll()` and every query that returns such a document
  throw the same `InvalidCastException`, because the generated reader casts `_id` with `AsString`.
- **Expected:** as reflection: `LiteException: Data type System.String is not assignable from data type LiteDB.ObjectId`, nothing stored,
  collection still readable. `Collections/Insert.cs:75-117` has both guards: the type check before the write, and the setter call inside the
  enumeration ("The engine resumes enumeration before committing, so setter failures roll back the transaction"). The generated bulk
  paths (`SerializeForInsert`) roll back correctly; only the two single-entity methods do not.
- **Evidence (reproduced, at head and at 67b60845d):**
  ```
  reflection  insert: LiteException: Data type System.String is not assignable ...   stored: (nothing)   FindAll: 1 (the good document)
  generated   insert: InvalidCastException ...   stored: {"_id":{"$oid":"6b2d..19"},"A":"x"}
              FindAll: InvalidCastException ... | Find(x => x.A == "x"): InvalidCastException ...
  generated   upsert: InvalidCastException ...   one more document stored
  generated   InsertBulk: InvalidCastException, nothing added
  ```
  By the code, the same holds for other nullable id types that `ResolveAutoId` maps to ObjectId (`DateTime?`, `short?`, `byte[]`); not run.
- **Confidence:** reproduced
- **Fix:** let `Insert(T)`/`Upsert(T)` pass `SerializeForInsert(new[] { entity }, options)` to the engine, so the setter runs before the commit,
  and add the two guards of `LiteCollection.RemoveDocId` (setter missing; id type not assignable from ObjectId) to `RemoveEmptyId`.

## B2. `[BsonIgnore]` on a property that hides an inherited one is not honoured: the ignored value is written to the file
- **Severity:** medium (data the user excluded, for example a password, is stored; no diagnostic)
- **Where:** `LiteDB.SourceGenerator/Analysis/BsonModelAnalyzer.cs:75-78` (the ignored property is skipped before its name is recorded in
  `memberNames`, `:103`) and `:195-226` (`GetSelectedProperties` removes overridden, but not hidden, base properties).
- **Steps:** the usual way to exclude a property of a base class that one cannot annotate:
  ```csharp
  public class HBase { public int Id {get;set;} public string Secret {get;set;} public string Other {get;set;} }
  [BsonSourceGenerated] public sealed class HM : HBase
  { [BsonIgnore] public new string Secret { get => base.Secret; set => base.Secret = value; } }
  ```
  Insert `{ Id = 1, Secret = "s3cret", Other = "o" }`.
- **Wrong result:** stored `{"_id":1,"Secret":"s3cret","Other":"o"}`. The base property stays selected, and the emitted `entity.Secret`
  binds to the *derived, ignored* property. No LDBSG diagnostic, no compiler warning.
- **Expected:** reflection stores `{"_id":1,"Other":"o"}`. docs/AOT.md:111 (`:113` at the top) says `[BsonIgnore]` is supported on inherited and direct properties.
- **Evidence:** run above, both lines from one test. **Confidence:** reproduced
- **Fix:** in `GetSelectedProperties`, drop a base property when a more derived level declares a member with the same name (what
  `Type.GetProperties` does for the same signature), or report LDBSG003 for any hidden mapped property, ignored or not.
  The same change removes the `new`-hidden half of B4.

## B3. `[BsonField("_id")]` is accepted as the id but gets no auto-id and no setter
- **Severity:** medium (uncommon way to name the id, but it works in reflection and is accepted without a diagnostic)
- **Where:** `Analysis/BsonModelAnalyzer.cs:137-179` (only `[BsonId]` and the naming conventions set `IsId`), `Emission/GeneratedMappingsEmitter.cs:219,225`
  (`AutoId`/`Setter` only for `IsId`), `GeneratedLiteCollection.cs:44,59,135,164` (`_id` is found by field name, `_id.Setter` used unchecked).
- **Steps and results** for `sealed class FieldId { [BsonField("_id")] public int Key {get;set;} public string A {get;set;} }`:

  | Call | Reflection | Generated |
  |---|---|---|
  | insert two new objects, Key = 0 | stored with ids 1 and 2, `Key` set | first stored with id 0; second: `Cannot insert duplicate key in unique index '_id'` |
  | `GetGeneratedCollection<FieldId>("c", BsonAutoId.Int32)`, insert | id 1, `Key` = 1 | `NullReferenceException`, **but the document is stored** with id 1 |
  | `ObjectId Key`, insert, then `Update` of the same object | works | insert succeeds, `Key` stays null, update throws `Invalid BSON data type 'Null' on field '_id'` |

- **Confidence:** reproduced
- **Fix:** treat the member whose effective field name is `_id` as the id when there is no `[BsonId]`/conventional id (`IsId = true`), or report LDBSG003.

## B4. Accepted models whose generated file does not compile, instead of an LDBSG diagnostic
- **Severity:** low (build error, no wrong data), but `required` is everyday C# 11 and one such model breaks the generated file for the whole assembly
- **Where:** `Analysis/BsonModelAnalyzer.cs:26-128`
- **Evidence (reproduced):** each source compiles alone, the analyzer reports nothing, then the generator output fails:

  | Input | Error in `LiteDbGeneratedMappings.g.cs` |
  |---|---|
  | `public required string Name {get;set;}` (own or inherited, also a `required` field) without `[SetsRequiredMembers]` | CS9035 |
  | `[BsonSourceGenerated] file sealed class M` (Roslyn reports `file` types as internal); property typed with a `file enum` | CS0400 |
  | base `Name {get;set;}` hidden by `new string Name => ...` (computed) | CS0200 |
  | base `Name` hidden by a `new` field, a `new` method, or an ignored `new` property of another type | CS1061, CS0029, CS0837 |
  | `[Obsolete("..", true)]` property or constructor; `[Experimental]` type | CS0619 / the experimental id |

  Expected per docs/AOT.md ("Unsupported annotated shapes produce an **error** diagnostic") and :111 (hidden members give LDBSG003).
  The message points into a file the user did not write.
- **Confidence:** reproduced
- **Fix:** reject `required` members without `[SetsRequiredMembers]` (or emit `new T { Name = default! }`), `IsFileLocal` types and
  hidden members (see B2) with LDBSG001/002/003; document the rest.

## B5. The generated file raises compiler warnings, which breaks `TreatWarningsAsErrors` builds
- **Severity:** low
- **Where:** `Emission/GeneratedMappingsEmitter.cs:20-21`: the header is `#nullable enable` without any `#pragma warning disable`.
- **Evidence (reproduced):** `Dictionary<string, object>` (not `object?`) gives CS8620; `List<string?>` gives CS8619; a property or type marked
  `[Obsolete("...")]` gives CS0618 for each use. All models are accepted and map correctly. AOT.md:59 itself recommends
  `TreatWarningsAsErrors`; then the build fails in a file the user cannot edit, and an `#pragma` at the model does not help.
  The repo does not see it because its own projects promote only CS8619 and have no such model.
- **Confidence:** reproduced (warnings); the promotion to errors is standard compiler behaviour
- **Fix:** emit `#pragma warning disable` for CS0612, CS0618, CS8600-CS8604, CS8619, CS8620 (or all) after the header.

## B6. An unsupported model in a file the compiler regards as generated gets no diagnostic and is silently left out
- **Severity:** low
- **Where:** `LiteDB.SourceGenerator/BsonSourceGenerationAnalyzer.cs:21` (`GeneratedCodeAnalysisFlags.None`), while `BsonSourceGenerator.cs:21-29`
  processes such files and drops models that fail the analysis without a word.
- **Steps:** a scaffolded or T4 model file (`*.g.cs`, `*.Designer.cs`, or an `<auto-generated>` header) with `[BsonSourceGenerated] public class M` (not sealed).
- **Wrong result:** no LDBSG001 and no map. The build is green; `GetGeneratedCollection<M>` throws "No source-generated entity mapper is registered"
  at run time. The same source in `User.cs` reports LDBSG001. AOT.md promises an error diagnostic for every unsupported annotated shape.
- **Confidence:** reproduced (`User.g.cs`, unsealed class: 0 generated files, 0 diagnostics)
- **Fix:** `ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics)`.

---

## Already gone at the top
- The mapper clone for databases opened without a mapper (`BsonMapper.Clone`, a possible race between cloning Global and configuring it) is removed at the top (D-35).

## Checked and found in order
- About 65 model shapes through generator + compiler + analyzer. Correct code: keywords as type/namespace/member names, contextual names (`value`, `field`, `entity`,
  `document`), equal short names in several namespaces, names differing only in case, user namespaces ending in `LiteDB`/`System`, partial classes,
  enums nested in the model or in a generic type, all nullable forms, `#nullable disable`, records with and without base record, escaped field names, internal
  constructors. Clear LDBSG diagnostic: nested, generic, abstract, unsealed, private constructor, positional record, private/static/indexed/init-only/protected-set
  properties, unsupported types, duplicate field names or ids.
- Language version: C# 9 and later compile. C# 7.3 and 8 do not (CS8370/CS8400), without an LDBSG message; .NET 8+ projects, the documented minimum, default to C# 12.
- Incrementality: the pipeline carries value-equal descriptors only, no symbols, syntax or locations.
- Several assemblies: internal class per assembly plus public wrapper, as documented.
- Thread safety, by reading: generated entities, execution maps and converters are ConcurrentDictionaries; maps are immutable after `Register`; generated collections
  hold no mutable state; generated LINQ bypasses the shared expression cache, so generated and reflection field names cannot mix; the grouping plumbing no longer
  counts as a user registration; the lock-free publication in `GetEntityMapper` is unchanged by this PR.
- Thread safety, by test: 100 rounds, 8 threads released together, two databases on one fresh mapper, each doing first use of the generated collection, the
  reflection collection, LINQ and FileStorage: no error, right counts (at head and at top).

## Read / not read
- Read: all of `LiteDB.SourceGenerator/`; `BsonMapper.GeneratedExecution/GetEntityMapper/Clone/Grouping`, `GeneratedEntityMap`, `GeneratedScalarConverter`,
  `EntityMapper`, `GeneratedLiteCollection`, the diffs of `LiteQueryable`, LINQ translator/cache and expression compiler, `LiteFileInfoMapping`,
  `GeneratorDiagnosticTests`, `docs/SourceGeneratorPackage.md`, the mapping part of `docs/AOT.md`, the package-consumer script.
- Not read: the path fence / admission / lock file changes, iOS and Unity projects, AOT test host, smoke tests, workflows, most of `LiteDB.AotTests`.
- Not checked: the NuGet package was not built or consumed here (script read only); no SDK 8 on this machine, so the oldest supported compiler was tested only as
  the Roslyn 4.8 library that the tests reference; nothing was published as Native AOT; no Windows.
- Side effect: the first build here used `flock` without `-o`; all later runs used `-o`. Test files and bin/obj were removed from the worktree.
