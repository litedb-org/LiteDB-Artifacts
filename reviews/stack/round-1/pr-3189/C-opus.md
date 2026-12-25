# PR 3189, focus area C (run-time behaviour against 5.0.21), Opus

Base `aab7f42c2`, head `bce0a5431`, top = head merged with `67b60845d` (#3210).

Method: one console program, built three times (NuGet 5.0.21, head, top; Release, net8.0, Linux, `TZ=Europe/Vienna`),
same scenarios, outputs compared. The output of head and top was the same in every scenario, so **every finding below
exists at head and at top**. The source files named have the same line numbers at both unless noted.

| # | Severity | Title |
|---|---|---|
| 1 | high | LINQ `x.At.Date` against `.Date` of a UTC value selects (and `DeleteMany` deletes) the wrong documents when the host is not in UTC |
| 2 | medium | A pragma value of the wrong type closes the engine for every connection of the process |
| 3 | low | `Rebuild` without a password now keeps the encryption, and no document says so |
| 4 | low | Docs: "a missing file opened read-only throws 101" is wrong for `connection=shared` |
| 5 | low | Docs: "`price >= 19.99` does not return a stored `19.99m`" is false |
| 6 | low | Docs: a `ulong` of 2^63 or more in a `BsonValue` becomes negative; the docs say "Nothing, unless you test the type" |
| 7 | low | Four visible differences are in no document |

---

## 1. LINQ `x.At.Date` against `.Date` of a UTC value selects (and `DeleteMany` deletes) the wrong documents when the host is not in UTC

- **Severity:** high. Wrong results in ordinary use; with `DeleteMany`/`UpdateMany` the wrong documents are changed.
  5.0.21 gave the right answer, so an application breaks by recompiling only.
- **Where:** `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.cs:106-110` (head and top); counterpart
  `LiteDB/Client/Mapper/Linq/TypeResolver/DateTimeResolver.cs:57`.
- **Steps** (host in Europe/Vienna):

```csharp
db.UtcDate = true;                          // false gives the same result
var c = db.GetCollection<Ev>("e");          // class Ev { int Id; DateTime At; }
for (int i = 0; i < 5; i++)                 // 10, 11, 12, 13, 14 March, 12:00 UTC
    c.Insert(new Ev { Id = i + 1, At = new DateTime(2024,3,10,12,0,0,DateTimeKind.Utc).AddDays(i) });
var cutoff = new DateTime(2024,3,12,5,0,0,DateTimeKind.Utc);
c.DeleteMany(x => x.At.Date < cutoff.Date);
c.Find(x => x.At.Date >= cutoff.Date);
c.Find(x => x.At.Date == cutoff.Date);
```

| | C# on the objects | 5.0.21 | head and top |
|---|---|---|---|
| `DeleteMany(… < …)` | 2 (ids 1, 2) | 2 | **3 (ids 1, 2, 3)** |
| `>=` afterwards | 3, 4, 5 | 3, 4, 5 | **4, 5** |
| `==` | 3 | 3 | **empty** (also when id 3 was not deleted) |

- **Expected:** as 5.0.21 and C#.
- **Evidence:** reproduced; also with `UtcDate=false`, with `x.MaybeAt.Value.Date` (`DateTime?`), and with
  `var now = DateTime.UtcNow; … == now.Date`. Not affected: `Local` and `Unspecified` values, `DateTime.UtcNow.Date`
  written inside the lambda, `DateTime.Today`.
  Generated expressions:
  - 5.0.21: `DATETIME(YEAR($.At),MONTH($.At),DAY($.At))=DATETIME(YEAR(@p0),MONTH(@p1),DAY(@p2))`
  - v6: `DATETIME(YEAR($.At),MONTH($.At),DAY($.At))=@p0`

  The left side builds a midnight without a kind, which counts as local. In 5.0.21 the right side was built the same way.
  v6 computes the captured `.Date` on the client, which gives a **UTC** midnight; the two differ by the host's offset.
  East of UTC the day of the cutoff moves below it (`<`, `>=`, `==` wrong). West of UTC it moves above it
  (`>`, `<=`, `==` wrong; run with `TZ=America/New_York`: `>` returns 3, 4, 5 and `<=` returns 1, 2). On a UTC host, as in CI, nothing is visible.
  The test that covers this code, `LiteDB.Tests/Mapper/LinqCacheRebinding_Tests.cs:115`, uses `Local` values only and
  never compares with a stored `.Date`. No document mentions the change.
- **Confidence:** reproduced.
- **Fix:** in this branch, bind a closed `.Date` with kind `Utc` as `DateTime.SpecifyKind(date, DateTimeKind.Unspecified)`,
  so that it is the same value `DATETIME(y,m,d)` gives; keep `Local` values as they are now. Add a test with a UTC value
  that sets a non-UTC time zone and compares `==`, `<`, `>` with the compiled lambda. Do this only where the other
  side of the comparison is itself a `.Date` expression: for a plain member (`x.At >= utc.Date`) the UTC midnight of v6 is
  the correct value, and 5.0.21 was wrong there (run: 5.0.21 returned 5 documents, C# and v6 return 3).

## 2. A pragma value of the wrong type closes the engine for every connection of the process

- **Severity:** medium. One wrong call, which 5.0.21 answered with an exception only, stops the database for all
  `LiteDatabase` objects of the process on that file until they are closed and opened again. No data is lost.
- **Where:** `LiteDB/Engine/Engine/Pragma.cs:35-47`; the validators in `LiteDB/Engine/EnginePragmas.cs` (USER_VERSION and
  UTC_DATE have empty ones; TIMEOUT and CHECKPOINT compare the value but do not check its type); the engine is closed in
  `LiteDB/Engine/EngineState.cs:285`.
- **Steps:** Direct (also `:memory:`):

```csharp
using var a = new LiteDatabase(file); using var b = new LiteDatabase(file);
try { a.Execute("PRAGMA UTC_DATE = 1"); } catch (InvalidCastException) { }
b.GetCollection("p").Count();
```

- **Wrong result:** `LiteException` 137 "Engine closed after a transaction completion failure…" from `a` and from `b`, on
  every later call. **Expected (5.0.21):** the first call throws the same `InvalidCastException`, the next calls work.
- **Evidence:** reproduced with `UTC_DATE` = `1`, `"true"`; `TIMEOUT` = `"60s"`, `99999999999L`; `USER_VERSION` = `"v2"`,
  `99999999999L`; `CHECKPOINT` = `"x"`. Not affected: `LIMIT_SIZE`, `connection=shared`. The comment at `Pragma.cs:35`
  states the rule ("User input errors must be raised before transaction completion"); the conversion `v.AsInt32` /
  `v.AsBoolean` in `Set` breaks it, because it first runs in the commit callback.
- **Confidence:** reproduced.
- **Fix:** convert the value in `EnginePragmas.Validate`, before the transaction (for example run the same `AsInt32`,
  `AsInt64`, `AsBoolean` conversion there and throw what it throws).

## 3. `Rebuild` without a password now keeps the encryption, and no document says so

- **Severity:** low (documentation). The new behaviour is the safer one.
- **Where:** `LiteDB/Engine/Structures/RebuildOptions.cs` (`Password`, `RemovePassword`),
  `LiteDB/Client/SqlParser/Commands/Rebuild.cs:43`; missing in `docs/migration-v6.md` and `docs/release-notes.md`.
- **Steps:** on a file with `password=pw`: `db.Rebuild(new RebuildOptions())`, or `Password = null`, or `REBUILD`.
- **Result:** 5.0.21 wrote a file without encryption (and then threw 216 "File is not encrypted"). v6 reports success and the
  file still needs the password: opening it without one throws 217. An application that decrypts its files this way
  finds them still encrypted, with no error from the rebuild. The new switch, `RemovePassword = true` or
  `REBUILD {removePassword: true}`, is not in any file under `docs/` nor in `README.md` (searched, no hit).
- **Confidence:** reproduced.
- **Fix:** add a row to the behaviour table in migration-v6.md and a line in the release notes with the new option.

## 4. Docs: "a missing file opened read-only throws 101" is wrong for `connection=shared`

- **Severity:** low (documentation).
- **Where:** `docs/migration-v6.md:503` (head and top; #3210 rewrites the row but keeps this statement),
  `docs/release-notes.md:844-846`.
- **Steps:** `new LiteDatabase("filename=missing.db;readonly=true;connection=shared")` and a first read.
- **Result:** v6 still throws `FileNotFoundException: Database does not exist.` Only Direct throws `LiteException` 101. A
  reader who follows "Change the `catch`" no longer catches the error in Shared mode.
- **Confidence:** reproduced.
- **Fix:** throw 101 in Shared mode as well, or limit the sentence to Direct.

## 5. Docs: "`price >= 19.99` does not return a stored `19.99m`" is false

- **Severity:** low (documentation).
- **Where:** `docs/release-notes.md:521-522` (head and top).
- **Result:** the double 19.99 is 19.989999999999998…, which is below 19.99m, so `>= 19.99` **does** return the stored
  `19.99m`. What changes for this value is the other boundary: `price > 19.99` now returns `19.99m` too, and
  `price <= 19.99` misses it (5.0.21: the opposite in both cases). The example in `docs/migration-v6.md:37` (31.6, whose double is
  31.60000000000000142…) is right.
- **Confidence:** reproduced (all three operators).
- **Fix:** use 31.6 here too, and say that the boundary can go either way, depending on the number.

## 6. Docs: a `ulong` of 2^63 or more in a `BsonValue` becomes negative

- **Severity:** low. Values that large are rare, and mapped members were stored like this in 5.0.21 already.
- **Where:** `docs/migration-v6.md:500`, `docs/release-notes.md:840-841`; `LiteDB/Document/BsonValue.cs:136` and `:372`.
- **Steps:** `doc["h"] = ulong.MaxValue;`, then `Find("h > 0")` or `ORDER BY h`.
- **Result:** v6 stores Int64 -1: the document is missing from `h > 0` and sorts first. 5.0.21 stored a Double
  (1.8446744073709552E+19): found, sorted last. Reading it back as `ulong` is exact in v6. The advice "Nothing, unless
  you test the type" is therefore wrong for hashes and other full-range values that are compared or sorted. Files with
  old documents then hold both forms.
- **Confidence:** reproduced.
- **Fix:** add "values of 2^63 and more are stored as negative numbers; ranges and sorting change" to both places.

## 7. Four visible differences are in no document

- **Severity:** low (documentation), one entry for all. All reproduced. Searched for in the four documents of the brief.
- **Where:** the behaviour table of `docs/migration-v6.md:490-504` and `docs/release-notes.md:817` ff.

| Use | 5.0.21 | v6 |
|---|---|---|
| Insert an object with a `Dictionary<string,…>` whose keys differ only in case (`"a"`, `"A"`) | Stored; the last value won, the other was lost without an error | Throws `LiteException` 0 "Dictionary keys serialize to the same BSON field name 'A'" |
| `Find(x => list.Contains(x.Id))`, `Query.In`, `_id IN [7,3,5]` without `ORDER BY` | Rows in the order of the list (7, 3, 5) | Rows in index order (3, 5, 7); `FindOne`, `skip` and `limit` return other rows |
| `JsonSerializer.Deserialize("{a:1}\n{a:2}")` or `"{a:1};"` | Returned the first value | Throws `LiteException` 203 |
| `StartsWith` / `LIKE 'a%'` on an indexed field in a database with a case-sensitive collation (`…/None`) | Ignored case (more rows) | Respects case (fewer rows; correct) |

- **Fix:** add one row for each to the table in migration-v6.md. The advice for the second is `ORDER BY` or sorting in the
  application; for the first, normalise the keys.

---

## Already gone at the top

None. Nothing found at head was fixed by #3210.

## Checked and found right

- Upgrade: files written by 5.0.21 (plain; with a log that was not checkpointed; encrypted; encrypted with such a log;
  collation pt-BR/None; collation IgnoreNonSpace) read and then changed by v6 in Direct, Shared, read-only, read-only
  Shared, from a memory stream and from a file system without write permission. Same data, queries, pragmas and stored files;
  read-only opens leave the file unchanged; only documented differences.
- CRUD, `Query`, SQL, aggregates, grouping, multikey indexes, streams, file storage, collation, `Rebuild`, `Dispose`,
  transactions in one and in several threads: equal to 5.0.21, or as documented, apart from the findings.
- The edits advised in migration-v6.md that I ran compile and do what the text says: `ILiteQueryableResult`,
  `Query.EQ(…, 3.3m)`, `DECIMAL()`, decimal variable in LINQ, `Contains` rewrite, `|| x == null`, drop and re-create a
  unique index, ordinal dictionary comparison, `BeginTransaction()`, `ReleaseIdle` before deleting the file, connection
  string forms, repository bulk overloads, read-only Shared in a directory without write permission.
- A missing `$file('x.json')` in a query closes a Direct engine. 5.0.21 did the same; not a finding of this PR.

## What I read

`docs/migration-v6.md`, `docs/connection-string-parsing.md`, `docs/repository-bulk-overloads.md`, `docs/release-notes.md`,
the first part of `docs/v6-decisions.md`, the PR's changes under `LiteDB/` without `Client/Shared`, and the source around
each finding.

## What I did not read

The changes in `LiteDB/Client/Shared`, in tests (only the test named in finding 1), in scripts, workflows and fuzzing;
the rest of `docs/v6-decisions.md`; the rest of `docs/`, apart from text searches.

## What I could not check

- Windows, macOS, .NET Framework, netstandard2.0 and native AOT. Everything ran on Linux with net8.0.
- Other cultures of the host than the default.
- Several processes on one file, network drives, performance statements in the documents.
- Existing mocks of the LiteDB interfaces (Moq), and third-party packages built against 5.0.21.
- For two scenarios 5.0.21 gives no complete reference: it crashed in the transaction scenario (a transaction left open
  by a finished thread) and hung in one mixed probe. The v6 output for the rest was read on its own.
- No test of the repository was run.
