# Review of slice 6b: read a filtered row once when most rows match

- Commit: `aaa78e3d0`, parent `77ddf8b8e`. Reviewed detached in my own worktree; nothing changed or pushed.
- Evidence: `/tmp/litedb-proto/phases/r-perf-s6b-evidence/`: tests (`*.cs.txt`), `trial-fix.patch`, `mut.py`, `out/`.

## Verdict: changes needed

Blocking 1, minor 2, nit 2. For readable data I found no difference in rows, order or errors. The blocking point needs a few lines.

## Blocking 1: a failed read is swallowed and repeated

- **Where:** `DatafileLookup.Mapped.cs:49`, `catch (Exception ex) when (!(ex is IOException))`.
- **Cause:** two kinds of failed read do not arrive as an `IOException`.
  1. Compact storage wraps every `IOException` in a `LiteException` 998 (`CompactDocumentReader.Read`, `DocumentStorageCodec.IsDamage`).
  2. A page with a wrong checksum is a `PageChecksumException`, which is a `LiteException` 140, in both formats.
- **Input:** 60 rows of three pages each, small cache, `Score >= 0`. One single page read fails after row 34. Every read position tried once (78).

| Storage, failure | Parent | Slice |
|---|---|---|
| BSON, `IOException` | 78 reported | 78 reported |
| Compact, `IOException` | 78 reported | **52 not reported** (every page after the first of a document) |
| BSON, wrong checksum | 78 reported | **78 not reported** |
| Compact, wrong checksum | 78 reported | **78 not reported** |

- **Effect:** the row is read again. If that works, the query goes on as if nothing had happened. On the parent a wrong checksum stops the
  engine for good (`EngineState.Handle`). The rows returned are correct, because the second read is checked completely. It blocks because a
  sign of failing storage disappears, and because log, comment and `docs/AOT.md` promise the opposite.
- **Not affected:** a failure that stays. Then the second read reports it, or the parent does not read that page either.
- **Why no test notices:** `Filtered_scan_releases_its_pages_and_reports_a_failed_read` tries BSON with an `IOException` only.
- **Fix:** do not catch when the exception or one of its inner ones is an `IOException` or has the code `CHECKSUM_MISMATCH`. Extend the test to compact
  storage and to a wrong checksum. Tried in `trial-fix.patch`: all 312 failures are reported.
- **Reproduced with:** `ZReview6b_Tests.One_failed_read_is_reported`: 3 of 4 cases fail on the slice, none on the parent.

## Minor 1: a damaged date in the filter field is reported before the switch and not after it

- **Where:** the filter reader, `BorrowedDocumentReader.cs:230`, compares with `==` where all other readers use `>=` and `<=` (#2930).
- **Input:** BSON, 90 rows, row 60 has a stored date one millisecond beyond the range. Filter `When > 1990`.
- **Parent:** `ArgumentOutOfRangeException`. **Slice:** 90 rows, row 60 with `DateTime.MaxValue`. At row 5 both fail.
- **Which one is right:** the slice. `docs/recovering-unreadable-dates.md` promises exactly this, and its repair recipe filters on the damaged
  field, so today the recipe fails. The defect came with `faad53821` (#2910) and is also in `origin/dev`. New here is that the
  outcome for generated collections now depends on the row, while the docs say it does not.
- **Fix:** `>=` and `<=` in those two lines of `BorrowedDocumentReader`. This repairs document queries too.
- This was the **only** kind of difference in the random damage comparison (104,000 queries, 46 differences, all of this kind).
- **Reproduced with:** `ZReview6b_Tests.Date_out_of_range` (row 60, generated collection: passes on the parent).

## Minor 2: no test notices when the filter uses the wrong collation after the switch

- I replaced `_pragmas.Collation` by `Collation.Binary` in `BasePipe.MappedScan.cs:29`. All 29 cases of `GeneratedReadFilter_Tests` passed, twice.
- The random test covers three collations, but almost never has a row after the switch whose answer depends on them.
- **Fix:** `ZReview6b_Tests.Collation_after_the_switch`: 90 rows, row 60 is `"ONLY"`, filter `Name != "only"`. 89 rows with `IgnoreCase`, 90 without. The
  first case fails with the broken rule. The code itself is correct.

## Nits

1. `docs/AOT.md:109`: "The results are the same as with two reads, also for damaged rows" is only true once Blocking 1 and Minor 1 are fixed.
2. The reason for the slice is time (11 to 16 % slower for large documents of which all match), but the log shows only allocated bytes. Measure
   that case before the PR text changes. I ran no benchmark.

## The older problem: ordinary document queries

**Which commit.** I ran the same small program (`ZReviewOld_Tests`) on six commits. Rows returned for `Score > 0`:

| Commit | `Score` 7, then 0 | Rejected row with damaged text | Depends on the position |
|---|---|---|---|
| `e51e41434`, before `faad53821` | no (last value) | query fails | no |
| `653bbc3f8`, before `829ba8cb6`; also `origin/dev` | yes (first value) | passed over | no |
| `829ba8cb6`, `508928a7a`, `77ddf8b8e` | row 5 yes, row 60 no | row 5 passed over, row 60 fails | **yes** |

- `829ba8cb6` (2026-10-27, "Avoid duplicate predicate decoding in all-match full scans") introduced it. It is in `v6/phase6-aot`, not in `dev`.
  No slice of this PR brought it.
- `faad53821` (#2910), which is in `dev`, had already changed the answer from the last to the first value. 5.0.21 uses the last one: its
  reader overwrites (`doc[name] = value`).

**Can LiteDB write a repeated field?** I found no way, in v6 or in 5.0.21. Every `BsonDocument` holds a dictionary that ignores case, all public
constructors copy into one, and names with a zero character or an unpaired surrogate are refused, so two names cannot become equal when stored.
Compact storage refuses repeated names. Such a row needs damage or another program. I read the 5.0.21 code only and did not look at 4.x.

**Smallest sensible fix.**
- **Repeated field, worth fixing:** in `BorrowedDocumentReader.ReadDocument`, let the document decide when a field of the filter appears twice. Three lines:
  a mask of the fields seen in this container, and `_requiresFallback = true` if one comes again. The last value then wins at every position, as in
  5.0.21, also for sort keys and projections. The slice then **no longer needs `HasRepeatedField`** (10 lines less).
- **Damaged rejected row, leave it:** every returned row is still checked completely. Making both ways equal would mean either
  reading every document completely, which gives up the gain, or hiding more damage. One sentence in the docs is enough.
- **Tried:** `trial-fix.patch` has this, the date and Blocking 1: 16 lines added, 15 removed. Repeated fields and dates give the same answer at rows 5 and
  60. In 12,000 random queries the generated collection and the document query agree every time; without it they differ in 46 of 108,000,
  always with a repeated field. Of 108 focused tests only the three cases fail that expect the first value to decide.
- If you want the slice small: do Blocking 1 now, and the reader (repeated field and date) as a commit of its own **before** 6b, because it makes 6b simpler.

## Your questions

1. **Same rows, order and errors:** yes for readable data. 108,000 random queries over 3,600 databases, same program on both commits: identical output
   files (`out/*-fuzz.txt`). 11,879 of them switched; at least 3,283 of these also rejected rows. Legacy, Compact and Auto, six collations, UTC and Europe/Vienna,
   encryption, `UtcDate` on and off, an index on a filter field, deleted rows. Values: every BSON type, `NaN`, infinities, numbers around 2^53 and `decimal` limits,
   the repeated hour in autumn, texts up to 10,000 bytes over several pages, vectors, repeated and non-ASCII names, other case and order. Filters: fields, parameters,
   missing parameters, field against field, functions, arithmetic, `LIKE`, `IN`, `BETWEEN`, `ANY`, `AND`/`OR`, unmapped and nested fields.
2. **The switch:** collections of 31 to 36 rows, `Limit` and `Skip` of 30 to 39, `First`, `Count`, `Exists`, both orders and running a query twice are in that
   comparison. Two cursors in turn, moved to another thread and ended early, and 8 threads at once: correct.
3. **Lifetimes:** nothing in a slot points into a page or a rented buffer; texts and binaries are own objects. The page reader is released before the row is judged, also
   after an exception, and is reset for each row. The rented filter slots go back once, when the query ends or is disposed.
4. **Damaged data:** Blocking 1 and Minor 1; otherwise 104,000 queries over 8,000 random damages gave the same rows and errors as two reads.
5. **User code:** unchanged. Loading a row before judging it runs no user code; mapping still happens in the collection.
6. **Tests:** 12 rules broken in addition to the author's 22; 8 noticed. Too early (from row 1, or after 31 rows), although a probe row was rejected,
   never back, and a needless second read: all noticed. The author showed that "never switches" is noticed. Not noticed: the collation (Minor 2),
   and three that change no result (page reference and values kept until the next row, rented slots not returned).
7. **Simplicity:** acceptable. 151 lines, about 70 of them code; strategy and evaluator are reused unchanged. The gain is limited to one case. The part that is
   hard to understand is the set of exceptions, and the reader fix removes one of them.

## Not checked

- Benchmarks and the size of the saving in time. The whole test suite. .NET Framework, x86, ARM, Native AOT. The generator's own output (I used the hand-written
  map of the tests). Shared mode, which reads documents according to slice 6.
- On net10.0 I ran 18,000 of the random queries against two reads in the same process (no difference), but not the parent.

## Existing, unrelated

- `EnsureIndex` on a field that holds a vector fails with `NotImplementedException` (`BufferSliceExtensions.ReadIndexKey`). Same on the parent.

# Check of ba839488e and 7af00fe3a

| Commit | Verdict | Findings |
|---|---|---|
| `ba839488e`, damaged filter fields | **approve** | 1 nit |
| `7af00fe3a`, 6b | **approve** | 1 nit |

No blocking or minor finding. Blocking 1, Minor 1, Minor 2 and nit 1 of the first round are closed; nit 2 (time not measured) stays open, as agreed without a benchmark.
Checked detached, nothing changed or pushed. Evidence: `r-perf-s6b-evidence/second-check/`.

## Findings

1. **Nit, `ba839488e`, `docs/compact-document-storage.md:114`:** "It never returns a damaged document without an error" promises too much. A date beyond the range is replaced silently, as the
   other page in the docs says; a changed digit is not noticed when the page checksum is right; and a query for some fields skips a damaged text in another one. Suggested: "It never returns a document
   that it could not decode completely, unless the query needs only some of its fields."
2. **Nit, `7af00fe3a`, `docs/AOT.md:109` ("the errors are the same"):** if a page has a wrong slot, one read can report another error than two. 4 of 18,000 queries on damaged structures (2 damaged files): always an
   error both ways, but another text, and in 2 of the 4 an `InvalidCastException` instead of code 999. After 999 the engine stops, after the other one it does not. No row is affected; I would not change code for it.

## 1. Failed reads: closed

- 19 kinds of failure (13 other exception types besides `IOException` and end of file, a read of 0 bytes, three kinds of wrong bytes), once at **every** read after row 34; BSON, compact, and compact with BSON rows before it,
  where the schema pages are read after the switch; each plain and encrypted; with rejected rows among the others.
- **5,510 failures, 5,510 reported.** Exception, inner exceptions and what the engine does afterwards are identical to a normal query on `ba839488e` (`out/*-faults.txt`), also on net10.0. No page was left in use.
- My first test (312 failures) is contained in this one; the author's log says it passes, I did not record a run of my own. My damage comparison: 104,000 queries, no difference to two reads, output identical to `ba839488e`. In the first round there were 46.

## 2. The rule by place

- **Storage failure taken for document damage: found none.** While a document is decoded, only `TryRead` and `ReadSchemas` reach the storage, and both set the mark before they start. It stays set if they fail. Wrapping does not matter,
  because the rule does not look at the exception.
- **Overflow pages and wrong structures:** 18,000 queries on random damages of page headers, slots, block pointers and whole pages, with correct checksums: the same rows as with two reads, see finding 2.
- **Document damage taken for a storage failure:** only the 4 cases of finding 2, where the page structure itself is wrong.
- **Cancellation, out of memory:** neither is a kind that the decoders throw, so both end the query, also outside of a page read. Tested inside a read, by reading the code outside.
- **Dispose by another thread:** 3,000 runs per commit (`Dispose_during_a_scan`): an error or all rows, never fewer rows without an error, on both commits.

## 3. A failed `ENSURE` while decoding: acceptable

- There is no safepoint between the two reads, so the transaction keeps its pages and the second read gets **the same bytes**. It cannot replace a wrong page by the right one. The result is
  what two reads give without this commit.
- If only the new decoder had a bug, a matching row is read by it again and the bug is reported. A rejected row would have been rejected anyway.
- **A page of another collection is hidden by neither read, but it is also not noticed by either.** If its bytes decode, both return the foreign row. The random test had 188 such results in 18,000 queries, all the same both ways. Data pages carry the number of their collection, but only the
  recovery reader and the schema catalog compare it. That is older than this PR and needs a wrong file with right checksums. A check in `DataService.TryRead` would be cheap, but belongs in its own change.

## 4. `ba839488e` alone: yes

- **Against the real 5.0.21 package:** 528 files written by 5.0.21 and then damaged (22 kinds, 8 positions, 3 collations), 121 queries each, 63,888 answers. Filters, sort keys, counts, projections, SQL, grouping, LINQ, documents and mapped classes.
  - Repeated fields, also in nested documents, in another case, with `null` or another type: **every answer is that of 5.0.21.** Before the commit (`23518341c`) many were not (`v5-v6/before.txt`).
  - Exception 1, documented: a date beyond the range is an error in 5.0.21 and the nearest date in v6.
  - Exception 2, not from this commit: a mapped class with a text in a number field gives a `LiteException` instead of an `InvalidCastException`. The mapper does that before this commit too.
- **Position:** no answer depends on it, in either version, at rows 1, 5, 31 to 34, 60 and 90. (`Limit` and the order in which groups of rows appear are excluded; they depend on it by nature.)
- **Documents and generated classes agree:** 54,000 random queries over six collations, 5,916 switched, 0 differences; before, repeated fields differed.
- **Other damage near the filter fields:** 44,000 document queries: whenever both ways give no error, the rows are equal. In 28 only the full read reports the damage, which is the documented case.
- **Collation:** the author's new test fails with the wrong collation, checked by breaking the rule. All answers above agree under `IgnoreCase`, `None` and `IgnoreNonSpace`.

## 5. The repair sample: works as written

I compiled the text from the docs unchanged and ran it with a mapped class: dates just beyond both limits and the extreme values, rows before and after the switch, BSON and compact, `UtcDate` on and off, in UTC, Vienna, Los Angeles and
Kiritimati. It finds and repairs exactly the damaged rows. The old sample is refused with `NotSupportedException`, as the commit says. With an index on the field I dropped the index first, because the docs ask for a full scan.

## 6. One read per match, allocation

Bytes per row, 3,000 rows, net8.0 (`ZReviewAlloc_Tests`):

| Query on a generated collection | `ba839488e` | `7af00fe3a` |
|---|---:|---:|
| BSON, text filter, all match | 1,456 | 1,322 |
| BSON, number filter, all match | 1,416 | 1,321 |
| Compact, text filter, all match | 1,358 | 1,255 |
| Compact, number filter, all match | 1,318 | 1,255 |
| No filter, BSON / compact | 1,320 / 1,253 | 1,320 / 1,253 |
| 10 % match, BSON / compact | 372 / 332 | 372 / 332 |

- The filter reads the stored bytes 32 times instead of 3,000. A filter that all rows match costs at most 2 B per row more than no filter.
- Documents and counts: unchanged by both commits. The author's allocation tests pass.

## Tests

- net8.0: 339 focused tests pass on the final commit. net10.0: the author's generated-read and filter tests and mine pass, except for my own strict comparison below.
- Seven rules broken, among them numbers 5 and 8, which the author's file first lists with "0 fail" and then says ran again: both are noticed now. Six of seven noticed. Not noticed: marking the page but not the block in it, which changes no result, because the same block fails again.
- My test `Every_failure_of_a_read_is_reported` ends red on both commits: it also compares with `ForUpdate`, and there the engine behaves differently **after** an encrypted read of 0 bytes. The normal queries of both commits are the same.

## Existing, unrelated

- `Dispose` during a scan on another thread leaves pages marked as in use, about 0.6 per run, on `ba839488e` as well. In test builds this can end the process in the finalizer of `PageBuffer`; release builds do not have that check.

## Not checked

Benchmarks, the whole suite, .NET Framework, x86, ARM, Native AOT, Shared mode.
