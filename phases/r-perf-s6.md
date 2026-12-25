# Review of slice 6: read generated entities without building documents

- Slice: `v6/wip-perf-s6` = `b3c173a2c5cd1be0dc42aa543e0c1c8cb24dbf5d`, parent `04d1b7ed0`.
- Evidence: `/tmp/litedb-proto/phases/r-perf-s6-evidence/` (`probes/`, `out/`, `mutations/`).

## Verdict: approve

Blocking 0, minor 2, nit 2. No readable document gave a different entity, order or exception than the document path.
Before the PR goes out, the rebased commit needs a full hosted run: this head has none.

## Minor 1: a filtered scan can now skip a damaged row that it refused before

- **Where:** `QueryPipe.cs:34-35`. Mapped rows switch off `FullDocumentScanStrategy`.
- **Input:** BSON storage (Legacy). 50 rows, 49 match `Score = 5`. Row 45 does not match, and `Codes`, a field the filter does not
  read, holds invalid UTF-8 on a page with a valid checksum. Query: `Find("Score = 5")`.
- **Parent and document path:** `DecoderFallbackException`. After 32 matches in a row, the parent decodes every row completely.
- **Slice:** 49 rows, no error. The rows returned are correct.
- **Why it does not block:** the parent does the same when a rejected row comes early (damaged row 5: both return 49 rows), so this
  was never a reliable check. Every returned row is still fully validated, and compact storage refuses the row on both paths.
- **Reproduced with:** `probes/ZReviewDamage_Tests.cs.txt` on the slice, with maps that read directly and maps that read documents.
- **Suggested fix:** keep the behaviour, but correct the claim. `docs/AOT.md` ("Results, property order, conversions and exceptions are
  the same on both paths") should say that this holds for the rows a query returns.

## Minor 2: three rules of the new path have no test

I broke each on purpose and all 172 new tests of `LiteDB.Tests` still passed. The code is correct today.

| Broken on purpose | What a user would see |
|---|---|
| `QueryExecutor.cs:54`: `query.Into == null` removed | `Find(new Query { Into = "copy" })` on a generated collection writes documents without their fields. Silent data loss. |
| `BasePipe.cs:54`: `Safepoint()` in `LoadResults` removed | A full scan keeps all its pages until it ends. |
| `MappedBsonDecoder.cs:38`: `value = default` removed | BSON with a repeated name, first a text, then an array, returns the wrong value or fails with a cast error. |

- **Suggested fix:** `probes/ZReviewGaps_Tests.cs.txt` has a test for each. They pass on the slice and fail on the broken versions
  (`mutations/results-2.txt`). The first one matters most.

## Nits

1. **`check_reachability.py:50`:** array-typed methods now get their right name. Array-typed properties and array conversion operators are no
   longer found at all (`AesStream.Salt`, `BsonVector.Values`, `Query.VectorTarget`, `BsonValue.AsBinary`, `AsVector`). Before, they were found as
   `byte` or `float`. Ordinary properties are not found on the parent either, because a declaration is cut at `{`. That larger gap is
   older than this slice. Comparison: `out/reachability-compare.txt`.
2. **`EngineState.cs:293`:** a `ReadTransform` set while a query runs no longer applies to the rest of that query. The author lists this. It
   deserves half a sentence in `docs/AOT.md`.

## Your questions

- **Same entity as before:** yes. A consumer program with the real generator compared 31,488 reads (6,900 of them failing) of random
  documents in Legacy, Compact and Auto: 0 differences from the document path, and 0 from runtime mapping where both succeed. It
  covers every member type, a 131-member entity, other stored types, other order and case, missing fields and nulls, unknown
  fields, texts and binaries across blocks, and string, Guid, ObjectId and int ids. Also with `UtcDate` on and off, in three time zones.
- **Damaged payloads:** about 36,000 randomly damaged payloads gave the same values, or the same exception type and error code. In 13 cases with
  two faults in one compact document the text names the other fault.
- **Rows kept or reused:** user code cannot get a `MappedRow`. It exists only between the engine and `GeneratedEntityMap.Deserialize`. All
  other readers (`ExecuteReader`, `ToDocuments`, `Count`, `Exists`, `Into`, SQL, projections) never pass the field names. A setter that moves its
  own query gets a new row. 12 threads on one collection: no mixed values.
- **When it is used:** the rules are complete. Shared, coordinated, derived and user-written engines and transaction handles get documents.
- **Exceptions of user code:** no change. They ran outside the engine on the parent too, so the reader, the transaction and the engine
  are left in the same state.
- **Public API:** every member is called by generated code. No ambiguity: the other constructor has two parameters, this one four, and
  5.0.21 has neither. Misuse throws. For slice 8a, `string[]` cannot describe nested fields, so 8a needs another
  constructor. If 8a lands before the release, change this one instead of keeping both.
- **Mixed versions:** code from the previous generator compiles with the new library and gives the same results. Code from the new generator
  does not compile with the old library (CS0234). The documented policy supports only matching pairs.
- **Generated code:** keywords, two entities named `Same`, inherited and overridden members, records, and field names with spaces, dots and non-ASCII
  letters compile without a new warning; no trim or AOT analyzer warning in generated code. The generator still refuses `init`, generic and nested
  entities. I did not test `required`.
- **Fuzz target:** it finds what it found before, and more. The old random draws are unchanged and the stored document is still compared.
- **The nine rows:** acceptable. I measured the same kinds of query in xUnit tests on both commits. Per query on net10.0, document
  projections cost 104 B less and a filtered count the same; on net8.0, 104 B and 64 B less. Only a read through a transaction handle costs more, 40 B on both.
  The author has since traced the rows, including 8 B for mapped projections, which I did not measure.

## Merging with the other slices

Trial merge on `origin/v6/perf-sourcegen` = `15a85b0f4` (slices 4 and 5), then 6, 7 and 10.

- Slices 6 and 7 apply without conflicts. Slice 10 conflicts with slice 4, not with 6, in `coverage-ledger.json` and `ExpressionCacheControl_Tests.cs`.
- **Watch out:** git's shared `rerere` cache on this machine resolves the ledger conflict automatically, and the result is invalid JSON (a missing
  `]`). Resolve that file by hand.
- I found no conflict in behaviour. On the merged tree 364 focused tests passed on net10.0, and the consumer program again showed 0
  differences. An earlier merge with the previous slices 4 and 5 passed 364 tests on net8.0 and all 104 of `LiteDB.AotTests`.

## What the tests notice

Of 16 deliberate breaks, the 172 new tests noticed 9: row reuse in a setter, clearing between rows, array terminator, array item names, repeated compact
names, date kind, read transform, derived engines, and sort keys that need documents. The other 7:

- Three are Minor 2.
- The closed-database check in `UnboundEngine.Query` is covered by existing transaction handle tests.
- `source == null` looks redundant, because such queries do not use a `DatafileLookup`.
- I did not find a test for the `VectorScore` rule or for `MaskBinding` in `UnboundEngine.Query`. Both look correct. My own attempt to make the second one
  visible failed.

## Not checked

- Published trimmed or Native AOT binaries, .NET Framework, x86, macOS, and the full test suite.
- Shared mode: read, not run.
- Time. Matching rows of a filtered scan are now read twice. That is cheap in allocation, but nobody has measured the time. A hosted timing run of
  a filter that matches everything would settle it.
