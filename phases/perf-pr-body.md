Reduces allocation and time on the common paths and lets the source generator read entities without building a `BsonDocument`. On top of #3184.

## What changed
One commit per topic:
- **Index:** a seek no longer creates an object per visited node.
- **Compact documents:** read and written without copying or fully decoding them; filters read only the fields they need.
- **Writes:** no iterators, closures or hash sets per document; compact storage is skipped early when it cannot save space.
- **Opening a query:** plans share field sets instead of copying them.
- **LINQ on generated collections:** translations are cached, except for types from unloadable assemblies.
- **Transactions and commits:** smaller tables, and no copy of the header page for every new page.
- **Expressions:** compiled only when they run, so searching for a new value no longer compiles code. Fixes #3198.
- **Generated reads:** mapped fields go straight from the stored bytes into the entity.
- **Page addresses:** compared without boxing.
- **Measurement:** a manual, report-only speed workflow. It has no thresholds and is not a required check.
- **Generated mapping for more types:** nested classes, arrays, lists, sets and dictionaries to any depth, records, constructors, init-only and `required` members. They are read without a `BsonDocument` too, except dictionaries. Stored documents are the same as with runtime mapping.
- **Transactions:** `transaction.GetGeneratedCollection<T>(name)`, so a transaction can use typed entities under Native AOT.
- **Filters that most rows match:** a generated collection now reads such a row once instead of twice.
- **Damaged documents:** a filter now judges a row the same way wherever it is in the result.

## Results
Measured on `5364fe718`, before the last four points above were added. They are not measured yet; that follows once this branch is on top of the finished v6 stack.

Time per operation, Linux x64, .NET 10, `DurableCommits=false`. "Entities" are generated ones, except in the 5.0.21 column, which has only runtime mapping.

| Operation | 5.0.21 | before | after |
|---|--:|--:|--:|
| Find by `_id`, small | 38.9 us | 24.1 us | 11.6 us |
| Find a new value through an index (`Query.EQ`), small | 497 us | 503 us | 21.9 us |
| Same with LINQ, small | 52.5 us | 43.7 us | 18.5 us |
| Read 10,000 entities, small | 22.8 ms | 15.3 ms | 5.8 ms |
| Read 10,000 entities, medium | 52.6 ms | 35.1 ms | 16.0 ms |
| Read 10,000 entities, large | 121 ms | 76.6 ms | 54.0 ms |
| Filter 1 % of 10,000, medium | 28.8 ms | 27.9 ms | 12.0 ms |
| Bulk insert per entity, small | 13.8 us | 13.9 us | 6.0 us |
| Single insert, small | 112 us | 137 us | 107 us |

- **Memory:** none of the 148 measured operations allocates more than before. The median is 25 % of `v6/phase6-aot` and 19 % of 5.0.21.
- **Lookups by `_id` from 1 to 1,000 callers:** 1.4 to 3.3 times as many per second as before, 1.5 times or more than 5.0.21.
- **Durable single inserts:** 4 to 8 % more per second on Linux (median per framework). Windows shows no gain, because the disk sync dominates.

## Still slower
- **Single inserts and deletes against 5.0.21:** up to about 2.7 times (inserts) and 5 times (deletes) as long. v6 was already that slow before this PR: it writes its log to the disk, and 5.0.21 mostly left it in the operating system's cache.
- **Many concurrent inserts against 5.0.21:** 0.06 to 0.8 of its rate, for the same reason.
- **Counting and projecting large documents (a 1,000-character text, two lists and a nested dictionary):** 1.3 to 1.7 times 5.0.21, but 2 to 3 times as fast as before.
- **A filter on a generated collection that returns every row of large documents:** 11 to 16 % slower than without generated reads, because each match was read twice. Such rows are now read once, not measured again yet. At 1 % matches there is no difference; smaller documents gain 7 to 16 %.
- **Durable inserts on Windows with 256 or more thread-pool callers:** 4 of 64 cells are 4 to 13 % slower. The runs vary, so this may be noise.

## New public API
For users:
- `GetGeneratedCollection<T>(name, autoId)` on `ILiteTransaction`. It is an extension method, so other implementations of `ILiteTransaction` keep compiling. They support it by implementing the new interface `ILiteGeneratedCollectionProvider`; otherwise the call throws `NotSupportedException`.

Only for generated code:
- `GeneratedDocumentReader`, a class with `HasValue`, `IsNull`, `IsString`, `NextItem` and these methods: `ReadValue`, `ReadBoolean`, `ReadInt32`, `ReadInt64`, `ReadDouble`, `ReadDecimal`, `ReadString`, `ReadBinary`, `ReadDateTime`, `ReadGuid`, `ReadObjectId`, `ReadStringList`, `ReadStringArray`, `ReadSingleArray`, `ReadDocument`, `ReadItems`.
- Two more `GeneratedEntityMap<T>` constructors: one takes the field names and the direct read method, the other also takes the nested entities.
- `BsonMapper.RegisterGeneratedNestedMap<T>`.

Maps from an older generator keep working and read documents.

## What a user could notice
- `$database` reports fewer `compiledExpressions`, because it counts only what was compiled.
- A filtered read of a generated collection can pass over a row it does not return even if an unrelated field of that row is damaged. Reading that row still fails.
- **New build error `LDBSG004`:** a property that another source generator adds, such as `[ObservableProperty]` of CommunityToolkit.Mvvm, is not visible to this one. It was left out of the stored documents without a message; now the build fails and names it. Builds that skip analyzers do not check this. Visual Studio does that when it builds only to start the program; `docs/AOT.md` lists the settings.
- **Hidden setters:** if a class of another assembly has a private or internal setter, generated code calls it like the runtime mapper, but only for a property that the constructor takes. Any other property with such a setter is an error. This needs .NET 8. Before that, a class behind a reference assembly can keep what its constructor made of a value, for example the hash of a hash.
- **More derived objects:** generated code refuses to store an object of a class derived from the declared one, because it could not read it back. The runtime mapper stores its type name.
- **`[BsonCtor]`** now counts for generated classes. Before, the parameterless constructor was always used, so such a class can store one more property. No generator with the old behavior was released.
- **Repeated fields:** LiteDB never writes a field twice, but a damaged BSON document can have one. `Find` now filters by the last value, which is also the one in the document. Queries that read only some fields, such as `Count` with a filter, take the first value. Both are as in 5.0.21.
- **Dates beyond the valid range:** a filter now treats them as the nearest valid date, as `docs/recovering-unreadable-dates.md` promises. Before, it failed.
- A `ReadTransform` set while a generated query runs applies from the next query on.

## Not covered
- Shared and coordinated connections, projections, `Include`, grouping and vector scores still build documents.
- Generated code still refuses structs, `TimeSpan`, `Uri`, interfaces and abstract classes as members, and `BsonRef`. The build names the member and the reason.
- #3197 and #3199 are older bugs and not fixed here.

## Tests
- **Full CI failed on the current head `9e938ed3d`:** 131 jobs passed, 3 failed and 6 optional ones were skipped. One Windows x86 job (.NET 10) reached its time limit. The cause is in the counters of the test build, not in this PR (see Evidence). It has not passed on this head yet: the next Full CI runs after this branch has moved onto the v6 stack, with corrected counters. The two allocation tests that failed on x86 one commit earlier pass there now (see Evidence). Full CI passed on `80d1dc0d6`, before generated mapping for more types: 134 jobs, 6 optional ones skipped, including x86, ARM64, macOS and Native AOT. The fuzz smoke run passed with the same library.
- Results, errors and query plans match the base over 120,000 random queries per framework. Generated, mapped and document reads agree over 30,000 random queries.
- Random classes give the same documents and entities with generated and runtime mapping: 4,287 with constructors, and 4,800 of another assembly with hidden setters. In 4,800 more, whose setters throw or whose getters have side effects, 4 differ: another getter ran before the exception.
- Taking out any one change makes its own allocation tests fail.

## Safety / regression evidence

- **Contracts and risk:** six contracts are implicated. For each: what stays, and what changed on purpose.
  - `query-meaning`: results, errors and plans stay. Expressions now compile on first execution, generated LINQ translations are cached per mapper without captured values, and generated entities are read from the stored bytes. More types are mapped by generated code (`NestedMappingTests`, `ConstructedMappingTests`, `HiddenSetterTests`). A filter judges a repeated field and a date out of range like the document (`DamagedFilterField_Tests`).
  - `historical-input`: the stored formats stay. Compact encoding that cannot win is skipped earlier, with the same format chosen (`CompactPrecheck_Tests`).
  - `durable-ack`: page order in the log, confirmation and sync points stay (`TransactionPersistOrder_Tests`). The page and snapshot tables are new, and a new page no longer copies the header first: the buffer is requested before the header changes.
  - `recovery-generation`: recovery rules stay. The checkpoint check reuses one page object for all log frames, with the same result as one per frame (`TransactionReuse_Tests`).
  - `reader-snapshot`: an open cursor keeps its snapshot while others write. Snapshots now live in an array in creation order.
  - `safety-machinery`: two manual, report-only workflows are new (allocation and speed). `check_reachability.py` now finds members with array types. The new public types and one new fault point are registered. No existing workflow, filter, timeout or partition changed. In the fuzz harness, a shard is no longer ended because another run is over the artifact budget, and a finished run is always judged.
- **Prior states and interactions:** covered are files written by released versions, all three storage modes, open cursors during writes, reused and safepointed transactions, failed commits, user setters that call back into the same database, maps from an older generator, transactions with generated collections, and classes from other assemblies, reference assemblies and other source generators.
- **Failure outcomes:** by failure model; the `device` model is not claimed.
  - `corrupt-input`: damaged data is refused with the same exception type and code. Some message texts differ. Tests damage every byte and every length of compact and generated reads (`CompactDecoderParity_Tests`, `MappedDecoderParity_Tests`, `MappedNestedDecoder_Tests`). The intended differences are under "What a user could notice". A page that cannot be read or has a wrong checksum ends a query and is not read again (`GeneratedReadFilter_Tests`).
  - `exception`: a failure while a page is created leaves the header unchanged (`NewPageFailure_Tests`). Exceptions from user constructors and setters reach the caller unchanged, and the database stays usable (`GeneratedReadUserCode_Tests`, `HiddenSetterTests`). A failed compilation is tried again on the next use. Rented buffers go back cleared after a failure too (`CompactWriteBuffer_Tests`).
  - `process-death` and `modeled-power-loss`: no new claim; the existing suites pass unchanged.
  - Concurrent use of the caches: racing first executions compile once, and parallel queries keep their own values (`ExpressionDeferral_Tests`, `GeneratedLinqCache_Tests`).
- **Evidence:** runs on this repository unless marked as fork.
  - [Full CI](https://github.com/litedb-org/LiteDB/actions/runs/51535625897) on the current head `9e938ed3d` failed: of 140 jobs, 131 passed, 3 failed and 6 were skipped. No job was run again.
    - The two allocation failures below are fixed: both tests pass in all six Windows x86 jobs.
    - Failed: `Test (Windows windows-latest - x86 - .NET 10)`. No test failed, but one group of tests reached its limit of 5 minutes, so 317 of its 1,139 results are missing. A test of this PR with fixed seeds, `Random_documents_and_filters_give_the_same_rows_either_way`, took 108 seconds there and 2 to 5 in the other 11 Windows jobs. The cause is not in this PR: test builds count how often some points in the code are reached (`Reachability`), with an atomic increment of a 64-bit number. In a 32-bit process, a garbage collection can move that number across two cache lines, and the increment then takes 100 to 130 microseconds instead of 0.015 on some Intel processors. Generated reads pass about 15 such points per entity. Release builds do not contain these counters.
      - Shown in [runs on the fork](https://github.com/JKamsker/LiteDB/actions/runs/51589088988) with the same test build, where only the position of the counters was changed. On three machines with an Intel Xeon 8573C, the filter tests took 24 to 25 seconds with aligned counters (6 of 6 runs) and reached the time limit with one counter across two lines (3 of 3). With the whole group, 4 of 12 runs with normal positions reached the limit, exactly those in which this counter lay across two lines, and none of 9 with aligned counters.
      - The slowdown is older than this commit: [79 repetitions](https://github.com/JKamsker/LiteDB/actions/runs/51583470562) also showed it, less strongly, on `c891c61d5` and `80d1dc0d6`. The processor of the failed job is not known.
    - Failed: `Released databases (macos-latest, ICU)`, because a download was refused (HTTP 429), and `Safety evidence`, because of these two.
    - Skipped: five jobs that run only when a macOS or handle qualification is requested, and the report for scheduled runs.
  - [Full CI](https://github.com/litedb-org/LiteDB/actions/runs/51497121832) on `c891c61d5`, one commit earlier, failed: of 140 jobs, 127 passed, 7 failed and 6 were skipped.
    - Failed: the six Windows x86 test jobs (.NET 8, 9 and 10 on two Windows versions), each with the same two tests in `GeneratedReadAllocation_Tests`, and the `Safety evidence` job, because of these six.
      - `Find_by_id_builds_no_document` (compact): direct reading saves 100 bytes per lookup on x86; the test requires more than 100. Generated mapping for nested classes had made the state of every direct read larger, by 92 bytes on x86 and 32 on x64. The new commit removes that: on x64 the saving is 368 bytes again, and on x86 188, 4 fewer than before nested classes. The limit is unchanged.
      - `Nested_entities_and_items_build_no_documents` (compact, no lines): 280 bytes directly and 832 through documents. The new test expected more than 900 through documents, a limit set from 64-bit values. It now requires less than half of what documents take.
    - Passed: .NET 8, 9 and 10 on Linux x64, Linux ARM64, macOS and Windows x64; .NET Framework (net462 and net481); Native AOT on Linux, Alpine, ARM64, macOS and Windows; released databases; and all reproductions.
    - Skipped: five jobs that run only when a macOS or handle qualification is requested, and the report for scheduled runs.
  - The checks of this PR on the current head: 60 passed, 14 skipped, among them [CI](https://github.com/litedb-org/LiteDB/actions/runs/51535639488) and [Fuzz](https://github.com/litedb-org/LiteDB/actions/runs/51535639275). They do not run .NET 8 to 10 on x86, and Full CI is not one of them.
  - Before the last ten commits: [Full CI](https://github.com/litedb-org/LiteDB/actions/runs/51396903056) passed on `80d1dc0d6`, and [CI](https://github.com/litedb-org/LiteDB/actions/runs/51437900848) and [Fuzz](https://github.com/litedb-org/LiteDB/actions/runs/51437900466) on `9bce86772`.
  - Local runs on Linux x64, .NET 8 and .NET 10: all passed.
    - On the current head: solution build without new warnings, 315 generator tests, the tests for mapping, compact storage, queries, generated collections on transactions and allocation, a fuzz run of the mapper and transaction targets with four seeds, and the feature-parity script.
    - On `c891c61d5`: solution build without new warnings, 315 generator tests, 152 fuzz tests, a fuzz run of the mapper and transaction targets, the package script, and the feature-parity script, which compares regular, trimmed and Native AOT builds.
    - With the same library code: the tests for mapping, compact storage, queries, transactions and allocation. Under Native AOT, 477 of 578 selected tests passed; the other 101 only report that Shared mode is refused on Unix, as before.
    - Taking out any one rule of the generator, the filter change or the single read makes at least one test fail.
  - Fork reports on `5364fe718`: [allocation](https://github.com/JKamsker/LiteDB/actions/runs/51374954775) and [speed](https://github.com/JKamsker/LiteDB/actions/runs/51374960587), both report-only.
  - Comparison with the base: query results, errors and plans, stored bytes, LINQ translations, and damaged files and indexes. For generated mapping: random classes, documents damaged at every byte, and C# 8 to 12. The random comparisons ran locally and are not part of the repository; the fixed plan corpus is (`QueryPlanParity_Tests`).
- **Coverage delta and residual concerns:** no test was skipped, and no existing limit or timeout was changed.
  - Changed expectation in `FullDocumentScan_Tests`: compact storage now has the same counters as legacy storage (64 borrowed evaluations, 40 documents), because its documents are filtered in place.
  - Changed expectation in `ExpressionCacheControl_Tests`: the list of internal fields follows the new fields.
  - Replaced: `The_gate_counts_active_runs_beyond_their_allowance` required the fuzz harness to refuse a new epoch while another run is over its allowance. That was the cause of an occasional failure of the `determinism` job. The new test requires the opposite, and still checks the budget limit itself. In a related test, the run that must exceed the budget is now bound by steps instead of time (reasons in #3211). The follow-up commits of #3211 are included.
  - Changed examples in `GeneratorDiagnosticTests`: some types that had to be refused are supported now, so the tests use types that still are. All these changes are in the coverage ledger.
  - Strengthened: the BSON compatibility check also runs in compact storage and through generated reads; the generated-mapping fuzz target compares more fields.
  - Not run under Native AOT: `LinqCacheUnloading_Tests`, because it loads assemblies from files (16 rows in `known-aot-differences.tsv`). One new allocation test is left out of Debug builds, which log query text.
  - Not measured: speed and allocation of everything added after `5364fe718`. Allocation tests cover direct nested reads and the single read of filtered rows. A query for one entity with nested values allocates about as much as through a document.
  - Open: a passing Full CI on the current head. Until the counters of the test build are corrected, a Windows x86 job can reach its time limit again. Visual Studio and Rider were not tried; their behavior was reproduced with build settings and `dotnet format`.
  - Not reported: a class behind a reference assembly that hides a public property of its base class with a non-public one. Generated code stores the hidden value, the runtime mapper does not.
  - Uncertain: .NET Framework ran only in CI. The older ARM64 lease leak (#3206) is still in the base and can fail `Issue2814_Tests` there.
  - Strongest plausible counterexample: an unusual stored value that no generator produced, for which the direct read of a generated entity differs from the read through a document. Next would be a different page order after a write failure in a combination the 44 compared commit failures do not contain.

🤖 Generated with [Claude Code](https://claude.com/claude-code)


