# PR #3189, focus area B (source and binary compatibility with 5.0.21) — Opus reviewer

Head bce0a5431, top 67b60845d. All results below were produced with a LiteDB built from the **top** (net10.0 build;
the netstandard2.0 build gave the same results) against the NuGet package 5.0.21. The cited lines are the same at
head and top. The public API of head and top is identical.

Every finding comes from the code below this PR (dev line and earlier phases), not from this PR's own diff. They are
reported here because this PR's subject is 5.0.21 compatibility, and none is in `docs/migration-v6.md` or
`docs/release-notes.md`.

## Findings

### 1. LINQ on the length of a date difference silently matches the wrong rows; `DeleteMany` deletes everything
- **Severity: high** (wrong result, and data loss with `DeleteMany`, from an ordinary-looking query)
- Where: `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.cs:122-134` (`TranslateMember`, last branch), same at the top.
- Steps: a collection with one document created 100 days ago and one created yesterday.
  `col.DeleteMany(x => (DateTime.Now - x.Created).TotalDays < 30)`
- Result in v6: both documents are deleted, also the 100-day-old one. Expected: only the newer one, or the refusal of 5.0.21.

| Query | 5.0.21 | v6 | Correct |
|---|---|---|---|
| `Find(x => (DateTime.Now - x.Created).TotalDays > 30)` | `NotSupportedException` | no rows | 1 |
| `Find(x => (DateTime.Now - x.Created).TotalDays < 30)` | `NotSupportedException` | 1, 2 | 2 |
| same with a captured `now` | `TargetException` | 1, 2 | 2 |
| `(DateTime.UtcNow - x.Created).Days < 30` | `NotSupportedException` | 1, 2 | 2 |
| `DeleteMany(... TotalDays < 30)` | `NotSupportedException` | 2 deleted, 0 left | 1 deleted |
| `Select(x => new { D = (DateTime.Now - x.Created).TotalDays })` | `NotSupportedException` | `D = 0` for all | 100, 1 |

- Cause: `$.a - $.b` of two dates is `null` in BSON arithmetic. `TimeSpan` has no type resolver, so `TranslateMember`
  builds a path step `TotalDays` on that null. The value is null, and null sorts below every number, so `<` is always
  true and `>` always false. 5.0.21 built text, `($.D - $.E).TotalDays`, which its parser rejected, so the query threw.
  v6 builds the node directly (`Member(parent, name, ...)`) and that safety is gone.
- Not new: `x.Ts.TotalHours > 1` on a stored `TimeSpan` member, and `x.D - x.E > TimeSpan.FromDays(2)`, are silently
  wrong in 5.0.21 too. The fix can cover them.
- Confidence: reproduced (5.0.21 and v6 side by side).
- Fix: in the last branch of `TranslateMember`, throw `Unsupported(node, node.Member.Name)` when the parent is not a
  document path (a computed value has no members), and for any member of `TimeSpan`. Refusing `DateTime - DateTime`
  in the binary translation would also stop the comparison with a `TimeSpan`.

### 2. A range on a nullable date with `DateTime.Now` no longer uses its index, and returns rows in another order
- **Severity: medium**
- Where: `LiteDB/Client/Mapper/Linq/LinqComparisonTranslator.cs:20-29`, same at the top.
- Steps: `DateTime? End` with `EnsureIndex(x => x.End)`, then `x => x.End > DateTime.Now.AddDays(-7)`,
  `x.End > DateTime.UtcNow` or `x.End >= new DateTime(2020, 1, 1)`.
- Result (`GetPlan()`, 2000 documents):
  - 5.0.21: `INDEX SCAN(End > {"$date":...})`, cost 20
  - v6: `FULL INDEX SCAN(_id)`, cost 100: every document is read
- The order also changes, so queries without an `OrderBy` return other documents. Five documents, `End` descending by
  id: `FindOne(x => x.End > DateTime.Now)` gives `_id` 5 in 5.0.21 and 1 in v6; `Find(..., 0, 2)` gives 5,4 and 1,2.
- A captured variable (`var now = DateTime.Now; x.End > now`), a non-nullable member and `x.End.Value > DateTime.Now`
  still use the index. So the most usual way to write "not yet expired" is the slow one.
- Cause: when an operand is not a plain path or parameter, the comparison becomes
  `LIFTED_COMPARE($.End, NOW(), ">", false) = true`, which the planner cannot match to an index. `shared-query-ir.md`
  says computed operands are evaluated once, but not that the index is lost.
- Confidence: reproduced.
- Fix: only the side that contains the document member has to be repeatable. When one side is a path and the other side
  does not read the document, emit `path != null AND path > value`. This evaluates the computed side once per use as in
  5.0.21, and a null computed side can be handled by the guard only when its type is nullable. Otherwise document it
  with the workaround (capture the value first).

### 3. `Query.ToSQL` writes `WHERE` after `ORDER BY`, `LIMIT`, `GROUP BY`: the SQL cannot be executed
- **Severity: medium**
- Where: `LiteDB/Engine/Query/Query.cs:119-147`, same at the top. Since the vector work (66ec615a1).
- Steps: `var q = Query.All("_id", Query.Descending); q.Where.Add(Query.EQ("A", 1)); q.Limit = 5; db.Execute(q.ToSQL("c"))`
- 5.0.21: `SELECT $ FROM c WHERE $.A=1 ORDER BY $._id DESC LIMIT 5`, runs, 1 row.
- v6: `SELECT $ FROM c ORDER BY $._id DESC LIMIT 5 WHERE $.A=1` →
  `LiteException 203: Unexpected token WHERE in position 45`. With `GROUP BY` the same (position 37).
- The method's own comment gives the right order. The `sql` field of `$open_cursors` has the same wrong text. The tests
  that execute `ToSQL` output (`Issue2807Parameters_Tests`) have only a `WHERE`, so they do not see it.
- Confidence: reproduced.
- Fix: move the whole `HasVectorFilter` / `Where` block back between `INCLUDE` and `GROUP BY`; add a test that executes
  the output of a query with all clauses.

### 4. `JsonReader` can no longer read several documents from one reader, and trailing text throws; not documented
- **Severity: medium**
- Where: `LiteDB/Document/Json/JsonReader.cs:25-26, 43`, same at the top. Since #2951.
- Steps: read a JSON-lines file with one public `JsonReader`:
  `var r = new JsonReader(reader); while (!(v = r.Deserialize()).IsNull) col.Insert(v.AsDocument);`
- 5.0.21: `{a:1}\n{a:2}\n{a:3}` gives 3 documents, then `Null` at the end.
  v6: the first call throws `LiteException 203: Unexpected token { in position 6`. No document can be read.
- `JsonSerializer.Deserialize("{a:1};")` and `"{a:1},"` returned the document in 5.0.21; now they throw 203. Strings are
  stricter too: an unknown escape such as `\q` was dropped and now throws `FormatException`.
- A strict parser is a fair choice for `JsonSerializer.Deserialize(string)`. For `JsonReader`, whose `Deserialize()`
  could be called again, it removes a working use, and nothing tells the user.
- Confidence: reproduced.
- Fix: do the end-of-input check in `JsonSerializer.Deserialize`, not in the public `JsonReader` constructor; list the
  stricter parsing in the release notes and the migration table.

### 5. The new `%` operator on `BsonValue` breaks two shapes that compiled against 5.0.21; not documented
- **Severity: low**
- Where: `LiteDB/Document/BsonValue.cs:528`, same at the top.
- In 5.0.21 `doc["x"] % 2` converted to `int` and gave an `int`. v6 gives a `BsonValue`.
  - `Console.WriteLine(doc["x"] % 2)` → CS0121 (ambiguous call)
  - `switch (doc["x"] % 3) { case 2: ... }` → CS9135
- `doc["x"] % 2 == 1` and `int r = doc["x"] % 2` still compile and mean the same. Int64 and Double operands, which threw
  `InvalidCastException`, now work.
- Confidence: reproduced (compiled against both).
- Fix: one row in the API table: `doc["x"].AsInt32 % 2`.

### 6. An empty part in a connection string (`filename=a.db;;password=x`) now throws; not documented
- **Severity: low**
- 5.0.21 stopped at the empty part and ignored the rest without a word (this one opened without its password). v6 throws
  `FormatException: Expected '=' after a connection option name.` Refusing is right, but the application fails at start
  and `docs/connection-string-parsing.md` does not mention it. The message does not say that the cause is an empty part.
- Confidence: reproduced.
- Fix: one line in the document; or name the empty option in the message.

## Already gone at the top
Nothing; I found no defect at the head that the top removes.

## Checked and found good
- **Public API**: dumped with Mono.Cecil (types, members, parameter names, defaults, constants, constraints, interfaces,
  attributes) for 5.0.21 and for head and top, net8.0, net10.0 and netstandard2.0. The members that are gone or
  changed are the ones in the migration guide, no more: `BsonMapper.ResolveCollectionName`, `BuildAddEntityMapper`,
  `Collation.Compare(rigth)`, the `AesStream` and `EntityMapper` constructors, `ILiteQueryable.Select`,
  `Query.OrderBy/Order`. No enum value or error code of 5.0.21 changed. Public key token is `4ee40123013c9f27`.
- **Source**: a program with about 60 typical shapes (own `ILiteDatabase`, `IBsonDataReader`, `BsonMapper` and
  `LiteDatabase` subclasses, repository calls with arrays, lists, lazy sequences and collection expressions, extension
  methods on `ILiteQueryable`, conversions of `BsonValue`, ternaries over `Select`, direct `LiteEngine` use) compiles
  unchanged on both v6 builds and prints the same, apart from finding 5 and better results. Ambiguous calls such as
  `new BsonValue(null)` or `repo.Insert<Item>(null)` were already ambiguous in 5.0.21.
- **Binary**: the programs compiled against 5.0.21 and run with the v6 assembly fail only at
  `ILiteQueryable.Select` and `BsonMapper.ResolveCollectionName`, as documented.
- **Mapper**: about 110 CLR types serialized and read back on both versions, seven mapper configurations, custom types,
  `DbRef`, constructors, late registration on `Global`. Documents of 36 member types written by 5.0.21 read back the
  same in v6 (byte-enum arrays, dictionary keys, `ulong`, `DateTimeOffset`, value types). Differences are improvements
  or documented (221, invariant keys). Public fields of structs and tuples, which 5.0.21 dropped, are now stored.
- **LINQ, expressions, SQL, connection strings**: about 150 predicates, 50 projections, 240 expressions, 90 SQL
  commands and 65 connection strings on both versions. Differences are findings 1, 2, 4, 6, documented changes, other exception types
  for unsupported LINQ, or fixes.

## Read / not read / could not check
- Read: migration guide, connection-string and repository-overload documents in full; release notes only the LINQ and
  API sections; decisions D-34 to D-37; `ConnectionString`, `Query`, `JsonReader`, `Index` (client and engine) and the
  LINQ translator in the parts above.
- Not read: the storage, Shared, legacy-conversion and CI parts of the PR's diff (other focus areas), and the tests of
  the PR line by line.
- Could not check: .NET Framework (binding redirects, `System.Buffers`), Windows, the packed `.nupkg` and its assembly
  version (local builds are 0.0.0.0), Moq and NSubstitute behaviour, F# and VB callers.
- The comparison programs are outside the repository; no test was added to the worktree.
