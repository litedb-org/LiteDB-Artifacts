# Slice 2: compact codec without copies

- **Branch:** `v6/wip-perf-s2` at `0fc4d7c98` (one commit; `f6aa66317` was the reviewed version), parent `ed0799232` (`v6/perf-sourcegen`).
- **Hosted CI:** litedb-org/LiteDB run 51205448563 on `f6aa66317`: success, 35 jobs passed on the first attempt. 4 were skipped: the macOS build, macOS tests, Linux ARM64 tests and the repro runner do not run in this tier. macOS and Linux ARM64 were covered only by the Native AOT parity jobs.
  - Earlier run 51199973017 on `5a54f8708` failed three Native AOT parity jobs (shard 2). Cause: a new test, `CompactWriteBuffer_Tests`, compared nested byte arrays with a FluentAssertions call that needs reflection Native AOT does not support. I changed that assertion to an exact ordered text comparison. The known-differences list was not touched. My second dispatch replaced this run before all its jobs had finished.
- **Allocation report:** JKamsker/LiteDB run 51200024804, success. It measured `5a54f8708`, whose library code is identical to `f6aa66317` (only one test differs). Baseline `ed0799232`, with BSON-storage columns. The workflow cannot be dispatched on litedb-org because it is not on that repository's default branch, so it ran from the fork's `v6/perf-sourcegen` with `candidate_repository=litedb-org/LiteDB`. Nothing was pushed to the fork.
- **New public API:** none.
- **Evidence:** `perf-s2-evidence/` (report and raw results, cross-build proof program and log, local test split).

## What changed
- **Reading:** `CompactDocumentReader` is now a bounded cursor over the stored blocks. It no longer copies the payload first. `CompactDocumentDecoder` builds owned documents from it, and `BorrowedDocumentReader.Compact.cs` lets filters, sort and group keys, projections and counts read stored values as they do for BSON.
- **Writing:** `CompactDocumentWriter` encodes into one rented buffer (`CompactDocumentBuffer`), sized from the BSON length.
- **Entry point for slice 6:** see "After the review", point 3. The version described in the first hand-over (`Open`, `Close`, depth arguments) is gone.

## After the review (`r-perf-s2.md`)
No hosted run was made for this version, as agreed. The hosted CI and allocation report below are for `f6aa66317` / `5a54f8708`.

1. **Allocation test.** The insert and update cases are gone. `Encoding_and_storing_a_document_allocates_no_payload` measures `PrepareWrite` plus `Write` into one page.
   - Result: medium 392 bytes, heavy 448 bytes, the same on net8.0 and net10.0. Parent: 2,056 and 17,120 on net8.0, 1,664 and 16,792 on net10.0. Limits: 750 and 1,000. No limit of an existing case was raised.
   - "Heavy insert" and "update" used the unsuitable method too, so they were replaced as well.
   - The class passes alone (3 runs per framework), inside the larger selection, and 25 times in random order in one process (250 cases per framework). All 10 cases fail on the parent, on both frameworks.
   - This no longer measures a whole insert. The allocation report does.
2. **Damaged field counts.** Capacity is capped at 1,024, as for arrays. The reviewer's payload is a test, for whole and projected reads. Limit 4 MB; it was 135 MB.
3. **Cursor misuse.** The cursor now checks its protocol in every build. Misuse throws `CompactCursorMisuseException` (internal). That type is not treated as damage, so a bug in a reader is never reported as a corrupt document.
   - **Entry point:** `reader.Compact.Read(discriminator, catalog, utcDate, collection, address, ref consumer)`, where the consumer is a struct that implements `ICompactDocumentConsumer`. This method opens the payload, runs the consumer, closes the payload and reports damage. `Open` and `Close` are private, so a reader cannot forget them.
   - **Inside the consumer:** `EnterDocument()`, then for each `MoveNext()` either `SkipValue()` or `ReadType()` and the read of that type. Arrays use `EnterArray()`, which works the same way. There are no depth arguments.
   - **Warning for slice 6:** do not run user code (constructors, setters, converters) inside the consumer. `InvalidOperationException`, `ArgumentException` and similar types from user code would be reported as a corrupt document. Read the values first, or catch and rethrow outside.
   - **Reviewer's table:**

     | Misuse | Now |
     |---|---|
     | Read a string as Int32 | throws at the read |
     | `MoveNext` twice without reading | throws at the second `MoveNext` |
     | Iterate a copy | the outdated one throws, for `MoveNext` and for `Name` |
     | Stop early without `Close` | throws when the consumer returns |
     | Constant depth | cannot be written any more; the cursor counts. Tested at 64 and 65 levels, and with 200 siblings |
     | Read a type but not its value | throws at the next `MoveNext` |
     | No `Open` | throws at the first call |

   - **Limit:** two copies are told apart only after one of them has moved. Until then they are equal, and using either is correct.
   - **Cost:** no allocation per document. Tests check that validating a whole document allocates nothing beyond opening its page, with and without a schema. The cursor object itself, one per reader that meets a compact document, grows by 8 bytes, from 56 to 64.
4. **Missing tests.** One case each for an unselected duplicate name and for clearing the buffer when it grows. The third mutant cannot be caught: `StringEncoding.UTF8` and `StorageSchema.Utf8` are both `new UTF8Encoding(false, true)`, so removing the argument changes nothing. I therefore removed my extra overload, and `BsonFieldNameCache.cs` is back to the parent's version. A new test refuses an invalid name after the valid one was cached. It catches a really lenient decoder.
5. **Nits.** `BsonArray` takes the decoded list without copying it (the list is new and nobody else holds it). `Reset` clears the buffer.
6. **Native AOT.** Published the parity host locally for linux-x64 on net8.0 and net10.0, from `0fc4d7c98`, and ran the seven affected test classes: 158 of 158 passed on each. The other platforms were not run.

- **Mutants for this version:** 18. Fifteen were caught at once. Two survivors led to new tests that catch them. The last one showed that a re-entry check was redundant, so I removed that check.
- **Comparison with the parent, repeated:** the reviewer's harness, with its skip section ported to the new entry point, on net10.0 and on the netstandard2.0 build.
  - Codec: 20,000 documents and 120,000 reads. Payloads, schema fingerprints, results and refusals are identical (62,957 refusals on each side). Whole, projected and skipping reads agree on all 119,371 compact payloads.
  - Queries: 24,000 and 11,200 random queries, identical output.
  - Damaged files: 6,000 queries on 500 files, same row counts, values, exception types and error codes. The message text differs in 71.
  - Snapshots: 108 paused queries, all correct. Rented buffers: no document text left in the pool after 400 writes, 42 of them failed.
  - Stored files: the 12 unencrypted files are identical outside the header page. The 4 encrypted ones cannot be compared byte for byte.
  - Evidence: `perf-s2-evidence/after-review/`.
- **Oversized vector:** not touched.

## Why it is safe
- **Stored bytes:** unchanged.
  - `CompactEncoderParity_Tests` compares generated and edge-case documents with a frozen copy of the old codec, and with a recorded payload.
  - A deterministic workload (inserts, updates, deletes, rollback, two collections, one index) was run on the parent and on this build in Auto, Compact and Legacy mode. The unencrypted files differ in 24 bytes of header page 0. Two runs of the parent differ in the same 24 positions. Encrypted files cannot be compared byte for byte, so they were compared by content.
  - Each build then read and extended the other build's files, plain and encrypted, with equal query digests.
- **Damage checks:** all kept, also for skipped fields: length, count, depth, strict UTF-8, names, duplicates, booleans, decimals, bitmap padding, trailing bytes. Tests damage every byte, truncate at every length, and use hand-made malformed payloads, on the whole, projected, skipping and borrowed paths, against the old codec.
- **Buffer ownership:** the writer owns the buffer, then the write plan. `Insert` and `Update` dispose the plan on every path. Used bytes are cleared before the buffer returns to the pool. A test counter checks commit, rollback, BSON fallback, encoder failure and hitting the size limit in the middle of an insert or update.
- **Lifetimes:** the cursor copies values out. Nothing it returns points into a page.
- **5.0.21:** `scripts/test-compact-compatibility.py` passed (plain and encrypted).
- **Fuzz (bounded, local):** `compact-codec` and `query`, 300 steps each, passed.

## Damage in a field the query does not read
- **BSON:** goes unnoticed. BSON skips text without checking it, and only fails when the field is read (`DecoderFallbackException`).
- **Compact:** refused by every query that reads the document, as before this slice.
- **My decision, not the owner's:** keep the stricter compact behaviour, because the task says documents refused before must still be refused. It costs a UTF-8 check for each skipped text and no allocation.

## Bugs found and fixed before hand-over
- An empty string as the last value of a payload threw `NullReferenceException`. An existing differential test found it. There is a new test for zero-length values at the end of the last block.
- A payload that ended in the middle of a decimal, or in the header length, was refused, but only through a `NullReferenceException`. It is now an explicit check, and the truncation test asserts that.

## Tests
- **Failing on the parent:** all 10 `CompactAllocation_Tests` cases, and the three mixed/Unicode cases in `CompactBorrowedRead_Tests` (documents were materialized).
- **Passing on the parent, as intended:** encoder parity, the recorded payload, and both unread-damage tests.
- **Mutants, all caught:** no UTF-8 check when skipping, no duplicate check, no trailing-bytes check in the borrowed path, insert not returning its buffer, decimal skipped unchecked.
- **Local focused runs** on `0fc4d7c98`: 2,136 distinct tests on net8.0 and on net10.0, 0 failed, 1 skipped each. Solution build with 0 errors and 998 warnings, as on the parent. Guards pass.
- **Earlier local focused runs** on `5a54f8708`: 2,092 distinct tests on net8.0 and on net10.0 (codec, query, vector, rebuild, upgrade, encryption), 0 failed, 1 skipped each. The changed test was re-run on both frameworks for `f6aa66317`.
  My first run put everything in one session and was aborted at the 300 s session limit on both frameworks (no failures up to then). I split the selection. No limit was changed.
- **Changed assertion:** `FullDocumentScan_Tests`, only the `Nested.Value` counters in Compact and Auto mode. They now equal the Legacy counters (64 borrowed, 40 materialized), because compact documents no longer fall back to full decoding. Ledger entry: `compact-borrowed-evaluation-full-scan-counts`. The coverage checker warns that this entry matches no finding, because it does not detect changed expected values. That is a warning, not a failure.
- **Build:** 0 errors in the solution (Release, `TestingEnabled=true`), with the same set of warnings as the parent. Production library builds passed for net8.0 and netstandard2.0.
- **Guards** against `ed0799232`: coverage, fault points, reachability, contracts and file size pass.

## Allocation, bytes per operation (net8.0, doc API)

| entity | operation | before | after | after/before |
|---|---|--:|--:|--:|
| small | insert_single | 30,904 | 29,881 | 0.97 |
| medium | find_by_id | 27,470 | 26,416 | 0.96 |
| medium | scan_filter_1pct | 37,222k | 7,580k | 0.20 |
| medium | scan_all | 34,103k | 22,845k | 0.67 |
| medium | count_filter | 43,302k | 7,393k | 0.17 |
| medium | projection_range | 512k | 158k | 0.31 |
| medium | order_by_top10 | 38,717k | 9,437k | 0.24 |
| medium | insert_single | 34,634 | 32,765 | 0.95 |
| medium | insert_bulk | 23,479k | 21,602k | 0.92 |
| medium | update_bulk | 24,135k | 22,259k | 0.92 |
| heavy | find_by_id | 37,071 | 32,881 | 0.89 |
| heavy | scan_filter_1pct | 112,119k | 8,543k | 0.08 |
| heavy | scan_all | 108,997k | 66,374k | 0.61 |
| heavy | count_filter | 118,200k | 7,946k | 0.07 |
| heavy | projection_range | 1,258k | 160k | 0.13 |
| heavy | order_by_top10 | 113,691k | 10,035k | 0.09 |
| heavy | insert_single | 46,693 | 37,759 | 0.81 |
| heavy | insert_bulk | 28,371k | 19,428k | 0.68 |
| heavy | update_bulk | 24,458k | 15,516k | 0.63 |

- **Worse than the parent:** at most 0.16 % on either framework, 16 to 17 bytes per operation: `find_by_id_1doc` (small and medium) and small `query_index_eq`. I attribute it to the new fields on the reader objects; I did not trace it. Small scans also grow by 91 to 184 bytes per 10,000 documents.
- **Still above 5.0.21** (doc API): single writes of medium (1.05) and heavy documents (1.09 to 1.11), `query_index_eq` (1.10 to 1.15), empty transactions (1.50). Other slices own these.

## Decisions (mine)
- Skipped fields stay fully validated (see above).
- Separate files for cursor, field and array iterators, decoder and buffer, instead of the plan's `CompactValue.cs`.
- Consumers are structs behind one `Read` method, so that opening, closing and damage reporting exist once.
- Arrays reserve at most 1,024 items up front, so a damaged count cannot reserve much memory.
- Name sets for the duplicate check are reused per nesting depth, and dropped above 256 names.

## Edits outside the plan's file list
- `BufferReader.cs`: `ReadDecimal` calls a shared `ToDecimal`, now in the partial file. Same check, same exception.
- `DataService.cs`: besides the write part, two small internal properties next to `ReadDocument` (`ReadSchemas`, `CollectionName`). Slice 1 changes that area, so expect a small merge conflict.

## Not done
- The failed compact attempt for small single writes stays, as planned for slice 3.
