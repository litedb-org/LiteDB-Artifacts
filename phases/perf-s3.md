# perf-s3: per-document write overhead

- Branch: `v6/wip-perf-s3` = `0c64936cb` (one commit), parent `ed0799232`. The reviewed head was `d3be7b95f`; see "After the review".
- Evidence: `/tmp/litedb-proto/phases/perf-s3-evidence/`.

## What changed and why it is safe

| Change | File | Why the result is the same |
|---|---|---|
| Single-value index keys are evaluated directly (`TryGetSingleIndexKey`) | new `BsonExpression.IndexKey.cs`; `Insert.cs`, `Update.cs` | Decided by `IsScalar`. That flag selects the delegate the expression was compiled to, and `Execute` tests the same flag. The scalar delegate returns exactly one value, so `Distinct` had nothing to do. Every other expression still uses `GetIndexKeys`. Keys are evaluated at the same point in the write. |
| Indexes are enumerated without LINQ or a boxed enumerator | `CollectionPage.cs` | `GetCollectionIndexes` returns the concrete `ValueCollection` (internal type), same order. `IndexType != 0` is skipped as before. |
| No iterator when a collection has no vector index | `CollectionPage.cs` | Returns an empty array only when there are none. |
| No closure when the sequence exists | `Sequence.cs` | Same read / compare-and-swap loop as `ConcurrentDictionary.AddOrUpdate`. The first use still goes through `AddOrUpdate` with the old delegates. The explicit id is converted at the same point, so an overflowing id fails the same way. |
| Fields are written without an iterator | new `BufferWriter.BsonDocument.cs` | `_id` first under its canonical name, then dictionary order: the rule of `GetElements`. |
| The compact attempt is skipped when it cannot succeed | new `Snapshot.CompactPrecheck.cs`, one line in `Snapshot.StorageAdmission.cs` | See below. |

### Compact precheck

- It handles scalar documents only. From the two formats: names, terminators and the extra BSON bytes of strings (1), binaries (1) and Guids (5) must exceed 25 bytes plus the presence bits. Otherwise `PrepareWrite` always rejects the payload.
- A rejected attempt also changes state that decides later documents. The precheck therefore still reports the shape (`SchemaCatalog.Select` with an admission test that records and refuses) and still counts a sampling miss.
- Documents with a vector follow the same bound (the exception for them was removed after the review).
- The encoder files are not touched.

## Tests

36 new tests (30 at the reviewed head), all passing on net8.0 and net10.0. The failing-before numbers below are from the 30.

| Test class | Oracle |
|---|---|
| `SingleIndexKey_Tests` | `GetIndexKeys` against the new helper for every registered method except the volatile ones (an index refuses those), all operators, functions and paths. Compares keys, types and exceptions. |
| `WritePathIndexKeys_Tests` | Index nodes read back from the engine against `Execute` + `Distinct`, for about 45 expressions, 3 collations, insert and update. Also unique violations, throwing expressions, and a vector index beside ordinary ones. |
| `WritePathSequence_Tests` | A model of the sequence with explicit ids of 4 numeric types, rollbacks, drops and reopens; every auto-id type; concurrent explicit and automatic ids; a direct race on the sequence. |
| `BufferWriterFieldOrder_Tests` | A separate plain BSON encoder in the test, all types, split buffers. |
| `CompactPrecheck_Tests` | A model of the old decision that really encodes every candidate, including savings of exactly 8 and 9 bytes. |
| `WritePathAllocation_Tests` | Allocated bytes, one test per saving. |

**Failing before** (the same test files on `ed0799232`, without `SingleIndexKey_Tests`, which needs the new method): exactly the 5 allocation tests fail and the other 23 pass. So the oracles describe the old behaviour.

| Allocation test | parent | now |
|---|--:|--:|
| Write the fields of one document with 3 sub documents/arrays | 528 B | under 16 B (limit) |
| Visit the indexes of a collection | 128 B | under 16 B (limit) |
| Explicit id on a started sequence | 168 B | under 16 B (limit) |
| Hopeless compact attempt | 1,912 B | 248 B |
| Multi-value key minus single-value key | 70 B | over 300 B (limit) |

**Stored bytes** (local one-off, `ZzDump_Tests.cs`): a seeded workload of inserts, updates, upserts, rollbacks and deletes with single, multi-value and computed indexes, in Compact, Legacy and Auto mode. Parent and new files have the same length. They differ in 24 bytes, all at or below offset 124 of the header page. Two runs of the parent differ in 23 to 25 bytes in the same region. The header creation time (bytes 68-75) is one of them; I did not name the others.

**Local focused suites:** net8.0 743 passed. net10.0 595 + 533 passed (two halves), 2 skipped tests. One earlier net10.0 run hit the 300 s session limit, and a second overlapped with it; both were discarded and repeated in halves.

**Build:** solution Release build, 0 errors. Library warnings are identical to the parent on all frameworks.

**Guards** against `ed0799232`: size, contracts, fault points, coverage and reachability passed. No ledger entry needed.

## Allocation report

Run 51199692021 (JKamsker/LiteDB), before `ed0799232`, after `3f9c375de`. That commit was later amended in 3 test files only; the library is identical. Dispatched on the fork because the workflow is only registered there, with `candidate_repository=litedb-org/LiteDB`.

net10.0, `doc` API. The generated API saves the same number of bytes; net8.0 differs by at most 32 B per single write and 2 B per bulk document.

| entity | operation | before | after | saved | after/before |
|---|---|--:|--:|--:|--:|
| small | insert_single | 30,872 | 27,336 | 3,536 | 0.89 |
| small | update_single | 24,248 | 21,384 | 2,864 | 0.88 |
| small | upsert_single | 24,464 | 21,600 | 2,864 | 0.88 |
| small | insert_bulk, per document | 19,345 | 17,809 | 1,536 | 0.92 |
| small | update_bulk, per document | 14,594 | 13,730 | 864 | 0.94 |
| medium | insert_single | 34,098 | 32,810 | 1,288 | 0.96 |
| medium | update_single | 30,890 | 30,274 | 616 | 0.98 |
| medium | insert_bulk, per document | 23,048 | 21,800 | 1,248 | 0.95 |
| medium | update_bulk, per document | 23,704 | 23,128 | 576 | 0.98 |

Heavy documents save the same bytes as medium ones (generated API, both frameworks).

Rows that got higher (net10.0 only, none on net8.0): medium `projection_range`, doc +209 B of 499,054 and generated +16 B of 493,602. This read path is not changed; I take it as noise but did not prove it.

## Hosted CI

- 51199687265 (first head): Native AOT parity net10.0 shard 1/2 failed. Cause: my sequence tests compared dictionaries with FluentAssertions, which needs reflection code that Native AOT does not have. Replaced by ordered comparisons of the same content. Superseded, not re-run.
- 51202195717 (`d3be7b95f`, first attempt): **success**, 35 jobs passed, none failed. 4 jobs were skipped by the default tier: macOS build, macOS tests, Linux ARM64 tests and repro-runner. Native AOT parity did run on macOS and ARM64. Full CI was not dispatched.

## New public API

None.

## Decisions (mine)

- Precheck in the snapshot's admission code, not in the encoder.
- One line changed in `Snapshot.StorageAdmission.cs`, which no slice lists.

## For the integrator

- **Compile conflict with slice 2.** Its working copy replaces `SchemaCatalog.Select(string[], ...)` with `Select(KeyValuePair<string, BsonValue>[] elements, int count, ...)`. `Snapshot.CompactPrecheck.cs` calls the old form. Build the array as `KeyValuePair<string, BsonValue>[]` in the same order and pass `count`. Then run `CompactPrecheck_Tests` and `WritePathAllocation_Tests`.
- If the compact format or the "8 bytes smaller" rule changes, the bound in `CanCompactSaveEnough` must change too. `CompactPrecheck_Tests` guards it.
- `Single_value_keys_...` compares with the multi-value path. If someone makes that path cheap, its limit needs a new reference.

## Not done

- `EnsureIndex` (`Index.cs`) still uses the iterator per document while building an index. The file is not in this slice.
- `BsonDocument.GetBytesCount` still boxes an enumerator per document and sub document. The file is not in any slice.
- Existing defect, unchanged: an index on `FIRST(...)` of an empty list yields a C# null and the insert fails with `NullReferenceException`.

## After the review (`r-perf-s3.md`, approved)

Head `0c64936cb`. No hosted run for this head, as instructed; the hosted runs above are for earlier heads.

**Minor 1: test gaps.** Each rule was broken once (net10.0, `CompactPrecheck_Tests` and all `WritePath*` tests, 33 tests). Before this change, the author's tests passed with all of them broken.

| Rule broken | Tests that fail now |
|---|---|
| Miss not counted for a hopeless attempt | `Hopeless_documents_start_the_sampling_back_off` |
| Collation not passed in `Insert.cs` | `A_single_value_key_that_compares_strings_uses_the_collation_of_the_database` |
| Collation not passed in `Update.cs` | the same test |
| Stored schemas ignored | `A_hopeless_document_reports_its_shape_only_when_no_stored_schema_matches` |
| Name length in characters | `Stored_formats_equal_those_of_encoding_every_candidate`, all 4 seeds |
| Names lower-cased in the shape | `A_shape_first_seen_in_a_hopeless_document_still_counts_as_seen` (2 of 3 name sets) and one seed of the random test |

**Nit 1: vector exception removed.** I agree with the reviewer and checked the numbers:
- The encoder refuses only vectors over 65,535 elements, so the document has more than 262,000 bytes.
- `ShouldPrepareCompact` lets a scalar document of that size through only with more than 26,000 bytes of names. A hopeless document has at most 29 bytes of names and terminators.
- The BSON writer refuses such a vector with the same check.
- `A_small_single_write_does_not_pay_...(vector: True)` fails when the exception is put back.
- This is the only library change since the reviewed head. The allocation report was not repeated.

**Runs on this head**
- Release build of the solution: 0 errors, no warnings in the changed files.
- Focused suites: net10.0 738 passed; net8.0 345 + 393 = 738 passed. One net8.0 run was cut off by the 300 s session limit after 641 passes; it was discarded and repeated in two halves.
- Native AOT on linux-x64, published locally with `LiteDB.AotTestHost`, only this slice's tests: 36 of 36 passed on net8.0 and on net10.0.
- Guards against `ed0799232`: size, contracts, fault points, coverage and reachability passed.

Evidence: `review-mutations.txt`, `review-tests.txt`, `aot-net8.0.tsv`, `aot-net10.0.tsv`.

The existing defects are filed as litedb-org/LiteDB#3190, #3191 and #3192 and are not changed here.
