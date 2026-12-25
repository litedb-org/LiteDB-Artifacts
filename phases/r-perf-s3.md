# Review of perf-s3: per-document write overhead

- Slice: `v6/wip-perf-s3` = `d3be7b95f`, parent `ed0799232`.
- Evidence: `/tmp/litedb-proto/phases/r-perf-s3-evidence/`.

## Verdict: approve

| Severity | Count |
|---|--:|
| Blocking | 0 |
| Minor | 1 (test gap; the code is correct) |
| Nit | 1 |
| Existing defects, also on the parent | 3 |

I found no input for which the slice behaves differently from its parent.

## Findings

### Minor 1: the new tests miss three rules that the slice has to keep

I broke the slice on purpose and ran the author's 30 new tests. These broken versions still pass all 30:

| Broken on purpose | Effect if it happened for real |
|---|---|
| `Snapshot.CompactPrecheck.cs:45`: `ObserveCompactResult(false)` removed | The sampling back-off no longer starts after 16 hopeless rows, so different documents are stored compact. The log names this state as preserved. |
| `Insert.cs:82` and `Update.cs:140`: collation not passed to `TryGetSingleIndexKey` | Wrong index keys for expressions that compare strings in a database with a case-insensitive collation. |
| `Snapshot.CompactPrecheck.cs:35`: always `NoSchemas` | Shapes that already have a schema are reported again. This changes only the candidate table. |

The existing suites do not catch the first two rows either: with each of them broken, 217 existing and new tests about collation, compact storage, schemas and index updates still pass (net10.0).

- **Why they pass:** the random workload mixes shapes, so a useful attempt always resets the miss count before it reaches 16. None of the single-value expressions in `WritePathIndexKeys_Tests` compares strings, so the three collations there never matter for the new path.
- **Reproduced with:** two small tests, `tests/RevSampling_Tests.cs` and `tests/RevCollation_Tests.cs`. Both pass on slice and parent, and each fails when its rule is broken.
- **Suggested fix:** add both tests to the slice. For the third row, a test that the candidate table stays empty for a shape with a stored schema is enough; it is optional.

Two more broken versions pass the author's tests, and only my comparison with the parent notices them: name length counted in characters instead of UTF-8 bytes, and field names lower-cased in the reported shape. Non-ASCII and upper-case field names in `CompactPrecheck_Tests.Shape` would cover them.

### Nit 1: the exception for vectors is not needed

- **Where:** `Snapshot.CompactPrecheck.cs:68`. Documents with a vector always go to the encoder "because it can refuse them with its own error".
- **Why it cannot happen:** the encoder refuses only vectors with more than 65,535 elements, so the document has more than 262,000 bytes. `ShouldPrepareCompact` already rejects a scalar document of 8,192 bytes or more when its names are less than 10% of it. A document that is hopeless by the bound has about 25 bytes of names.
- **Effect:** none on results. Small documents with an embedding and short names still pay for the failed attempt.
- **Suggested fix:** remove the line, or correct the comment. With the line removed, all 30 tests pass and my storage-decision traces stay identical to the parent's.

## Your questions

### 1. Compact precheck

**The bound is right.** Derived from `BsonDocument.GetBytesCount`, `BsonValue.GetBytesCountElement` and `CompactDocumentWriter`:

| | BSON | Compact, scalar, with schema |
|---|---|---|
| Fixed | 4 length + 1 end = 5 | 4 magic + 1 version + 1 flags + 4 length + 4 schema id + 8 fingerprint = 22 |
| Per field | 1 type + name + 1 terminator + value | 1 type + value |
| Schema | none | one bit per schema field, rounded up to bytes |
| String | 4 + text + 1 | 4 + text |
| Binary | 4 + 1 + data | 4 + data |
| Guid | 4 + 1 + 16 | 16 |
| All other types | same | same |

- `PrepareWrite` accepts when `compact + 8 < bson`. That gives: names + terminators + extras > 25 + presence bytes, which is the code.
- A matching schema has at least as many fields as the document, so the real presence bytes are never fewer than the bound assumes. The bound can only let too many documents through to the encoder, never too few.
- A scalar document without a schema is always rejected by the encoder (`return null`), so the bound need not cover that form.
- Documents with a sub document or array never reach the precheck.
- Names the encoder refuses (NUL, over 512 bytes) and unpaired surrogates end the same way as before.

**State is kept.**

- `_compactDocumentHash`, the shape report and the miss count change in the same order as before.
- `Select` runs the same code with the same names, so a shape is reported only if no stored schema matches and fewer than 256 schemas exist.
- `NoSchemas` is safe to share between threads: `Select` does not change a catalog when an admission test is given.
- No corruption check is lost. A schema chain that exists is still loaded and checked at the same point. When there is no root, `CollectionPage.ReadStorageMetadata` has already refused an inconsistent count or tail.
- **Exceptions:** a damaged schema chain throws from the same property before anything is reported, as before. I established this by reading, not with a damaged file. The other failures (unpaired surrogates) throw in `GetBytesCount`, before this code.

**Tested:** 42,000 storage decisions in 6 seeded workloads. After each one I recorded the decision, the encoded length, all sampling fields, a hash of the shape table and the schema metadata. Parent and slice are identical on net8.0 and net10.0. The workloads include all types, NaN, non-ASCII and empty names, NUL, 515-byte names, unpaired surrogates, more than 128 fields, `_ID`, several transactions, rollbacks, and 700 shapes against the 256-schema limit.

### 2. Single-value index keys

**No such expression exists.** `Execute` and `ExecuteScalar` test the same `IsScalar` flag and call the same delegate with the same arguments. The old path was then a one-element iterator followed by `Distinct`, which returns that same object.

- **Null results:** a C# null (`FIRST`, `LAST` of nothing) also came through `Distinct` as one null key, and fails at the same place with the same exception.
- **Parameters and volatile methods:** `EnsureIndex` refuses them. If an old file had one, both paths evaluate it exactly once.
- **Custom methods:** there is no way to register one.
- **`$`-paths over missing fields and array indexing:** `$.List[0]` gives one null, `$.List[*]` is not scalar and keeps the old path.
- **Only theoretical difference:** `Distinct` called `GetHashCode` on the key. No built-in type can throw there after its size has been computed. A user's own `BsonValue` subclass could notice.

**Tested:** 5,633 generated expressions, some repeated (5,125 scalar), over 5 documents, insert and 20 updates each, comparing node order, node level, key, type and exception text: 143,451 lines, identical on net8.0 and net10.0. Every registered method was tried with random arguments.

One caveat: a few `ALL` expressions gave varying results between runs of the **same** build, also on the parent. That is existing defect 3 below, not the slice.

### 3. Sequence

**Equivalent.**

- **Races:** I enumerated every interleaving of three concurrent operations (next, two explicit ids, drop) from four start states, 80 cases. The new loop gives no outcome that the old one could not give. The shortcut when the value does not change is included. In the engine, writers of one collection hold its lock, so these races do not occur there anyway.
- **Overflow:** both wrap from `long.MaxValue` to `long.MinValue`, and both cast to `int` unchecked.
- **Mixed ids:** the conversion runs at the same point, after `GetLastId` on first use. NaN, infinity, 1e300 and `decimal.MaxValue` throw `OverflowException` and leave the sequence unchanged on both.

**Tested:** 5,600 steps over 400 databases with 22 kinds of id, rollbacks, drops, renames and different name casing. Identical, including the sequence table after every step.

### 4. Stored bytes

All differing bytes belong to three fields in the header page:

| Offset | Bytes | Field | Why it varies |
|---|--:|---|---|
| 14-17 | 4 | Page checksum (CRC32C, stored in the transaction id field) | Covers the two fields below. I recomputed it separately and it matches in all four files checked. |
| 68-75 | 8, of which 4 differ | Creation time | Clock. The upper bytes are equal for runs close together. |
| 109-124 | 16 | WAL salt | `Guid.NewGuid()` when the file is created. |

- That makes 24 bytes, one or two fewer when random bytes happen to match, and 25 when a fifth byte of the time differs.
- **Repeated with my own workload** in Compact, Legacy and Auto mode, with values up to 20,000 bytes: no difference outside these fields.
- **With a vector index**, pages 1, 11 and 45 also differ, equally between two parent runs. The level generator of vector indexes is seeded randomly (`VectorIndexService.Random.cs:22`).
- **Encrypted files:** same length and same document counts, but I did not compare their decrypted bytes.

### 5. Existing defect: `FIRST(...)` or `LAST(...)` over nothing

Identical on LiteDB 5.0.21, `origin/dev` = `62c3914f8`, `ed0799232` and the slice.

**Steps**

```csharp
using var db = new LiteDatabase("t.db");
var docs = db.GetCollection("docs");
docs.EnsureIndex("ix", "FIRST($.Tags[*])");
docs.Insert(new BsonDocument { ["_id"] = 1, ["Tags"] = new BsonArray { 7 } }); // works
docs.Insert(new BsonDocument { ["_id"] = 2, ["Tags"] = new BsonArray() });     // NullReferenceException
```

**Stack trace on 5.0.21**

```
System.NullReferenceException: Object reference not set to an instance of an object.
   at LiteDB.Engine.IndexService.AddNode(CollectionIndex index, BsonValue key, PageAddress dataBlock, IndexNode last)
   at LiteDB.Engine.LiteEngine.InsertDocument(Snapshot snapshot, BsonDocument doc, BsonAutoId autoId, IndexService indexer, DataService data)
   at LiteDB.Engine.LiteEngine.<>c__DisplayClass7_0.<Insert>b__0(TransactionService transaction)
   at LiteDB.Engine.LiteEngine.AutoTransaction[T](Func`2 fn)
   at LiteDB.Engine.LiteEngine.Insert(String collection, IEnumerable`1 docs, BsonAutoId autoId)
   at LiteDB.LiteCollection`1.Insert(T entity)
```

**Stack trace on `origin/dev`**

```
System.NullReferenceException: Object reference not set to an instance of an object.
   at LiteDB.Engine.IndexService.AddNode(...) in LiteDB/Engine/Services/IndexService.cs:line 69
   at LiteDB.Engine.LiteEngine.InsertDocument(...) in LiteDB/Engine/Engine/Insert.cs:line 88
   at LiteDB.Engine.LiteEngine.<>c__DisplayClass26_0.<Insert>b__0(...) in LiteDB/Engine/Engine/Insert.cs:line 38
   at LiteDB.Engine.LiteEngine.ExecuteAutoTransaction[T](...) in LiteDB/Engine/Engine/Transaction.cs:line 108
   at LiteDB.Engine.LiteEngine.AutoTransaction[T](...) in LiteDB/Engine/Engine/Transaction.cs:line 93
   at LiteDB.Engine.LiteEngine.Insert(...) in LiteDB/Engine/Engine/Insert.cs:line 20
   at LiteDB.LiteCollection`1.Insert(T entity) in LiteDB/Client/Database/Collections/Insert.cs:line 19
```

`ed0799232` has the same frames plus `UnboundEngine` and `TransactionContext`. Full traces are in `first-empty-list/`.

**Also fails the same way**

- `LAST(...)`
- a missing list field
- an update that empties the list
- an upsert
- creating the index when such a document already exists

A list that contains only `null` works, because it gives a BSON null.

**Nothing is left half-written.** After each failure I compared the count, a full scan, the failing index and a second index. I repeated that after reopening and after a rebuild, and searched the file for the rejected documents. All were consistent. A batch that failed at document 30,001, after v6 had already written 32 MB to its log, also left only the earlier document.

**Side effects worth putting in the issue**

- **An open transaction is rolled back completely.** In `BeginTrans`, insert 10, failing insert 11, insert 12, `Commit`: `Commit` returns false, document 10 is gone, and document 12 is stored because it ran in its own transaction. This follows from how LiteDB handles any error in a transaction.
- **Automatic ids:** the caller's document keeps the `_id` it was given, and that number is skipped.

**Cause:** `Aggregate.cs`, `FIRST` and `LAST` return `values.FirstOrDefault()` and `values.LastOrDefault()`, which are C# null for an empty list. `AddNode` then reads `key.IsMaxValue`.

**Suggested fix, not tested:** return `BsonValue.Null` in that case. `SELECT FIRST(...)` already shows null for it.

## Other existing defects found on the way

None of these is caused or changed by the slice.

### An ordinary index on a field that holds a vector blocks the collection

- **Where:** `origin/dev` and `ed0799232`. LiteDB 5.0.21 has no `BsonVector`, so it does not apply there.
- **Steps:** `EnsureIndex("ix", "$.Vec")`, then insert `{ _id: 2, Vec: new BsonVector(new[] { 1f, 2f }) }`. The insert **succeeds**.
- **Result:** from then on, a query on the index, updating or deleting that document, inserting another document and even `DropIndex` throw `NotImplementedException` from `BufferSliceExtensions.ReadIndexKey` (line 221). Finding by `_id` and `Rebuild()` still work, and no document was lost.
- **Cause:** `BsonType.Vector` is 100, but `ExtendedLengthHelper.ReadLength` keeps only 6 bits of the type (at most 63), so the key is read back as type 36, which does not exist.
- **Weight:** I consider this more serious than the `FIRST` defect, because the bad entry is committed. Evidence: `vector-key/`.

### `$.Tags ALL > 1` and `$.Tags[*] ALL > 1` share one compiled form

- **Where:** LiteDB 5.0.21, `origin/dev` and `ed0799232`.
- **Steps:** evaluate both on a document without `Tags`. Whichever is compiled first in the process decides the result of both: false or true.
- **Cause:** `ConvertToEnumerable` gives the first form the text of the second, and the cache of compiled expressions uses that text as its key. The index also stores that text, so an index on the first form can change meaning after a restart.
- **Evidence:** `any-all/`.

## Also checked and correct

- **Field order in `BufferWriter`:** `_id` first under its canonical name, then dictionary order, as `GetElements`. The cast is safe: every constructor creates that dictionary type, and a subclass cannot replace it.
- **Indexes in `CollectionPage`:** same order, vector indexes skipped. No caller keeps the empty result of `GetVectorIndexes` while adding an index.
- **Lifetimes:** nothing rented, and nothing that points into a page, was added.
- **Public API:** unchanged. All changed types are internal, and the new method is internal.
- **The author's failing-before claim:** the author's tests, run on the parent, show the allocation failures the log describes. My copy printed four of the five.
- **Broken code the author's tests do catch:** a bound that is off by one, wrong Guid or binary extras, a shape not reported, `_id` not first in the shape, lost updates in both sequence loops, a missing maximum, a lost link between index nodes, vector indexes treated as ordinary, and wrong casing of `_id` in the writer.
- **Hosted CI 51202195717:** head is `d3be7b95f`, 35 jobs passed, none failed, 4 skipped by the default tier, as stated.
- **Allocation report:** the rows I compared match the log, and the baseline is `ed0799232`. It measured `3f9c375de`, which differs from the slice in three test files only.

- **Focused suites on the slice:** 623 passed on net8.0 and 623 on net10.0 (new tests, buffer writer, automatic ids, upsert, index, index update and compact tests). An earlier net8.0 run was cut off by my own 290-second limit and was repeated in full.

## Not checked

- .NET Framework and the `netstandard2.0` build, beyond reading the code.
- A damaged schema chain, several processes in Shared mode, and power loss. The slice changes none of that code.
- The bytes of the log file; I compared only checkpointed data files.
- The rise in `projection_range` that the author reports. I agree that the slice does not touch the read path, but did not look for the cause.
