# Slice 1: walk the index without creating node objects

- Branch: `v6/wip-perf-s1` on `origin` (litedb-org/LiteDB), one commit on `ed0799232`.
- Final head: `f62358569b675422108c1fd56800bc23954e7228`. It differs from the reviewed and CI-tested `05b4ca24d` only in two test files (see "After the review").
- An earlier push, `180b411cc`, has the same library code. Only three test files differ (see "Two test bugs").
- New public API: none.

## What changed, and why it is safe

| Part | Change | Why it is safe |
|---|---|---|
| `IndexNodeCursor` (new struct) | Reads links and compares the key in the page. `Find`, `AddNode` and `DeleteSingleNode` use it for the nodes they pass. | Same order of page reads, checks and writes as before. It is never kept over a `yield` or a safepoint. |
| `IndexNode` | Created only for a returned or added node. Owns its key, data block, next node and level-0 links. | Those are what callers read after a `yield`. Upper links are read from the page; only the walk and the fuzz verifier use them, before the next safepoint. |
| Key compare | Int32, Int64, Double, Guid and ObjectId in the page, including mixed number types. Strings on net8.0 and later. | Numbers use the same `BsonNumberComparison`, ObjectId the same `ObjectId.Compare`. For strings, the .NET 8 and 10 sources show `Compare(string, string)` calling the span overload. |
| `ENSURE` | Generic overloads for one and two arguments. | Same message, exception and call sites; a passing check no longer boxes or creates an array. |
| `DataService.Read` / `TryRead` | Read a block without a `DataBlock`. | Only the read part was touched. The write part belongs to slice 2. |
| `DiskReader` | Page factories are cached; each lazy stream is created with the first read of its file. | A stream is still rented on a cache hit, and `Lazy` still caches a failure as before. |

### Files outside the plan's list for this slice
- `BsonNumberComparison.cs`: overload that takes the right value as a `BsonValue`.
- `Collation.cs`: internal span compare (net8.0 and later).
- `ObjectId.cs`: internal static `Compare`, which `CompareTo` now calls. **Slice 2 also edits this file.**
- `BufferSliceExtensions.cs`: reads an ObjectId as its parts.
- `BasePage.Segments.cs` (new) and a small edit in `BasePage.cs`: locate a segment without creating a slice.

## Decisions (mine, not the owner's)
- .NET Standard 2.0 still decodes strings, because it has no span compare.
- Decimal, Binary, Boolean, DateTime, Document, Array and Vector keys are still decoded.
- Keys of neighbours that are linked but not compared are still validated, so a damaged one fails as before.
- The optional node-reuse follow-up is not done: it was not simple to prove.

## Tests
New, in `LiteDB.Tests/Internals`: `IndexWalkModel_Tests` (old walk as oracle), `IndexKeyOrder_Tests` (types, numbers, collations), `IndexWalkCorruption_Tests`, `IndexNodeOwnership_Tests`, `IndexWalkAllocation_Tests`. `Constants_Tests` got new message tests; its existing test is unchanged.

**Failing before (parent, net8.0, test build):** 23 of 25 allocation and check tests fail. The 2 that pass compare messages, which did not change.

| Per call | Parent | New |
|---|--:|--:|
| Find | 11.4-13.9 KB | 144-160 B |
| Find, no match | 11.9-16.9 KB | 0 B |
| Add and delete | 13.8-16.5 KB | 392-408 B |
| Read a data block | 376 B | 64 B |
| Passing checks (one with 1 argument, one with 2) | 120 B | 0 B |
| Cached page read | 96 B | 0 B |

**Same errors on damaged pages:** the corruption tests pass on the parent too. A one-off run of 3,000 cases (12,000 operations) on damaged and valid pages gave byte-identical results on both: exception type and message, and a hash of all page bytes. That test is not in the repository.

**Local runs, net8.0 and net10.0:** all selected tests pass, in sessions below the 300 s limit of `tests.runsettings`. Four broader sessions (the first, unsplit filter and the "Index" session, each on both runtimes) hit that limit and were aborted with no failed test, so they do not count as passes; I split the filter instead.

### Two test bugs I found and fixed
Skip levels are random with a fixed seed, so a test's result depends on which tests ran before it. Three of my tests relied on luck:
- `Add_and_delete_allocate_only_their_nodes`: if the setup exactly filled the last index page, every add created a page. That costs about 26 KB more per call on the parent as well. The test now starts with a page that has room; its limit is unchanged.
- `Delete_reports_a_neighbour_without_the_level`: needed a node with three levels and had none in 0.5 % of cases. It now adds keys until there is one.
- `Damaged_decimal_key_is_reported`: added a key that skips the damaged node in a third of cases. It now adds one that always visits it.

I then repeated every new class in one process, so each pass had other levels. Corruption: 21,600 runs per runtime, 0 failures. Before the fix, the parent and the new code failed the same number of runs (411). The other classes had 0 failures.

## Checks
- Release solution build: 0 errors, the same warnings as the parent per file. The production library build (`TestingEnabled=false`) has no new warnings and no trim or AOT warnings.
- Size, coverage, fault-point, reachability and contract checks against `ed0799232`: pass. `IndexService.cs` has 459 lines and `ObjectId.cs` 443; the hard limit is 500.

## Allocation report
Run `51201065841` on JKamsker/LiteDB: success on net8.0 and net10.0. It measured `180b411cc` (same library code as the final head) against `ed0799232`. I started it from the fork's existing `v6/perf-sourcegen`, because the workflow is not registered on litedb-org. Nothing was pushed to the fork.

**No row got worse: all 148 rows went down on both runtimes.** Bytes per operation, document API, net8.0:

| Scenario | Before | After | After/before |
|---|--:|--:|--:|
| small find_by_id | 31,209 | 10,365 | 0.33 |
| small query_index_eq | 38,721 | 24,710 | 0.64 |
| small scan_filter_1pct | 7,495,150 | 1,903,702 | 0.25 |
| small insert_single | 30,904 | 13,528 | 0.44 |
| small delete_single | 21,830 | 8,280 | 0.38 |
| small insert_bulk (1,000) | 19,346,400 | 2,295,472 | 0.12 |
| small update_bulk (1,000) | 14,595,416 | 1,795,280 | 0.12 |
| medium scan_all | 34,102,644 | 28,526,036 | 0.84 |
| heavy find_by_id | 37,071 | 19,393 | 0.52 |
| heavy scan_all | 108,997,340 | 103,089,748 | 0.95 |

Full tables: `perf-s1-alloc/after-before-net8.0.md` and `after-before-net10.0.md`.

## Hosted runs
| Run | Head | Result |
|---|---|---|
| CI, litedb-org/LiteDB `51207738145` | `05b4ca24d` (same library code as the final head) | Success on the first attempt: 35 jobs passed, 4 skipped. No job was re-run. |
| Fuzz smoke, litedb-org/LiteDB `51201147843` | `180b411cc` (same library code) | Success |
| Allocation report, JKamsker/LiteDB `51201065841` | `180b411cc` (same library code) | Success |
| CI, litedb-org/LiteDB `51201060854` | `180b411cc` | Not counted: superseded when I pushed `05b4ca24d` |

The 4 skipped CI jobs belong to the full tier: macOS build and tests, Linux ARM64 tests, repro runner.

## Not done
- Full-tier CI (macOS and Linux ARM64 test legs) was not run.
- The node-reuse follow-up, and in-page compare for the types listed under Decisions.
- For the integrator: slice 2 also edits `ObjectId.cs` and the write part of `DataService.cs`. I have not tried the merge.

## After the review (`r-perf-s1.md`: approved)
1. **Test gap closed.** New `IndexNodeBufferEnd_Tests` (17 tests): one index page at the end of its array, with damaged level counts, key types and key lengths. It compares `GetIndexNode`, `CheckKey` and `CompareKey` with the full decode in `IndexWalkModel`. Proof on net8.0 and net10.0, one change at a time in `IndexNodeCursor.cs`:

   | Change | Tests that fail (of 17) |
   |---|--:|
   | none | 0 |
   | `CheckLinks` removed | 1 |
   | length check in `TryGetSimpleKey` removed | 11 |
   | length check one byte too loose | 6 |
   | `CheckLinks` one byte too loose | 0: same behaviour, because the last link byte and the key then fail with the same error |

2. **Nit fixed.** The unclosed `/// <summary>` in `IndexWalkCorruption_Tests.cs` had nothing to say, so I removed it, as the review suggested.
3. **Native AOT.** I published `LiteDB.AotTestHost` locally (linux-x64, the publish settings of the parity job) and ran every new or changed test class of this slice: 113 passed on net8.0 and on net10.0. The new tests only compare strings.

Also run on the final code: solution Release build with 0 errors; 122 focused tests on net8.0 and on net10.0; size, coverage, fault-point, reachability and contract checks against `ed0799232`. No hosted run for this head, as agreed: the combined PR gets Full CI. litedb-org/LiteDB#3190 is not touched.
