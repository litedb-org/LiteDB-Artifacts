# Result: PR #3189, compatibility with 5.0.21, round 1

Base `aab7f42c2`, head `bce0a5431`. All eight reviewers delivered (D-sol needed a second round for its test table).

## 1. Verdict

**Highest valid severity: high.** 0 critical, 3 high, 7 medium, 7 low.

- I reproduced or traced every finding myself: the same program on the NuGet package 5.0.21 and on a build of the head (net8.0, Linux).
  Programs: `tests/`, built with `tests/cmp.sh <name>`.
- All of them exist at the top. The code named here is the same in `67b60845d` (#3210); #3210 fixes none of them.
- No finding is a defect in the new product code of this PR. The code comes from dev or from earlier phases. The
  statements in the migration guide and release notes that are wrong are new in this PR.
- The new conversion wait, the lock move and the read-only changes were read by several reviewers, with fixes taken out to see
  whether the tests fail: no defect found.

| # | Severity | Finding | Found by |
|---|---|---|---|
| H1 | high | LINQ on the length of a date difference matches the wrong rows; `DeleteMany` deletes everything | B-opus |
| H2 | high | LINQ `x.At.Date` against the `.Date` of a captured UTC value picks the wrong documents outside UTC | C-opus |
| H3 | high | Raw documents with a large `ulong` key from 5.0.21 are no longer found; `Upsert` inserts duplicates | C-sol, C-opus (as a smaller doc gap); extended by me |
| M1 | medium | File storage ignores registered converters; files stored by 5.0.21 with a `DateTime` converter cannot be read | B-sol; extended by me |
| M2 | medium | Shared: a second process fails after 5 s while the first converts a 5.0.21 file | A-opus |
| M3 | medium | v6 takes its own journal page in a 5.x log for damage and advises moving the log aside | A-opus |
| M4 | medium | A range on a nullable member with a computed value no longer uses its index and returns another order | B-opus |
| M5 | medium | `Query.ToSQL` writes `WHERE` at the end; the SQL cannot run | B-opus |
| M6 | medium | `JsonReader` can no longer read several documents from one reader | B-opus, C-opus |
| M7 | medium | A pragma value of the wrong type closes the engine | C-opus |
| L1–L7 | low | see below | |

## 2. Valid findings

### H1 (high): LINQ on the length of a date difference silently matches the wrong rows
- **Where:** `LiteDB/Client/Mapper/Linq/LinqExpressionTranslator.cs:122-134` (`TranslateMember`, last branch).
- **Steps:** one document created 100 days ago, one yesterday; `col.DeleteMany(x => (DateTime.Now - x.Created).TotalDays < 30)`.
- **Wrong:** both are deleted. `Find(... > 30)` returns nothing, `Find(... < 30)` returns both.
  **Expected:** one row each, or the `NotSupportedException` of 5.0.21.
- **Evidence:** `tests/bfind.cs`, lines `1 …`. The expression is `((NOW()-$.Created).TotalDays<@p0)`; the difference of two dates is null,
  a member of null is null, and null sorts below every number. 5.0.21 built this as text, which its parser refused.
- **Note:** 5.0.21 code cannot contain this query (it threw), so it does not break an upgrade. It is high because new code loses data without an error.
- **Fix:** throw `Unsupported` for a member of a computed value that has no resolver, and for every `TimeSpan` member. Refusing `DateTime - DateTime`
  in the binary translation covers the comparison with a `TimeSpan` too.

### H2 (high): `x.At.Date` against the `.Date` of a captured UTC value picks the wrong documents outside UTC
- **Where:** `LinqExpressionTranslator.cs:106-110`; counterpart `TypeResolver/DateTimeResolver.cs:57`.
- **Steps:** host in Europe/Vienna; documents at 12:00 UTC on 10 to 14 March; `cutoff = 2024-03-12 05:00 UTC`.
- **Result** (the same with `UtcDate` true and false):

  | Query | 5.0.21 | v6 |
  |---|---|---|
  | `x.At.Date < cutoff.Date` | 1, 2 | **1, 2, 3** |
  | `>=` | 3, 4, 5 | **4, 5** |
  | `==` | 3 | **none** |
  | `DeleteMany(… <)` | 2 deleted | **3 deleted** |

- **Evidence:** `tests/cfind.cs`, lines `1 …`, run with `TZ=Europe/Vienna`. The left side builds a midnight without a kind (local); v6 computes the right side
  on the client, which gives a UTC midnight. CI runs in UTC and does not see it. A date in its own variable (`var d = cutoff.Date`) misses in 5.0.21 too.
- **Fix:** where the other side is a `.Date` expression, bind the closed `.Date` with kind `Unspecified` when its kind is UTC. Keep the present behaviour
  against a plain member (there v6 is right). Test `==`, `<`, `>` with a UTC value in a time zone other than UTC.

### H3 (high): raw documents with a large `ulong` key from 5.0.21 are no longer found
- **Where:** `LiteDB/Document/BsonValue.cs:372-376` (implicit `UInt64`); wrong advice in `docs/migration-v6.md:500` and `docs/release-notes.md:840`
  ("Nothing, unless you test the type").
- **Steps:** 5.0.21: `col.Insert(new BsonDocument { ["_id"] = 175928847299117063UL })`, an ID above 2^53 such as a Discord or Twitter ID. Recompile, then use the same key.
- **Result:**

  | | 5.0.21 | v6 |
  |---|---|---|
  | `FindById(id)` | found | **null** |
  | `Update(doc)` | true | **false** |
  | `Upsert(doc)` | updates | **inserts a second document** |

- **Cause:** 5.0.21 stored the value as a (rounded) Double and rounded the search key in the same way. v6 searches the exact Int64.
- **Second effect (C-sol, C-opus):** values of 2^63 and more become negative, so `n > 0` and sorting change (count 2 in 5.0.21, 1 in v6). Logs `C-unsigned-*.log`.
- **Why high:** no error, lost updates and duplicates in the user's file, and the guide says that no edit is needed. The reviewers rated it medium and low, but saw only the second effect.
- **Not affected:** members of mapped classes, stored as Int64 in both versions (there `FindById(ulong)` works in v6 and missed in 5.0.21), and values up to 2^53.
- **Evidence:** `tests/ul3.cs`. In v6 `FindById((double)id)` finds the old documents, `FindById((long)id)` does not (`tests/ul-double.ps1`).
- **Fix:** the conversion cannot serve both old forms, so somebody has to choose. At least correct both documents: name keys above 2^53, `(double)id` as the way to reach
  old documents, and a loop that rewrites them. A lookup that also tries the rounded Double when an exact Int64 key is missing would avoid the edit, but needs a decision.

### M1 (medium): file storage ignores registered converters, and files stored by 5.0.21 cannot be read
- **Where:** `LiteDB/Client/Storage/LiteFileInfoMapping.cs:73-131` (`Serialize`, `SerializeString`, `Deserialize`); chosen in `LiteStorage.cs:30-35`.
- **Steps:** 5.0.21 with `mapper.RegisterType<DateTime>(d => d.ToString("o"), b => DateTime.Parse(b.AsString, …))`, or with ticks, and `db.FileStorage.Upload(…)`. Open the file in v6 with the same mapper.
- **Wrong:** `FindById` and `Download` throw `InvalidCastException: Unable to cast object of type 'System.String' to type 'System.DateTime'`. Every stored file is out of reach through the API.
  With a `string` converter, v6 stores the plain text instead of the converted text (`filename="private.txt"` instead of `"ENC(private.txt)"`).
- **Evidence:** `tests/FileStorageConverter.cs` (dates), `B-evidence/consumer/Program.cs` (string). The data itself is intact. The guide says that file storage keeps its meaning.
- **Fix:** use the mapper's registered converters for `string`, `long`, `int`, `DateTime` and `BsonDocument` in both directions, as is already done for the ID. Test with a file written by 5.0.21.

### M2 (medium): Shared, a second process fails after 5 s while the first one converts
- **Where:** `LiteDB/Client/Shared/SharedMemoryAuthority.cs:119-121`.
- **Steps:** 152 MB file from 5.0.21 (400,000 documents, two extra indexes). Process A opens it with `connection=shared`; B does the same 1.5 s later.
- **Wrong:** B throws `IOException: Shared bootstrap is busy.` after 5,076 ms; A needed 11.5 s here (35 s in the reviewer's run). `TIMEOUT` has no effect. **Expected:** B waits, as in the two-file mode.
- **Evidence:** `tests/up.cs` (`mkbig`, then `open` twice). Step 2 of "When you deploy" leads users into this: let one writable process open first, then start the others.
- **Fix:** keep waiting while the header is still version 8 or 9, with a much longer limit; at the limit throw 120 with a text that names the conversion. Mention it in the guide.

### M3 (medium): v6 takes its own journal page in a 5.x log for damage
- **Where:** `LiteDB/Engine/Services/WalIndexService.cs:248-258` (`RestoreIndex`), message at `:356-359`; the page is written by `HeaderJournal.Write`.
- **Steps:** 5.0.21 ends without closing (log present); v6 is stopped while it empties the log; the user goes back to 5.0.21, which commits and again ends without closing; v6 opens.
- **Wrong:** `Cannot open this database: its log file commits a page (ID 0) that is not a valid page of its type …; move the log file aside`. The log is neither damaged nor foreign.
  Whoever follows the advice loses committed transactions. **Expected:** the log is replayed; the page belongs to a transaction that was never confirmed.
- **Evidence:** `tests/up.cs` (`mk`, `open` stopped at 0.6 to 1.3 s, `commitkill`, `open`): 3 of 3 runs stopped inside the window were refused. A-opus: 49 of 118 and 49 of 128 simulated states.
- **Why not high:** nothing is changed, and opening and closing the file once with 5.0.21 repairs it. The message does not say so.
- **Fix:** check the page type only for pages of confirmed transactions, or skip a valid own journal pair. Add this case next to `LegacyJournalTail_Tests`.

### M4 (medium): a range on a nullable member with a computed value loses its index
- **Where:** `LiteDB/Client/Mapper/Linq/LinqComparisonTranslator.cs:20-29`.
- **Steps:** `DateTime? End` with an index; `x => x.End > DateTime.Now`, `x.End >= new DateTime(2020, 1, 1)`, or `x.End > now.AddDays(-7)`.
- **Wrong:** plan `FULL INDEX SCAN(_id)`, cost 100, instead of `INDEX SCAN(End > …)`, cost 20: every document is read. `FindOne` returns `_id` 1 instead of 5, so results without an order change too.
- **Evidence:** `tests/bfind.cs`, lines `2 …`. A plain captured variable still uses the index.
- **Fix:** when one side is a path and the other does not read the document, keep the plain comparison with the null guard on the path. Otherwise document it, with the workaround.

### M5 (medium): `Query.ToSQL` writes `WHERE` after `ORDER BY`, `LIMIT` and `GROUP BY`
- **Where:** `LiteDB/Engine/Query/Query.cs:119-147`.
- **Steps:** a `Query` with a condition, an order and a limit; `db.Execute(q.ToSQL("c"))`.
- **Wrong:** `LiteException: Unexpected token WHERE in position 45`. 5.0.21 runs it. `$open_cursors` shows the same wrong text.
- **Evidence:** `tests/bfind.cs`, lines `3 …`.
- **Fix:** move the block between `INCLUDE` and `GROUP BY`; add a test that runs the text of a query with all clauses.

### M6 (medium): `JsonReader` can no longer read several documents from one reader
- **Where:** `LiteDB/Document/Json/JsonReader.cs:21-27, 43`.
- **Steps:** `var r = new JsonReader(new StringReader("{a:1}\n{a:2}\n{a:3}")); while (!r.Deserialize().IsNull) …`
- **Wrong:** the first call throws 203. 5.0.21 returned three documents. `JsonSerializer.Deserialize("{a:1};")` throws now too. Neither is documented.
- **Evidence:** `tests/bfind.cs`, lines `4 …`.
- **Fix:** check for the end of the input in `JsonSerializer.Deserialize`, not in the public reader; document the stricter parsing.

### M7 (medium): a pragma value of the wrong type closes the engine
- **Where:** `LiteDB/Engine/Engine/Pragma.cs:35-47`; validators in `LiteDB/Engine/EnginePragmas.cs`.
- **Steps:** Direct or `:memory:`: `PRAGMA UTC_DATE = 1`, `TIMEOUT = "60s"` or `USER_VERSION = "v2"`, then any call.
- **Wrong:** every later call throws 137 "Engine closed after a transaction completion failure", also on other `LiteDatabase` objects of the process on that file (reviewer's run).
  5.0.21 throws the same first exception and goes on.
- **Evidence:** `tests/cfind.cs`, lines `2 …`. The value is converted only in the commit callback.
- **Fix:** convert the value in `EnginePragmas.Validate`, before the transaction.

### Low
- **L1. Connection string with an empty part.** `filename=a.db;;connection=shared` throws `FormatException: Expected '=' after a connection option name.`
  5.0.21 opened it and silently ignored the option after the gap. `LiteDB/Utils/Extensions/DictionaryExtensions.cs:78`. Fix: skip empty parts, or name the cause and document it. (A-opus, B-opus; `tests/bfind.cs`)
- **L2. The new `%` operator on `BsonValue`** makes `Console.WriteLine(doc["x"] % 2)` (CS0121) and `switch (doc["x"] % 3)` fail to compile. `BsonValue.cs:528`. Fix: one row in the API table. (B-opus; `tests/mod.cs`; I compiled only the first shape)
- **L3. A field mapping on `LiteFileInfo` made after `FileStorage` was first used** applies to writes, but not to LINQ reads: `storage.Find(x => x.Filename == …)` finds nothing.
  `LiteStorage.cs:91`. Lowered from medium: it needs a renamed field on LiteDB's own class, set late. (B-sol; `B-evidence`, mode `late-field`)
- **L4. `Rebuild` without a password keeps the encryption.** 5.0.21 decrypted the file. Safer, but no document says so or names `RemovePassword`. Fix: one row in the guide. (C-opus; `tests/cfind.cs`)
- **L5. "A missing file opened read-only throws 101" is false for Shared**, which still throws `FileNotFoundException`. `docs/migration-v6.md:503`, `docs/release-notes.md:844-846`. (C-opus, D-opus; `tests/cfind.cs`)
- **L6. "`price >= 19.99` does not return a stored `19.99m`" is false.** It does; `>` and `<=` change. `docs/release-notes.md:521-522`. Fix: use 31.6, as the guide does. (C-opus; `tests/cfind.cs`)
- **L7. Three more differences are in no document** (C-opus; `tests/cfind.cs`): dictionary keys that differ only in case throw; `Contains` and `IN` return rows in index order instead of list order;
  an indexed `LIKE 'a%'` respects case under a case-sensitive collation.

## 3. Others

- **Already gone at the top:** none.
- **Known items:** no finding repeats one of the listed open issues.
- **Rejected:** none of the reported findings. One was lowered (L3), one raised (H3).
- **Noted by reviewers and not counted:**
  - An index on `$` over documents above 1,023 bytes refuses the conversion: nothing changes, and such an index has no use.
  - A `-readers` folder left from the two-file mode can refuse processes that start together in one-file mode: a change between v6 modes, not an upgrade from 5.0.21.
  - `LegacyWalLarge_5_0_21.zip` is committed although `docs/rules/validation.md:66` sends new fixtures to LiteDB-Artifacts: a repository rule, no defect.
  - A few cases in `A_finished_read_does_not_fail…` and `For_update_in_a_read_only…` pass without the fix; other cases of the same tests fail, so the fixes are covered.

## 4. Not read or not checked

- **Platforms:** Windows, macOS, .NET Framework, `netstandard2.0` at run time, 32-bit, ARM, Native AOT and real power loss. That includes `scripts/test-strong-name-compatibility.py` and binding redirects.
- **Not run:** the full test suite, the new fuzz scenario, the new regression proof (`Issue_2949_LateGlobalMapper`), and the Moq statements of the guide.
- **Upgrade matrix (A-opus):** 11 of 16 files from 5.0.21 were run, two of them in part. Files of other 5.0.x versions were not tried.
- **At the top:** B-opus, C-opus, C-sol and D-opus ran their checks there too. A-opus and I ran on the head and compared the code with the top.
- **Method:** build queues of 10 minutes and more limited how much each reviewer ran.
