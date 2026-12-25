# Slice 6: read generated entities without building documents

Branch `v6/wip-perf-s6` on `origin`, one commit `65313afa2e70acebf6e07e2c88e19c9f8ed5679d` on `04d1b7ed06ea473d7ef0d2c1a460b8fdf914154b`
(slice 4 cherry-picked onto `6e4acc71a`). Reviewed and approved as `b3c173a2c`; the current head adds the review points only.

## After the review

1. **Minor 1, docs.** Behaviour kept. `docs/AOT.md` now promises equal results and exceptions for the rows a query *returns*, and says that a
   filtered scan can pass over a row it does not return even when a field the filter does not read is damaged.
2. **Minor 2, tests.** `GeneratedReadRules_Tests`, one test per rule. Each was run with its rule removed, on net8.0 and net10.0
   (`perf-s6-evidence/rules-broken.txt`):

   | Rule removed | Test that fails |
   |---|---|
   | The `Into` guard | `Into_copies_whole_documents_and_not_mapped_rows`, both formats |
   | The safepoint in `LoadResults` | `A_scan_releases_the_pages_of_rows_it_has_returned` (304 pages, limit 60) |
   | The slot reset for a repeated BSON name | `A_repeated_BSON_name_replaces_the_earlier_value_whatever_the_types` |

3. **Nits.** `check_reachability.py` finds array-typed properties and fields and array conversion operators under their real names. With the
   reviewer's comparison, `AesStream.Salt`, `BsonVector.Values`, `Query.VectorTarget`, `BsonValue.AsBinary` and `AsVector` are back.
   The docs say that a `ReadTransform` set during a query of a generated collection applies from the next query on.
4. **Transaction handle.** `LiteTransaction.Query` allocates no closure. Same checks, same order, same binding; 4 lines added and 3 removed.
   `Query_through_a_transaction_handle_costs_one_wrapper_more_than_the_engine` measures 32 B over the engine query (limit 60). Without the
   change it is 136 B and the test fails, on both frameworks.

## What changed

A query on a generated collection that returns whole entities no longer builds a `BsonDocument` per row.

1. The generated map now also holds its field names and a second method, `ReadExecutionN(GeneratedDocumentReader, options)`.
2. The collection passes the field names with the query, through an internal overload of `LiteEngine.Query`.
3. The engine decodes those fields from the page into typed slots (`MappedValues`). It hands them on in a `MappedRow`, an
   internal `BsonDocument` without elements, so the pipeline and `BsonDataReader` stay as they are.
4. The collection calls the generated method with the slots and gets the entity.

New library code is in `Engine/Query/Mapped/`, `DatafileLookup.Mapped.cs`, `BufferReader.Names.cs` and
`GeneratedDocumentReader.cs`; the emitter is `GeneratedReadEmitter.cs`.

## Why it is safe, by the conditions of the brief

1. **User code outside the engine.** Step 4 runs in the collection, after the engine's `MoveNext` has returned. Exceptions of
   setters and constructors reach the caller unchanged and the database stays usable.
2. **Declaration order.** All values are in slots before the entity is created, and both generated methods come from one
   routine that walks the properties in declaration order.
3. **Nothing on `Query`.** The field names are an argument of the call. `ToDocuments()` and `ExecuteReader()` do not pass them.
4. **Same results.** One slot converts like the `BsonValue` property it replaces. Unusual types fall back to that property, so
   conversion errors have the same type and text. Fields the entity lacks are still validated, and damaged payloads fail
   with the same exception as on the document path.
5. **Lifetimes.** Slots hold only scalars and objects of their own. The page reader is released before the row is returned.
   A query reuses its row, except while a setter that uses the same query is still reading it.
6. The compact decoder is an `ICompactDocumentConsumer` for `reader.Compact.Read`.

Documents are still used for: projections, includes, grouping, vector score, `INTO`, `ReadTransform`, filters or sort keys that
cannot run on stored bytes, `ToDocuments()`/`ExecuteReader()`, shared and coordinated connections, derived or user-written
engines, and maps compiled by an earlier generator.

## New public API (generated code only)

- `LiteDB.GeneratedDocumentReader`, sealed, no public constructor. Each member takes `int field`:
  `HasValue`, `IsNull`, `IsString`, `ReadValue`, `ReadBoolean`, `ReadInt32`, `ReadInt64`, `ReadDouble`, `ReadDecimal`,
  `ReadString`, `ReadBinary`, `ReadDateTime`, `ReadGuid`, `ReadObjectId`, `ReadStringList`, `ReadStringArray`.
- `GeneratedEntityMap<T>(Func<T, GeneratedExecutionOptions, BsonDocument>, Func<BsonDocument, GeneratedExecutionOptions, T>, string[], Func<GeneratedDocumentReader, GeneratedExecutionOptions, T>)`.

Both are documented as meant for generated code. They are not hidden from IntelliSense, because the repository does not do
that for comparable members. The reader throws `InvalidOperationException` when used outside the read method.

## Tests

- `MappedDecoderParity_Tests`: slots against the whole document, for every BSON type, field order, name case, duplicate and
  missing names, block boundaries, and damaged bytes, in all three storage forms (BSON, inline names, schema).
- `GeneratedRead_Tests`, `GeneratedReadUserCode_Tests`: a real database compared with the same database read through
  documents (`ReadTransform = (c, v) => v` forces them). Covers fallbacks, reused queries, early dispose, two interleaved
  readers in one transaction, setters that throw `IOException`, `InvalidOperationException` and `ArgumentException`,
  setters that query, write to the same database or advance their own query, and damaged files.
- `GeneratedReadAllocation_Tests`: 11 cases, the transaction handle above and these 10. The 7 per-row cases fail when documents are forced (checked on net8.0 and net10.0;
  the parent has no such constructor to call). The 2 `FindById` cases read one database through this map and through one that only reads
  documents, and need a saving of 100 B; measured 808 B (BSON) and 368 B (compact). The last case limits what a database adds to an engine query.
- `LiteDB.AotTests`: `BsonCompatibilityVector` compares direct reads, the document path and runtime mapping over BSON and
  compact storage. `GeneratedReadParityTests` crosses every model with every stored type. `GeneratedLanguageVersionTests`
  compiles the generated code as C# 8 to 12.
- Fuzz target `mapper`: its entity now has every supported member kind, so it reaches all new `api:` markers. New values are
  derived from the old ones, so recorded inputs keep their meaning. It compares with the entity runtime mapping reads
  from its database; before, it compared with one mapped from an in-memory document, whose dates stay UTC.
- No existing assertion was changed, so there is no coverage-ledger entry.

Allocated bytes per row (per call for `FindById`) on net8.0; net10.0 differs only for the sort (2,656). An entity is 88 B plus a 48 B name.
"Before" was measured on this branch with documents forced, before the wrapper change below:

| Case | Before | After |
|---|---:|---:|
| Read all, BSON / compact | 1,214 / 1,037 | 349 / 348 |
| Filter, BSON / compact | 1,225 / 1,048 | 419 / 418 |
| Read all with 10 tags, BSON / compact | 2,719 / 2,107 | 895 / 893 |
| Order by, BSON | 3,546 | 2,681 |
| `FindById`, BSON / compact | 7,712 / 7,224 | 6,752 / 6,704 |

## Checks

- Release build of the solution (`TestingEnabled=true`, as in CI): 0 errors, no warning the parent does not have.
- Focused tests on the current head: 3,958 test runs on net8.0 and again on net10.0, all passed. They include every test with `Process` in
  its name (42 for transactions, 406 others) and the 198 shared-mode transaction tests. Two filters first ran into the 300 s
  session limit and were cut off; I do not count those runs, and repeated them completely in 13 smaller groups.
- As a Native AOT binary (local test host, linux-x64, net8.0 and net10.0), current head: the 177 tests of the mapped read all passed. Of
  the 316 transaction-handle tests 220 passed; the other 96 open a shared connection, which LiteDB refuses under Native AOT
  on Unix. All 96 failed with that refusal, which the CI gate accepts as well.
- `scripts/validate-aot-feature-parity.sh` on linux-x64, net8.0 and net10.0, current head: passed, no diagnostics, identical output from the
  regular, trimmed, Native AOT and whole-library builds. Every generated read in it takes the new path.
- Current head: `LiteDB.AotTests` 104 passed; `LiteDB.Fuzz.Tests` 146 passed on each of net8.0 and net10.0.
- On the current head: coverage, fault points, reachability (static, and with fuzz runs of `mapper`, `compact-storage`, `compact-codec` and
  `transaction-handle`), contracts, size, regression proof, net proof and the 241 tests of the guard scripts: passed.
- Not run locally: the whole suite. No hosted run of this head, as agreed.

## The first report found a regression, now removed

The first pushed commit (`f32de04fd`, allocation run 51268151585) made most single-document queries that do not use the new path 104 to
120 B worse: 48 B for a closure, 32 B for iterator parameters and 40 B for new fields. Now `UnboundEngine.Query` has no
closure at all (it enters the same binding mask as `Call`), and generated rows have an iterator of their own.
The 40 B of fields remain; the removed closure and delegate were 96 B.

## Allocation report

`JKamsker/LiteDB` run 51272088512 (success): baseline `04d1b7ed0`, candidate `0b625803d`. The final commit has the same library.
148 rows per framework. Bytes per operation, generated collections:

| Row | net8.0 | net10.0 |
|---|---:|---:|
| scan_all small | 11,408,612 -> 4,368,452 (-62%) | 11,408,528 -> 4,368,432 (-62%) |
| scan_all medium | 18,546,716 -> 5,137,828 (-72%) | 18,546,644 -> 5,137,812 (-72%) |
| scan_all heavy | 71,904,516 -> 57,025,572 (-21%) | 71,904,432 -> 57,025,552 (-21%) |
| scan_filter_1pct medium | 1,990,367 -> 1,855,527 (-7%) | 1,990,221 -> 1,855,509 (-7%) |
| find_by_id small | 8,293 -> 7,605 (-8%) | 8,229 -> 7,605 (-8%) |
| find_by_id medium, one document in the collection | 8,400 -> 6,600 (-21%) | 8,336 -> 6,600 (-21%) |
| find_by_id small, in a transaction | 4,247 -> 3,559 (-16%) | 4,183 -> 3,559 (-15%) |
| query_index_eq small | 12,421 -> 11,693 (-6%) | 12,325 -> 11,661 (-5%) |

Rows that are worse:
- `doc/small/tx_handle_find_by_id` +40 B (+0.4%) on both. This one was real: transaction handles do not pass through
  `UnboundEngine`, so they paid for the new fields without the saved closure. Fixed after the review; not measured again with the report.
- `doc/heavy/projection_range` +189 B (+0.2%) on net8.0.
- On net10.0 nine others by at most 0.5%: `projection_range` in eight variants (+8 to +398 B) and `generated/medium/count_filter`
  (+64 B of 1.8 MB). Traced below: only the +8 B on mapped projections is a real cost.

## The rows that rose, traced (on `b3c173a2c`)

A small program (not the harness) ran parent, head and a prototype in 12 processes each per framework, 2,000 documents.
Program and raw output: `perf-s6-evidence/`. Usual bytes per query, parent -> head:

| Query | net8.0 | net10.0 |
|---|---:|---:|
| mapped projection | -56 | **+8** |
| generated projection | -104 | -40 |
| document projection | -104 | -40 |
| count with a filter, all three APIs | -64 | 0 |
| find by id through a transaction handle | +40 | +40 |

- **Fixed cost, +8 B per query:** the three mapped `projection_range` rows on net10.0. A likely source is the new field in
  `LiteQueryable`, because `Select` creates a second one. net8.0 hides it because the removed closure saves more there.
- **Noise:** the other six rows.
  - `generated` projections and counts: a process repeats one value exactly, but a few processes settle 112 to 600 B higher, on the
    parent too. The report has two processes per side, so one such process moves the median. I did not find what differs in them.
  - `doc` projections: in the report the values still fall by 3 to 6 KB over the three runs of a process, and the processes
    differ by up to 1.4 KB. In the small program they are exact, and lower than on the parent.

**The 40 B through a transaction handle are recovered by the change now on the branch.** `LiteTransaction.Query` passed a closure to
`Dispatch`. The overload with a state and a cached delegate, which `TransactionReader` already uses, needs none. Measured with a prototype:

| Find by id through a handle | Parent | Head | Prototype |
|---|---:|---:|---:|
| net8.0 | 8,760 | 8,800 | 8,696 |
| net10.0 | 8,696 | 8,736 | 8,632 |

## Hosted CI

- Run 51268147043 on `f32de04fd`: I cancelled it after the allocation regression above.
- Run 51272083302 on `0b625803d`: one real failure, then cancelled by me. `Find_by_id_builds_no_document` (compact) allocated
  7,108 B as Native AOT on net10.0 linux-arm64, over an absolute limit of 7,020 B. I first put this down to runtime
  differences and compared with a second database. The next run showed the likely cause: random index levels.
- Run 51280399617 on `30b8c4f0a`, finished: 127 jobs passed, 6 skipped, 7 failed. The 7 are the six Windows x86 test jobs
  and `Safety evidence`, which only reports those six. Two tests failed:
  - `WritePathAllocation_Tests.A_started_sequence_allocates_only_the_id` in all six (5,600 B against 3,200 B). Slice 3's known 32-bit
    failure; this slice does not touch it, and `origin/v6/perf-sourcegen` (`dd57fadd9`) has the changed test.
  - `Find_by_id_builds_no_document` (compact) in one of them, .NET 10 on windows-latest: "saved" -276 B. **A fault of this slice's test.**
    It built one database per map. Index levels come from one generator shared by the whole process, so the two
    databases had different levels, and one seek visited more index nodes (176 B each on x64, 152 B on x86). Now both maps
    read the same database. Over 60 different layouts per format and framework the total moved by 600 B and the saving
    was the same every time. The 100 B threshold was not changed.
- The approved commit differed from `30b8c4f0a` only in that test; the current head adds the review points. It has **no hosted run yet**: on
  this base the x86 jobs cannot pass, so the next full-tier run belongs on the rebased commit.

## How slices 8a and 8b extend the read method

- `GeneratedReadEmitter` writes both methods. `AppendProperty` and `GetExpression` never name a document or a reader; they
  use a `FieldSource`, which knows how to address a field. A new kind of member is added once there, and both paths get it.
- **Constructors and records (8b):** all values are available by position before the entity exists, so only the assignment
  part changes: read into locals, call the constructor, then assign the rest.
- **Lists (8a/8b):** array items already live on one list per document (`MappedValues.AddItem`), and a slot stores the first
  position and the number. Other element types need a typed accessor for an item next to `ReadStringList`.
- **Nested entities (8a):** today a nested document is one slot with a complete `BsonDocument` (`ReadValue`). Give
  `MappedFields` child field sets, let both decoders fill a child frame on the item list, and let a slot point to it like
  an array does. Lists of entities are then a list of such frames. The decoders' rules for unknown fields stay the same.

## Decisions (mine, not the owner's)

- Typed slots in the engine and construction in the collection, instead of calling generated code from the engine.
- Only LiteDB's own local engine returns rows. Shared mode buffers results by document size, so it keeps documents.
- For a filtered whole-entity query, rows replace the strategy that decodes each document once and filters it. The stored
  bytes are now read twice for matches, but nothing is built for the others.
- A `ReadTransform` set while a query runs applies to later queries of a generated collection.
- `check_reachability.py` read `byte[] ReadBinary(` as a member named `byte`. I corrected its patterns and added a test.

## Not done, and open points

- Shared and coordinated connections still build documents.
- `FindById` creates its row and slots on every call. Most of its cost is opening the query.
- About 210 B per row are left besides the entity and its name. By the traces they are the index node with its key (about
  145 B) and a page slice (32 B), not code of this slice.
- Generated code for a `Dictionary<string, object>` member needs C# 9. That was so before; the language-version test includes
  such a member only from C# 9 on.
