# Review: slice 2, compact codec without copies

- **Reviewed:** `v6/wip-perf-s2` at `f6aa66317`, against parent `ed0799232`.
- **Verdict: changes needed, both small.** I found no wrong query result, no wrong stored byte and no damaged payload that is newly accepted. Two things need fixing before this is integrated: one new test that fails when its class runs alone, and one missing cap on memory reserved for a damaged document.
- **Findings:** 1 blocking (a test), 3 minor, 2 nits. One existing defect is listed separately.
- **Evidence:** `/tmp/litedb-proto/phases/r-perf-s2-evidence/` (README explains how to run it).

## Blocking

### 1. `CompactAllocation_Tests` "medium insert" fails when the class runs alone
- **Where:** `LiteDB.Tests/Engine/CompactAllocation_Tests.cs:52` (`"medium", "insert", 750`).
- **Reproduce:** `dotnet test LiteDB.Tests -c Release -f net8.0 -p:TestingEnabled=true --filter "FullyQualifiedName~CompactAllocation_Tests"` in a clean checkout of `f6aa66317`.
- **Expected:** pass. **Actual:** `BSON 151,608, compact 195,656, added per document 2,202`, limit 750. It failed in all 14 runs on net8.0 and all 3 on net10.0, with the same numbers every time per framework. Turning tiered compilation off changes nothing.
- **It depends on which tests ran before it.** With the whole Compact/Borrowed/FullDocumentScan selection it passed in all 7 unmodified runs. A case of this theory also failed in 2 of my 16 mutant runs, and those two mutants do not touch allocation. My log did not record which case.
- **Cause:** the test subtracts two noisy measurements. The ten windows of one mode range from 152 KB to 212 KB (after warm-up spikes), while the limit allows a difference of 15 KB per window. My best explanation is the index walk: node heights come from one process-wide seeded `Randomizer`, so they depend on how many inserts ran earlier. I did not prove that.
- **Impact:** it can turn CI red whenever test order changes. It says nothing bad about the codec: the hosted report measures 1.9 KB less per medium insert.
- **Fix:** measure the encoder or `PrepareWrite` directly instead of the difference of two whole inserts. Raising the limit is no fix, because the parent's own value (1,565) is below what the test measures here. "Heavy insert" and "update" use the same method; check them too.

## Minor

### 2. A small damaged document can reserve 135 MB
- **Where:** `LiteDB/Engine/Storage/CompactDocumentDecoder.cs:44`, `BsonDocument.WithCapacity(fields.Count)`.
- **Input:** a 200,650-byte payload with 64 nested inline documents, each claiming 65,535 fields. Each claim passes the check "count x 3 fits in the remaining bytes", and each level reserves a full dictionary before the damage is found.
- **Expected (parent):** 230 KB allocated, then `CORRUPT_DOCUMENT`. **Actual:** 135 MB allocated, then the same exception.
- **Bound:** 64 levels times 65,535 entries, so about 135 MB is the maximum. It affects the whole read, nested documents in a projected read, and rebuild. Skipping and borrowed reads are not affected.
- **Fix:** `Math.Min(fields.Count, InitialArrayCapacity)`, as the author already does for arrays for this very reason. In a throwaway copy this gave 2 MB, with identical results in all 120,000 codec reads.

### 3. The cursor protocol does not detect misuse (matters for slice 6)
- **Where:** `CompactDocumentReader`, `CompactDocumentFields`. Nothing in this slice misuses them.
- **What I tried** (`misc.log`):

| Misuse | Result |
|---|---|
| `ReadInt32` on a stored string `"abcd"`, then another `ReadInt32` | returns 4 (the length); even `Close` passes |
| `MoveNext` twice without reading the value | returns a wrong name, type and value; no exception |
| Iterating a copy of `CompactDocumentFields` | name and value no longer belong together; no exception |
| Stopping early without `Close` | no exception, and the rest of the document is not checked for damage |
| Constant depth instead of depth + 1 | no exception |
| Reading a type but not its value | caught, but only by `Close`, after wrong values were returned |
| No `Open` on a new reader | `EndOfStreamException` |

- **Answer to question 6:** no, misuse is not loud. Generated code should not get this cursor directly.
- **Fix, here or as an entry condition for slice 6:** remember the pending type in the cursor. `Read*` and `SkipValue` check it, `MoveNext` and `Close` refuse an unread value, and the cursor tracks depth itself. If it costs too much in production, put it under `DEBUG || TESTING`; the public `GeneratedDocumentReader` still needs it always on. A reader that stops early must skip the remaining fields and call `Close`.

### 4. Three checks have no test that notices their removal
I broke 16 places. 11 were caught, 2 changes were harmless (see below), and these 3 survived all 445 tests:
- **Duplicate name in a field the projection did not select** (`CompactDocumentDecoder.cs:31`, pass `true` as second argument). The existing "duplicate root name" case duplicates the selected field, which fails for another reason.
- **Strict UTF-8 for cached field names** (`BufferReader.Compact.cs`, `ReadStrictName`, drop the encoding argument). The cache only starts with the second document of a reader; the damage tests do reuse one reader, but none of them notices.
- **Clearing the old buffer when it grows** (`CompactDocumentBuffer.cs:23`). `Returned_buffers_contain_no_document_content` does not detect it.

The shipped code is correct in all three; I checked the first two with damaged database files on both builds ("gaps" in `misc.log`) and the third by reading. Add one test case each.

The two harmless survivors: without the bitmap padding check, a set padding bit still leads to a refusal through an index error, and the 256-name limit only affects speed.

## Nits
- **Arrays are allocated twice.** `CompactDocumentDecoder.cs:63` calls `new BsonArray(items)`, which copies the list. `new BsonArray(items, true)` uses it directly: 8.4 KB instead of 16.5 KB for 1,000 items, same results.
- **`CompactDocumentBuffer.Reset`** sets the length to 0 without clearing. If one writer encodes a long and then a short document, the rest of the long one goes back to the pool uncleared (reproduced). Production code encodes once per writer, so it cannot happen today.

## Answers to the questions
1. **Reader:** correct. 20,000 random documents, 120,000 reads through random block splits (single bytes, 1 to 20 bytes, whole), with empty blocks at the start, middle and end and random bytes around each block. Values, field order, date kinds and stream position match the parent on net10.0 and on the netstandard2.0 build.
2. **Query results:** identical. 24,000 random queries over 16 files, 11,200 more with the netstandard2.0 build. They cover nested and missing paths, nulls, arrays, mixed numbers, 4 collations, `$`, `*`, includes, grouping, sorting, paging and error messages. Files mix compact and BSON rows; some are encrypted. Against a BSON-only copy, 96 of 24,000 differ, and the same 96 differ on the parent. All that I looked at order or read rows through the index on a field with equal keys, where the copy was inserted in another order.
3. **Damaged input:** every payload the parent refused is still refused with the same exception type and error code: 63,000 refusals in the codec run and 6,000 queries on 500 damaged database files. Whole, projected and skipping reads agreed on 119,371 payloads; the borrowed path is covered by the damaged files. Only the inner exception and message text differ sometimes. No endless loop and no out-of-range read. Large allocation: finding 2.
4. **Buffer ownership:** one return on every path I tried: 400 inserts and updates with rollbacks, encoder failures and the size limit (42 failed writes) left 0 buffers outstanding and no document text in the pool. Clearing covers all used bytes, except the unreachable `Reset` case.
5. **Lifetimes:** confirmed. Everything returned is a copy. 108 paused queries (Direct and Shared, plain and encrypted, 8-page transactions, a second thread updating, deleting and inserting between results, automatic checkpoints) returned exactly the original snapshot. This also held in the testing build, which checks page ownership on access. Loading the schema catalog in the middle of a document is new, and safe: the snapshot keeps its pages until the next safepoint.
6. **Use by later slices:** finding 3.
7. **Changed assertion:** justified. The parent expected different counters for compact storage only because compact rows could not be evaluated borrowed. The new values are the ones Legacy already had, and the test still compares the full results.

## Other checks
- **Stored bytes:** payloads and schema fingerprints match the parent for all 20,000 documents. The 12 unencrypted database files written by both builds are identical outside the header page.
- **Hosted CI:** run 51205448563 is on `f6aa66317` and green (35 passed, 4 skipped).
- **Savings:** the report compares `5a54f8708` with `ed0799232`, the right parent. Only a test file differs between `5a54f8708` and `f6aa66317`.
- **Simplicity:** the size of the change is justified by the saving.

## Existing defect, also on the parent
Inserting a document whose array contains a vector of more than 65,535 values throws `Vector length must fit into UInt16` and leaves the engine unusable: the next, valid insert fails with the same error. Not caused by this slice ("oversized vector" in `misc.log`).

## Not checked
- .NET Framework, macOS and ARM64 at runtime (I ran the netstandard2.0 build on .NET 10).
- Several processes in Shared mode, and an explicit `Checkpoint()` during a paused query.
- Crash recovery, and rebuild from damaged files beyond reading the code.
- Slice 6 itself: no branch exists yet.
- I ran no benchmarks, as the brief asks.
