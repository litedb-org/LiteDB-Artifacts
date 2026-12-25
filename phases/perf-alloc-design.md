# v6 allocation work: measurements and build plan

Step 1 of the allocation / source-generation PR. Library measured: `508928a7aa090874b3d2a33c6cee0d3956663329` (`v6/phase6-aot`). PR branch: `v6/perf-sourcegen` at `ed0799232` (measurement code and docs only, no library change).

**Labels.** *Measured* means a hosted run listed in section 10. *Estimated* means arithmetic from measured numbers or from object sizes; nobody has built it. Prototypes are throwaway code: their savings are measured, but the code is not reviewed and must not be merged.

## 1. What to take from this

1. **Most of the allocation is in the engine, not in mapping.** Mapping is at most about 14% of any operation today. Source generation alone cannot fix v6 allocation; two engine slices can.
2. **The index walk is the largest cost of small operations and of all bulk writes.** It is 43–65% of a find by id and 46–86% of a bulk write. A prototype that walks the index without node objects cuts small finds to a third and small bulk inserts to an eighth.
3. **Compact storage is the reason v6 allocates more than 5.0.21 on larger documents.** Counting heavy documents by a filter costs 117 MB per 10,000 documents in v6, against 18 MB in 5.0.21. The prototype brings it to 7.9 MB alone and 2.3 MB together with the index slice.
4. **Source generation has one large, proven win: full reads.** A generated reader that fills the entity directly from the page saves 700–1,800 B per document. That is 60–70% of what is left of a small or medium scan after the engine slices, and 24% of a heavy one.
5. **Generated writes only become worth it after the engine slices.** Building documents is 3–12% of a bulk write today and 38–71% afterwards.
6. All prototypes together allocate less than today in every measured case on net8.0 and net10.0 (148 rows each).

### Five largest measured allocation sources

| # | source | size, measured |
|---|---|---|
| 1 | Skip-list walk: an `IndexNode`, its link arrays, page slices and key for every node visited | 21.7 of 31.2 KB in a small find by id; 18.4 of 19.3 KB per document in a small bulk insert |
| 2 | Compact documents copied and fully decoded, even to test one field | 109 of 117 MB when counting 10,000 heavy documents by a filter |
| 3 | `BsonDocument`, its dictionary, `BsonValue`s and boxed scalars built for every document read | 704 / 1,341 / 1,792 B per document (small / medium / heavy) in a generated scan |
| 4 | `ENSURE(bool, string, params object[])`: an array and boxes per check, although the check passes | 263 B per document for the arrays alone in a small scan, plus about 140 B of boxes |
| 5 | Fixed cost of each call: planning, expression binding, snapshot, collection page | 10.5 KB for a query on a one-document collection (8.1 KB with all prototypes); `Query.EQ` with a new value adds 13.5 KB of parsing and compiling |

Source 4 sits inside source 1 and the data-page reads, so these rows do not add up.

## 2. Method

- Harness: `tools/Ab5021Benchmarks/Allocations`, run by `.github/workflows/allocation-report.yml`. Usage is in `tools/Ab5021Benchmarks/README.md`.
- Bytes are process-wide (`GC.GetTotalAllocatedBytes(precise: true)`), so writer threads count. Median of all windows, two processes per API.
- v6 runs with `DurableCommits=false` and is compared with the 5.0.21 package.
- **One API per process with a fixed `RANDOMIZER_SEED`.** Skip-list heights are random; without this, one run's index is taller than another's and small write differences are noise. The first baseline (run 51181002881) had this problem. Do not use its cross-API write numbers.
- Attribution uses the runtime's allocation ticks, which sample evenly by bytes. Shares are reliable; object counts are estimates.
- Entities: *small* is 3 ints and a string. *Medium* is 14 scalar properties. *Heavy* is 8 properties with long strings, `List<string>`, `string[]` and a nested `Dictionary<string, object>`. Collections hold 10,000 documents; bulk writes are 1,000 documents.
- Every run covers net8.0 and net10.0. Before/after ratios differ by at most 0.023 between them, so tables show net10.0.
- Timing was not evaluated. No claim here is about speed.
- netstandard2.0 was not measured. The prototypes compile for it, and "all frameworks" below means the changed code is shared.

## 3. Baseline (measured, run 51183618472)

Bytes per operation; `k` = 1,000 bytes. Scans read 10,000 documents, bulk writes touch 1,000. `find_by_id_1doc` runs on a one-document collection, so it shows the fixed cost of a query. On `query_index_eq` and `exists_index_eq` the `doc` API uses `Query.EQ` and the typed APIs use LINQ, so those columns are not a mapping comparison.

| entity | operation | v5 doc | v6 doc | v6/v5 | v6 mapped | v6 generated | net8 v6 doc |
|---|---|--:|--:|--:|--:|--:|--:|
| small | find_by_id | 40,128 | 31,089 | 0.77 | 31,153 | 30,913 | 31,209 |
| small | find_by_id_1doc | 17,233 | 10,536 | 0.61 | 10,600 | 10,360 | 10,656 |
| small | find_by_id_in_tx | 31,026 | 25,656 | 0.83 | 25,720 | 25,480 | 25,775 |
| small | query_index_eq | 33,312 | 38,612 | 1.16 | 25,039 | 27,769 | 38,703 |
| small | exists_index_eq | 39,625 | 37,158 | 0.94 | 23,480 | 26,241 | 37,230 |
| small | scan_filter_1pct | 20,799k | 7,495k | 0.36 | 7,506k | 7,503k | 7,495k |
| small | scan_all | 20,231k | 16,575k | 0.82 | 17,695k | 16,975k | 16,575k |
| small | count_filter | 17,490k | 7,377k | 0.42 | 7,377k | 7,381k | 7,377k |
| small | projection_range | 8,403k | 152k | 0.02 | 136k | 146k | 153k |
| small | order_by_top10 | 21,350k | 9,050k | 0.42 | 9,052k | 9,053k | 9,415k |
| small | sql_find_by_id | 42,464 | 31,266 | 0.74 | – | – | 31,385 |
| small | tx_empty | 817 | 1,225 | 1.50 | – | – | 1,224 |
| small | insert_single | 30,592 | 30,872 | 1.01 | 31,512 | 31,560 | 30,904 |
| small | update_single | 24,371 | 24,248 | 0.99 | 24,888 | 24,952 | 24,279 |
| small | upsert_single | 24,515 | 24,464 | 1.00 | 25,104 | 25,016 | 24,495 |
| small | delete_single | 24,848 | 21,829 | 0.88 | 21,830 | 21,830 | 21,830 |
| small | insert_bulk | 18,967k | 19,345k | 1.02 | 19,986k | 19,970k | 19,346k |
| small | update_bulk | 15,214k | 14,594k | 0.96 | 15,235k | 15,299k | 14,595k |
| medium | find_by_id | 35,942 | 27,246 | 0.76 | 27,449 | 27,159 | 27,470 |
| medium | find_by_id_1doc | 18,665 | 11,929 | 0.64 | 12,138 | 11,841 | 12,048 |
| medium | find_by_id_in_tx | 27,441 | 22,105 | 0.81 | 22,308 | 22,018 | 22,329 |
| medium | query_index_eq | 38,439 | 43,767 | 1.14 | 30,364 | 33,044 | 43,979 |
| medium | exists_index_eq | 43,312 | 40,580 | 0.94 | 27,020 | 29,782 | 40,697 |
| medium | scan_filter_1pct | 35,240k | 36,182k | 1.03 | 36,210k | 36,200k | 37,222k |
| medium | scan_all | 34,673k | 33,063k | 0.95 | 35,561k | 34,344k | 34,103k |
| medium | count_filter | 17,523k | 42,262k | 2.41 | 42,263k | 42,267k | 43,302k |
| medium | projection_range | 8,415k | 499k | 0.06 | 484k | 494k | 511k |
| medium | order_by_top10 | 35,805k | 37,312k | 1.04 | 37,315k | 37,316k | 38,717k |
| medium | insert_single | 31,186 | 34,098 | 1.09 | 35,716 | 35,833 | 34,634 |
| medium | update_single | 28,084 | 30,890 | 1.10 | 32,507 | 32,640 | 31,425 |
| medium | upsert_single | 28,227 | 31,106 | 1.10 | 32,723 | 32,704 | 31,641 |
| medium | delete_single | 29,934 | 26,672 | 0.89 | 26,673 | 26,673 | 26,673 |
| medium | insert_bulk | 21,429k | 23,048k | 1.08 | 24,665k | 24,718k | 23,479k |
| medium | update_bulk | 23,091k | 23,704k | 1.03 | 25,322k | 25,455k | 24,135k |
| heavy | find_by_id | 42,912 | 36,847 | 0.86 | 38,617 | 38,080 | 37,071 |
| heavy | find_by_id_1doc | 23,329 | 20,417 | 0.88 | 22,186 | 21,649 | 20,640 |
| heavy | find_by_id_in_tx | 34,360 | 31,708 | 0.92 | 33,479 | 32,941 | 31,932 |
| heavy | query_index_eq | 39,689 | 48,071 | 1.21 | 36,181 | 38,693 | 48,297 |
| heavy | exists_index_eq | 39,837 | 37,439 | 0.94 | 23,776 | 26,618 | 37,484 |
| heavy | scan_filter_1pct | 83,297k | 111,079k | 1.33 | 111,261k | 111,224k | 112,119k |
| heavy | scan_all | 82,729k | 107,958k | 1.30 | 126,124k | 122,438k | 108,997k |
| heavy | count_filter | 18,357k | 117,160k | 6.38 | 117,161k | 117,165k | 118,200k |
| heavy | projection_range | 8,831k | 1,245k | 0.14 | 1,230k | 1,239k | 1,257k |
| heavy | order_by_top10 | 83,910k | 112,286k | 1.34 | 112,306k | 112,303k | 113,691k |
| heavy | insert_single | 34,652 | 46,173 | 1.33 | 49,191 | 49,334 | 46,693 |
| heavy | update_single | 25,654 | 36,941 | 1.44 | 39,960 | 40,118 | 37,461 |
| heavy | upsert_single | 25,798 | 37,157 | 1.44 | 40,176 | 40,182 | 37,677 |
| heavy | delete_single | 25,286 | 22,468 | 0.89 | 22,469 | 22,469 | 22,468 |
| heavy | insert_bulk | 19,592k | 27,956k | 1.43 | 30,974k | 31,053k | 28,371k |
| heavy | update_bulk | 16,783k | 24,043k | 1.43 | 27,061k | 27,220k | 24,458k |
| small | tx_handle_empty | – | 1,833 | – | – | – | 1,896 |
| small | tx_handle_find_by_id | – | 32,298 | – | – | – | 32,417 |

### Compact storage against BSON storage (v6, `BsonDocument` API)

Allocation in the default mode divided by allocation with compact storage off. Small documents stay BSON.

| operation | small | medium | heavy |
|---|--:|--:|--:|
| scan_filter_1pct | 1.00 | 4.70 | 12.86 |
| scan_all | 1.00 | 1.16 | 1.42 |
| count_filter | 1.00 | 5.68 | 14.75 |
| projection_range | 1.00 | 3.19 | 7.86 |
| order_by_top10 | 1.00 | 4.09 | 11.60 |
| find_by_id | 1.00 | 1.01 | 1.08 |
| insert_single | 1.08 | 1.18 | 1.42 |
| update_single | 1.10 | 1.20 | 1.58 |
| insert_bulk | 1.01 | 1.07 | 1.41 |
| update_bulk | 1.01 | 1.06 | 1.51 |

### Where the bytes go (v6, generated collection)

Share of traced bytes. "codec" is document encoding and decoding, "pages" is page objects, "expression" is binding and evaluation.

| entity | operation | index | data-blocks | codec | pages | query-plan | query-pipe | expression | linq | mapping | transaction | commit | engine-op | client |
|---|---|--:|--:|--:|--:|--:|--:|--:|--:|--:|--:|--:|--:|--:|
| small | find_by_id | 65% | 1% | 3% | 12% | 8% | 1% | 5% | 0% | 0% | 4% | 1% | 0% | 1% |
| small | find_by_id_1doc | 12% | 3% | 9% | 16% | 24% | 6% | 14% | 0% | 0% | 13% | 2% | 0% | 1% |
| small | scan_all | 26% | 19% | 53% | 0% | 0% | 0% | 0% | 0% | 2% | 0% | 0% | 0% | 0% |
| small | count_filter | 55% | 44% | 0% | 1% | 0% | 0% | 0% | 0% | 0% | 0% | 0% | 0% | 0% |
| small | order_by_top10 | 45% | 36% | 6% | 1% | 0% | 12% | 0% | 0% | 0% | 0% | 0% | 0% | 0% |
| small | insert_single | 50% | 1% | 9% | 14% | 0% | 0% | 3% | 0% | 3% | 4% | 11% | 4% | 0% |
| small | update_single | 50% | 2% | 10% | 18% | 0% | 0% | 2% | 0% | 3% | 5% | 7% | 3% | 0% |
| small | insert_bulk | 83% | 2% | 2% | 0% | 0% | 0% | 2% | 0% | 4% | 0% | 0% | 6% | 0% |
| small | update_bulk | 86% | 4% | 2% | 0% | 0% | 0% | 1% | 0% | 4% | 0% | 0% | 2% | 0% |
| medium | find_by_id | 52% | 1% | 10% | 13% | 10% | 2% | 5% | 0% | 1% | 5% | 1% | 0% | 1% |
| medium | find_by_id_1doc | 7% | 3% | 23% | 16% | 20% | 3% | 12% | 0% | 1% | 10% | 1% | 1% | 2% |
| medium | scan_all | 12% | 9% | 75% | 0% | 0% | 0% | 0% | 0% | 4% | 0% | 0% | 0% | 0% |
| medium | count_filter | 11% | 14% | 75% | 0% | 0% | 0% | 0% | 0% | 0% | 0% | 0% | 0% | 0% |
| medium | order_by_top10 | 12% | 17% | 68% | 0% | 0% | 3% | 0% | 0% | 0% | 0% | 0% | 0% | 0% |
| medium | insert_single | 52% | 1% | 12% | 14% | 0% | 0% | 2% | 0% | 5% | 2% | 8% | 3% | 0% |
| medium | update_single | 56% | 2% | 14% | 13% | 0% | 0% | 1% | 0% | 5% | 3% | 4% | 2% | 0% |
| medium | insert_bulk | 77% | 3% | 8% | 0% | 0% | 0% | 1% | 0% | 7% | 0% | 0% | 4% | 0% |
| medium | update_bulk | 82% | 3% | 6% | 0% | 0% | 0% | 1% | 0% | 6% | 0% | 0% | 2% | 0% |
| heavy | find_by_id | 43% | 1% | 29% | 9% | 7% | 2% | 3% | 0% | 3% | 3% | 0% | 0% | 1% |
| heavy | find_by_id_1doc | 6% | 2% | 52% | 7% | 11% | 3% | 6% | 0% | 7% | 6% | 1% | 0% | 1% |
| heavy | scan_all | 4% | 3% | 82% | 0% | 0% | 0% | 0% | 0% | 11% | 0% | 0% | 0% | 0% |
| heavy | count_filter | 3% | 6% | 91% | 0% | 0% | 0% | 0% | 0% | 0% | 0% | 0% | 0% | 0% |
| heavy | order_by_top10 | 4% | 6% | 89% | 1% | 0% | 1% | 0% | 0% | 0% | 0% | 0% | 0% | 0% |
| heavy | insert_single | 34% | 1% | 29% | 10% | 0% | 0% | 2% | 0% | 7% | 2% | 12% | 3% | 0% |
| heavy | update_single | 31% | 2% | 37% | 12% | 0% | 0% | 1% | 0% | 8% | 3% | 4% | 2% | 0% |
| heavy | insert_bulk | 52% | 2% | 30% | 0% | 0% | 0% | 1% | 0% | 11% | 0% | 1% | 3% | 0% |
| heavy | update_bulk | 46% | 2% | 35% | 0% | 0% | 0% | 1% | 0% | 14% | 0% | 0% | 2% | 0% |

## 4. What source generation can and cannot remove

### Reads (measured with the direct-reader prototype)

| entity | operation | today, generated | direct reader saves | share of today | share once slices 1+2 are in |
|---|---|--:|--:|--:|--:|
| small | scan_all | 16,975k | 7,040k | 41% | 60% |
| small | find_by_id_1doc | 10,360 | 96 | 1% | 1% |
| small | scan_filter_1pct | 7,503k | 67,232 | 1% | 3% |
| small | count_filter | 7,380k | none | 0% | 0% |
| small | order_by_top10 | 9,053k | none | 0% | 0% |
| medium | scan_all | 34,344k | 13,408k | 39% | 70% |
| medium | find_by_id_1doc | 11,841 | 1,064 | 9% | 11% |
| medium | scan_filter_1pct | 36,199k | 135k | 0% | 6% |
| medium | count_filter | 42,266k | none | 0% | 0% |
| medium | order_by_top10 | 37,315k | none | 0% | 0% |
| heavy | scan_all | 122,438k | 17,919k | 15% | 24% |
| heavy | find_by_id_1doc | 21,649 | 1,040 | 5% | 7% |
| heavy | scan_filter_1pct | 111,225k | 173k | 0% | 6% |
| heavy | count_filter | 117,165k | none | 0% | 0% |
| heavy | order_by_top10 | 112,303k | none | 0% | 0% |

- Filters, counts and sorts gain nothing: they already work on the stored bytes without building documents, once the compact slice is in.
- A find by id gains 1–11%, because the fixed query cost dominates.
- What stays in a scan: the entity, its strings and collections, plus about 200 B per document of index nodes and slices.
- Heavy entities keep about 0.8 KB per document of BSON objects, because `Dictionary<string, object>` still goes through `BsonValue`. Reading it directly is an *estimated* further 14% of that scan.

### Writes (upper bound, measured as generated minus `BsonDocument` API)

| entity | operation | documents built by the generated map (upper bound for direct writes) | share of today | share after all prototypes |
|---|---|--:|--:|--:|
| small | insert_bulk | 624 B/doc | 3% | 39% |
| small | update_bulk | 704 B/doc | 5% | 38% |
| medium | insert_bulk | 1,670 B/doc | 7% | 61% |
| medium | update_bulk | 1,750 B/doc | 7% | 59% |
| heavy | insert_bulk | 3,097 B/doc | 10% | 71% |
| heavy | update_bulk | 3,177 B/doc | 12% | 69% |

This is a ceiling, not a forecast. Index keys, `_id` handling and the storage format still need values.

**Today, generated and runtime mapping allocate nearly the same on writes**, and generated is only 3–4% lower on scans.

## 5. Answers to the design questions

**1. Can generated maps work on page buffers directly?** Reads: yes, proven. The prototype passes all 96 generated-mapping tests and reads both storage formats. It applies when the query returns whole documents, has no include, group, vector score or `ReadTransform`, and any filter can run on stored bytes. Everything else falls back to documents. It needs new public API, because generated code lives in the user's assembly. Writes: possible but harder. `ILiteEngine.Insert` takes `BsonDocument`, auto-id writes into the document, index expressions evaluate a document, and vector indexes and local-time checks read it. Size calculation is not a blocker: the compact writer finds the length while encoding.

**2. What else can be generated?**

| candidate | verdict |
|---|---|
| Field-name lookup | Included in the direct reader. |
| LINQ predicates and projections | Drop. Runtime LINQ already caches translations by shape. Generated collections bypass that cache; fixing it saves about 3.7 KB per LINQ query without generating anything (slice 5). |
| Id and index-key extraction | Only useful with direct writes (slice 9). For documents, slice 3 removes most of the cost. |
| Update paths | Same as inserts; also slice 9. |
| `ILiteTransaction` | Worth adding as a missing feature (slice 8). Saves no allocation. |
| Nested types, collections, constructors, records | Coverage, not savings: they let more users benefit (slice 8). Enums already work. |

**3. Which generator limits matter most?** My ranking, from the documented subset, not from usage data: nested entities and `List<TEntity>`; then lists and arrays of scalars other than `string`, typed dictionaries, and interface-typed collections; then init-only properties, constructors and positional records; then nested and generic classes; then `BsonRef`. Without the first two, many ordinary models cannot use a generated collection at all.

**4. What helps users without the generator?** Slices 1–5 and 7, with no code change on their side. Slice 5 is the exception: it only helps generated collections.

**5. What can be pooled safely?** Encode buffers: the write plan owns them until the page write finishes. Per-query readers and scratch lists: one reader, one thread. Not safe: anything the user can keep (`BsonDocument`, `BsonValue`, entities), and index nodes or page slices kept across a `yield` or safepoint, because the page can be released and reused in between.

## 6. Slices

Cumulative effect of the prototypes (measured). "All prototypes" is slices 1, 2 and 6 plus the parts of 3, 4 and 5 that were built.

`BsonDocument` API (runtime mapping behaves the same, plus its mapping cost):

| entity | operation | today | after slice 1 | after 1+2 | all prototypes | all/today |
|---|---|--:|--:|--:|--:|--:|
| small | find_by_id | 31,089 | 10,133 | 10,133 | 9,589 | 0.31 |
| small | find_by_id_1doc | 10,536 | 8,656 | 8,657 | 8,113 | 0.77 |
| small | query_index_eq | 38,578 | 24,534 | 24,554 | 23,948 | 0.62 |
| small | exists_index_eq | 37,084 | 23,457 | 23,485 | 22,988 | 0.62 |
| small | scan_filter_1pct | 7,495k | 2,144k | 2,144k | 2,143k | 0.29 |
| small | scan_all | 16,575k | 11,250k | 11,250k | 11,250k | 0.68 |
| small | count_filter | 7,377k | 2,052k | 2,052k | 2,052k | 0.28 |
| small | projection_range | 151k | 88,040 | 87,424 | 87,500 | 0.58 |
| small | order_by_top10 | 9,050k | 3,723k | 3,723k | 3,722k | 0.41 |
| small | tx_empty | 1,225 | 913 | 913 | 913 | 0.75 |
| small | insert_single | 30,872 | 13,377 | 12,337 | 10,577 | 0.34 |
| small | update_single | 24,248 | 10,516 | 9,476 | 8,660 | 0.36 |
| small | upsert_single | 24,464 | 10,732 | 9,692 | 8,876 | 0.36 |
| small | delete_single | 21,829 | 8,085 | 8,085 | 7,997 | 0.37 |
| small | insert_bulk | 19,345k | 2,446k | 2,381k | 957k | 0.05 |
| small | update_bulk | 14,594k | 1,842k | 1,777k | 1,129k | 0.08 |
| medium | find_by_id | 27,246 | 11,537 | 10,563 | 10,019 | 0.37 |
| medium | find_by_id_1doc | 11,929 | 10,065 | 10,065 | 9,521 | 0.80 |
| medium | query_index_eq | 43,787 | 26,337 | 25,365 | 24,780 | 0.57 |
| medium | exists_index_eq | 40,594 | 23,637 | 23,625 | 23,136 | 0.57 |
| medium | scan_filter_1pct | 36,182k | 28,046k | 2,220k | 2,219k | 0.06 |
| medium | scan_all | 33,063k | 27,726k | 17,988k | 17,987k | 0.54 |
| medium | count_filter | 42,262k | 34,126k | 2,056k | 2,056k | 0.05 |
| medium | projection_range | 499k | 404k | 88,347 | 88,739 | 0.18 |
| medium | order_by_top10 | 37,312k | 29,172k | 3,733k | 3,732k | 0.10 |
| medium | insert_single | 34,098 | 16,355 | 14,902 | 13,318 | 0.39 |
| medium | update_single | 30,890 | 13,269 | 11,816 | 11,176 | 0.36 |
| medium | upsert_single | 31,106 | 13,485 | 12,032 | 11,392 | 0.37 |
| medium | delete_single | 26,672 | 7,958 | 7,958 | 7,870 | 0.30 |
| medium | insert_bulk | 23,048k | 3,735k | 2,306k | 1,058k | 0.05 |
| medium | update_bulk | 23,704k | 3,130k | 1,701k | 1,229k | 0.05 |
| heavy | find_by_id | 36,847 | 19,058 | 14,947 | 14,403 | 0.39 |
| heavy | find_by_id_1doc | 20,417 | 18,553 | 13,969 | 13,425 | 0.66 |
| heavy | query_index_eq | 48,051 | 33,473 | 29,360 | 28,839 | 0.60 |
| heavy | exists_index_eq | 37,432 | 23,288 | 23,251 | 22,769 | 0.61 |
| heavy | scan_filter_1pct | 111,079k | 102,612k | 2,850k | 2,850k | 0.03 |
| heavy | scan_all | 107,958k | 102,290k | 61,186k | 61,186k | 0.57 |
| heavy | count_filter | 117,160k | 108,692k | 2,276k | 2,276k | 0.02 |
| heavy | projection_range | 1,245k | 1,150k | 90,219 | 90,338 | 0.07 |
| heavy | order_by_top10 | 112,286k | 103,814k | 3,997k | 3,996k | 0.04 |
| heavy | insert_single | 46,173 | 27,536 | 19,001 | 17,417 | 0.38 |
| heavy | update_single | 36,941 | 22,214 | 13,679 | 13,039 | 0.35 |
| heavy | upsert_single | 37,157 | 22,430 | 13,895 | 13,255 | 0.36 |
| heavy | delete_single | 22,468 | 8,463 | 8,463 | 8,375 | 0.37 |
| heavy | insert_bulk | 27,956k | 11,030k | 2,519k | 1,270k | 0.05 |
| heavy | update_bulk | 24,043k | 10,413k | 1,902k | 1,430k | 0.06 |

Generated collections:

| entity | operation | today | after slice 1 | after 1+2 | all prototypes | all/today |
|---|---|--:|--:|--:|--:|--:|
| small | find_by_id | 30,913 | 9,957 | 9,957 | 9,293 | 0.30 |
| small | find_by_id_1doc | 10,360 | 8,480 | 8,481 | 7,817 | 0.75 |
| small | query_index_eq | 27,844 | 13,670 | 13,670 | 10,421 | 0.37 |
| small | exists_index_eq | 26,316 | 12,574 | 12,574 | 9,461 | 0.36 |
| small | scan_filter_1pct | 7,503k | 2,151k | 2,151k | 2,080k | 0.28 |
| small | scan_all | 16,975k | 11,650k | 11,650k | 4,610k | 0.27 |
| small | count_filter | 7,380k | 2,056k | 2,056k | 2,052k | 0.28 |
| small | projection_range | 146k | 81,802 | 81,786 | 74,252 | 0.51 |
| small | order_by_top10 | 9,053k | 3,725k | 3,725k | 3,724k | 0.41 |
| small | insert_single | 31,560 | 14,065 | 13,025 | 11,265 | 0.36 |
| small | update_single | 24,952 | 11,221 | 10,181 | 9,365 | 0.38 |
| small | upsert_single | 25,016 | 11,285 | 10,245 | 9,429 | 0.38 |
| small | delete_single | 21,830 | 8,086 | 8,086 | 7,998 | 0.37 |
| small | insert_bulk | 19,970k | 3,070k | 3,005k | 1,581k | 0.08 |
| small | update_bulk | 15,299k | 2,546k | 2,481k | 1,833k | 0.12 |
| medium | find_by_id | 27,159 | 11,449 | 10,476 | 9,175 | 0.34 |
| medium | find_by_id_1doc | 11,841 | 9,977 | 9,977 | 8,345 | 0.70 |
| medium | query_index_eq | 33,098 | 15,611 | 14,637 | 10,752 | 0.32 |
| medium | exists_index_eq | 29,836 | 12,781 | 12,781 | 9,668 | 0.32 |
| medium | scan_filter_1pct | 36,199k | 28,064k | 2,237k | 2,098k | 0.06 |
| medium | scan_all | 34,344k | 29,007k | 19,269k | 5,860k | 0.17 |
| medium | count_filter | 42,266k | 34,130k | 2,060k | 2,056k | 0.05 |
| medium | projection_range | 494k | 398k | 82,517 | 75,047 | 0.15 |
| medium | order_by_top10 | 37,315k | 29,177k | 3,736k | 3,735k | 0.10 |
| medium | insert_single | 35,832 | 18,089 | 16,636 | 15,052 | 0.42 |
| medium | update_single | 32,640 | 15,019 | 13,566 | 12,926 | 0.40 |
| medium | upsert_single | 32,703 | 15,083 | 13,630 | 12,990 | 0.40 |
| medium | delete_single | 26,673 | 7,959 | 7,959 | 7,871 | 0.30 |
| medium | insert_bulk | 24,718k | 5,405k | 3,976k | 2,728k | 0.11 |
| medium | update_bulk | 25,454k | 4,880k | 3,451k | 2,978k | 0.12 |
| heavy | find_by_id | 38,080 | 20,290 | 16,180 | 14,572 | 0.38 |
| heavy | find_by_id_1doc | 21,649 | 19,785 | 15,201 | 13,593 | 0.63 |
| heavy | query_index_eq | 38,612 | 24,026 | 19,996 | 15,723 | 0.41 |
| heavy | exists_index_eq | 26,536 | 12,383 | 12,463 | 9,270 | 0.35 |
| heavy | scan_filter_1pct | 111,225k | 102,757k | 2,995k | 2,818k | 0.03 |
| heavy | scan_all | 122,438k | 116,770k | 75,667k | 57,747k | 0.47 |
| heavy | count_filter | 117,165k | 108,697k | 2,280k | 2,276k | 0.02 |
| heavy | projection_range | 1,239k | 1,144k | 84,461 | 76,896 | 0.06 |
| heavy | order_by_top10 | 112,303k | 103,831k | 4,013k | 4,012k | 0.04 |
| heavy | insert_single | 49,334 | 30,697 | 22,162 | 20,578 | 0.42 |
| heavy | update_single | 40,118 | 25,391 | 16,856 | 16,216 | 0.40 |
| heavy | upsert_single | 40,182 | 25,455 | 16,920 | 16,280 | 0.41 |
| heavy | delete_single | 22,469 | 8,464 | 8,464 | 8,376 | 0.37 |
| heavy | insert_bulk | 31,053k | 14,127k | 5,616k | 4,367k | 0.14 |
| heavy | update_bulk | 27,220k | 13,590k | 5,079k | 4,607k | 0.17 |

### Slice 1: index walk without node objects

- **Change:** walk the skip list with a small struct that reads links and compares keys in the page. Create an `IndexNode` only for the node that is returned. Add generic `ENSURE` overloads so passing checks no longer build an argument array; call sites stay as they are. Cache the page-factory delegates in `DiskReader`.
- **Saving (measured):**

| entity | operation | before | after | after/before |
|---|---|--:|--:|--:|
| small | find_by_id | 31,089 | 10,133 | 0.33 |
| small | scan_filter_1pct | 7,495k | 2,144k | 0.29 |
| small | insert_single | 30,872 | 13,377 | 0.43 |
| small | insert_bulk | 19,345k | 2,446k | 0.13 |
| small | update_bulk | 14,594k | 1,842k | 0.13 |
| medium | find_by_id | 27,246 | 11,537 | 0.42 |
| medium | scan_filter_1pct | 36,182k | 28,046k | 0.78 |
| medium | insert_single | 34,098 | 16,355 | 0.48 |
| medium | insert_bulk | 23,048k | 3,735k | 0.16 |
| medium | update_bulk | 23,704k | 3,130k | 0.13 |
| heavy | find_by_id | 36,847 | 19,058 | 0.52 |
| heavy | scan_filter_1pct | 111,079k | 102,612k | 0.92 |
| heavy | insert_single | 46,173 | 27,536 | 0.60 |
| heavy | insert_bulk | 27,956k | 11,030k | 0.39 |
| heavy | update_bulk | 24,043k | 10,413k | 0.43 |

- **Files:** `Engine/Services/IndexService.cs`, `Engine/Structures/IndexNode.cs`, `Engine/Pages/{BasePage,IndexPage,DataPage}.cs`, `Engine/Services/DataService.cs` (read part), `Engine/Disk/DiskReader.cs`, `Utils/Constants.cs`. `BasePage.cs` and `IndexService.cs` are over the file-size guard, so put new code in new partial files.
- **Benefits:** all frameworks, all users. **API:** none.
- **Risk:** medium-high, because this is core index code. Returned nodes must keep their own copy of the level-0 links and the key, since callers read them after a `yield`. Every corruption check must stay.
- **Prototype limits:** keys are compared in place only for `Int32`, `Int64`, `Double` and `Guid`. `ObjectId`, the default id type, and `string` still create a key per visited node. Adding `ObjectId` belongs in this slice.
- **Tests:** existing index, CRUD, delete, `ReadSnapshotReusedPage`, `UpdateIndexDiff` and `PrimaryKeyDelete` tests. New: compare in-place key order with `BsonValue.CompareTo` for every type pair and collation; allocated-byte tests for find and insert. The prototype passed 1,450 focused tests.
- **Size:** M (prototype +172/−84). **Depends on:** nothing.
- **Follow-up inside the slice (estimated):** reuse the node for scans that do not keep it, up to about 200 B per document scanned.

### Slice 2: compact codec without copies

- **Change:** decode compact documents from the page, decode only the needed fields, let filters, sorts and projections read stored bytes as they already do for BSON, and encode into one rented buffer.
- **Saving (measured, this slice alone):**

| entity | operation | before | after | after/before |
|---|---|--:|--:|--:|
| small | insert_single | 30,872 | 29,832 | 0.97 |
| medium | find_by_id | 27,246 | 26,273 | 0.96 |
| medium | scan_filter_1pct | 36,182k | 7,585k | 0.21 |
| medium | scan_all | 33,063k | 23,325k | 0.71 |
| medium | count_filter | 42,262k | 7,393k | 0.17 |
| medium | order_by_top10 | 37,312k | 9,072k | 0.24 |
| medium | insert_single | 34,098 | 32,645 | 0.96 |
| medium | insert_bulk | 23,048k | 21,619k | 0.94 |
| medium | update_bulk | 23,704k | 22,275k | 0.94 |
| heavy | find_by_id | 36,847 | 32,737 | 0.89 |
| heavy | scan_filter_1pct | 111,079k | 8,545k | 0.08 |
| heavy | scan_all | 107,958k | 66,854k | 0.62 |
| heavy | count_filter | 117,160k | 7,944k | 0.07 |
| heavy | order_by_top10 | 112,286k | 9,669k | 0.09 |
| heavy | insert_single | 46,173 | 37,638 | 0.82 |
| heavy | insert_bulk | 27,956k | 19,445k | 0.70 |
| heavy | update_bulk | 24,043k | 15,532k | 0.65 |

- **Files:** `Engine/Storage/{CompactDocumentReader,CompactDocumentWriter,DocumentStorageCodec,SchemaCatalog,StorageSchema}.cs`, new `CompactValue.cs`, `Engine/Disk/Serializer/{BorrowedDocumentReader,BufferReader}` (new partial files), `Engine/Services/DataService.cs` (write part), `Document/ObjectId.cs` (visibility only).
- **Benefits:** all frameworks, all users with medium or larger documents. **API:** none. The stored bytes must not change.
- **Risk:** medium-high. Every bounds, UTF-8 and duplicate-field check must remain. The rented buffer needs one clear owner, including when a write fails.
- **Tests:** the `Compact*` suites (codec, differential, query parity, fault, schema recovery, vector bounds) and `BorrowedQuery`. New: byte-for-byte comparison of old and new encoder output; malformed-payload cases for the skip path. `FullDocumentScan_Tests` asserts a counter that says compact documents fall back to full decoding. That expectation has to change, with a coverage-ledger entry. Its result comparison passes.
- **Size:** L (prototype +469/−151). **Depends on:** nothing. Shares `DataService.cs` with slice 1 in different methods.

### Slice 3: per-document write overhead

- **Change:** for single-value index expressions, evaluate the key directly instead of through an iterator and `Distinct`. Skip LINQ over indexes, avoid closures when the id sequence exists, and write fields without an iterator. Also avoid the failed compact attempt for small single writes.
- **Saving (measured in the combined run for slices 3–5, generated API, on top of slices 1, 2 and 6):** the bulk and single-write rows below are this slice, except for a small part of the single writes that comes from expression binding (slice 4).

| entity | operation | before | after | after/before |
|---|---|--:|--:|--:|
| small | find_by_id | 9,861 | 8,853 | 0.90 |
| small | find_by_id_1doc | 8,385 | 7,377 | 0.88 |
| small | query_index_eq | 13,794 | 9,981 | 0.72 |
| small | exists_index_eq | 12,746 | 9,013 | 0.71 |
| small | projection_range | 81,818 | 73,004 | 0.89 |
| small | insert_single | 13,025 | 11,249 | 0.86 |
| small | update_single | 10,181 | 9,357 | 0.92 |
| small | insert_bulk | 3,005k | 1,581k | 0.53 |
| small | update_bulk | 2,481k | 1,833k | 0.74 |
| medium | find_by_id | 9,743 | 8,735 | 0.90 |
| medium | find_by_id_1doc | 8,913 | 7,905 | 0.89 |
| medium | query_index_eq | 14,125 | 10,312 | 0.73 |
| medium | exists_index_eq | 12,953 | 9,220 | 0.71 |
| medium | projection_range | 82,689 | 73,799 | 0.89 |
| medium | insert_single | 16,636 | 15,036 | 0.90 |
| medium | update_single | 13,566 | 12,918 | 0.95 |
| medium | insert_bulk | 3,976k | 2,728k | 0.69 |
| medium | update_bulk | 3,451k | 2,978k | 0.86 |
| heavy | find_by_id | 15,140 | 14,132 | 0.93 |
| heavy | find_by_id_1doc | 14,161 | 13,153 | 0.93 |
| heavy | query_index_eq | 19,096 | 15,283 | 0.80 |
| heavy | exists_index_eq | 12,555 | 8,822 | 0.70 |
| heavy | projection_range | 84,533 | 75,648 | 0.89 |
| heavy | insert_single | 22,162 | 20,562 | 0.93 |
| heavy | update_single | 16,856 | 16,208 | 0.96 |
| heavy | insert_bulk | 5,616k | 4,367k | 0.78 |
| heavy | update_bulk | 5,079k | 4,607k | 0.91 |

- Not built: the small-document compact attempt, which costs 2,280 B per single write today; slice 2 already removes 1,040 B of it. **Estimated** remainder: about 1.2 KB per single write.
- **Files:** `Engine/Engine/{Insert,Update,Sequence}.cs`, `Engine/Pages/CollectionPage.cs`, `Engine/Disk/Serializer/BufferWriter.cs`. Put the scalar-key helper in a new partial file of `BsonExpression`, so slice 4 can run in parallel.
- **Benefits:** all frameworks, all users. **API:** none.
- **Risk:** low-medium. Field order (`_id` first), sequence behaviour with concurrent writers, and multi-value index keys must stay the same.
- **Tests:** `AutoId*`, `UpdateIndexDiff`, index and vector tests. New: concurrent explicit ids against auto-id. **Size:** S. **Depends on:** nothing; measure it after slice 1.

### Slice 4: cheaper query opening

- **Change:** share an expression's field set instead of copying it for every node of every bind, skip field collection when the whole document is selected, and remove LINQ, closures and wrapper iterators from planning and `QueryExecutor`.
- **Saving (measured):** 1,008 B per query, about 10% of a find, if every internal reader uses the shared set. The safe version of the prototype kept only 568 B, because some internal readers still copy; converting them is part of this slice. **Estimated** further: 1–1.5 KB from index choice (800 B) and wrapper iterators (about 300 B).
- **Files:** `Engine/Query/QueryOptimization*.cs`, `Engine/Query/QueryExecutor.cs`, `Engine/Query/Structures/QueryPlan.cs`, `Document/Expression/BsonExpression.cs`, `BsonExpression.Binding.cs`.
- **Benefits:** all frameworks, all users. **API:** none. `BsonExpression.Fields` is a public, mutable set, so public reads must still get their own copy. Sharing it naively let one caller corrupt cached expressions; existing tests caught this.
- **Tests:** `ParsedExpression*`, `LinqExpressionCache`, `ExpressionCacheControl` (its field list must be extended), query plan tests. **Size:** M. **Depends on:** nothing.

### Slice 5: generated LINQ uses the translation cache

- **Change:** `BsonMapper.GetGeneratedExpression` translates every lambda again on each call. Give generated collections their own `LinqExpressionCache` that uses the generated value converter.
- **Saving (measured):** `query_index_eq` 13,794 to 9,981 B and `exists_index_eq` 12,746 to 9,013 B (small), including about 1 KB from slice 4. Generated LINQ queries then cost about the same as mapped ones.
- **Files:** `Client/Mapper/BsonMapper.cs`, `Client/Mapper/Linq/LinqExpressionCache.cs`.
- **Benefits:** all frameworks, generated collections. **API:** none.
- **Risk:** low-medium. Refusals (captured objects, unregistered members) and trimming of captured strings must match the uncached path. Check that the cached evaluators cause no trim or AOT warning; the prototype was not published as Native AOT.
- **Tests:** the 96 generated-mapping tests passed; add cached-against-uncached parity and run the AOT smoke app. **Size:** S. **Depends on:** nothing.

### Slice 6: generated reader straight from the page

- **Change:** the generator emits a second read method that takes a `GeneratedDocumentReader`. The engine finishes a whole-document query by calling it instead of building a `BsonDocument`.
- **Saving (measured, on top of slices 1 and 2):**

| entity | operation | before | after | after/before |
|---|---|--:|--:|--:|
| small | find_by_id | 9,957 | 9,861 | 0.99 |
| small | find_by_id_1doc | 8,481 | 8,385 | 0.99 |
| small | find_by_id_in_tx | 5,879 | 5,783 | 0.98 |
| small | query_index_eq | 13,670 | 13,790 | 1.01 |
| small | scan_filter_1pct | 2,151k | 2,084k | 0.97 |
| small | scan_all | 11,650k | 4,611k | 0.40 |
| medium | find_by_id | 10,476 | 9,743 | 0.93 |
| medium | find_by_id_1doc | 9,977 | 8,913 | 0.89 |
| medium | find_by_id_in_tx | 6,506 | 5,774 | 0.89 |
| medium | query_index_eq | 14,637 | 14,041 | 0.96 |
| medium | scan_filter_1pct | 2,237k | 2,102k | 0.94 |
| medium | scan_all | 19,269k | 5,860k | 0.30 |
| heavy | find_by_id | 16,180 | 15,140 | 0.94 |
| heavy | find_by_id_1doc | 15,201 | 14,161 | 0.93 |
| heavy | find_by_id_in_tx | 12,200 | 11,160 | 0.91 |
| heavy | query_index_eq | 19,916 | 19,012 | 0.95 |
| heavy | scan_filter_1pct | 2,995k | 2,822k | 0.94 |
| heavy | scan_all | 75,667k | 57,747k | 0.76 |

- **New public API, needs approval:** sealed class `GeneratedDocumentReader` (`ReadField`, `IsNull`, `IsString`, `Skip`, `ReadValue`, typed `Read…` methods) and one extra `GeneratedEntityMap<T>` constructor. Maps compiled by an older generator keep working through documents.
- **Files:** `LiteDB.SourceGenerator/Emission/GeneratedExecutionEmitter.cs`, `Client/Mapper/GeneratedEntityMap.cs`, new `GeneratedDocumentReader.cs`, `Client/Database/{GeneratedLiteCollection,LiteQueryable}.cs`, `Engine/Query/{Query,QueryOptimization}.cs`, `Engine/Query/Structures/QueryPlan.cs`, `Engine/Query/Pipeline/{BasePipe,QueryPipe}.cs`, `Engine/Query/Lookup/DatafileLookup.cs`, `Engine/Disk/Serializer/BsonElementReader.cs`, `Engine/Storage/CompactDocumentReader.cs`.
- **Benefits:** generated collections on every framework the generator supports. The saving was measured on net8.0 and net10.0.
- **Risk:** high; solve these before merging:
  - *User code must not run inside the engine read.* The engine stops the database on any `IOException` raised there, so a property setter that throws one could close it. Read all values into locals, release the page, and construct the entity outside the engine's error handling.
  - *Property setters must run in declaration order,* as today. The prototype assigns in stored order.
  - *The materializer must not stay on the `Query` object.* In the prototype, a later `ToDocuments()` on the same query could receive it.
  - Missing fields, nulls, duplicate names, unusual stored types and conversion errors must match the document path.
- **Tests:** `BsonCompatibilityVector` extended to compare the direct reader, the document path and runtime mapping over both storage formats; malformed documents; setters that throw or call the database; early disposal of a reader; Native AOT smoke. New public members need `api:` reachability markers.
- **Size:** L (prototype +355). **Depends on:** slice 2; do it after slice 4, which changes `QueryOptimization.cs`.

### Slice 7: fixed cost of transactions and commits

- **Change:** remove LINQ and closures from `PersistDirtyPages`, size or avoid the snapshot dictionaries, avoid parsing the collection page again when it has not changed, and avoid checkpoint-attempt objects when no checkpoint is due.
- **Saving (estimated):** 3–4 KB of the 10.6 KB left in a small single insert and about 1 KB per query. Measured remainder in that insert: pages 3.5 KB, commit 2.9 KB, transaction 1.2 KB; 1.3 KB of it is the checkpoint attempt.
- **Files:** `Engine/Services/{TransactionService,SnapShot,WalIndexService}.cs`, `Engine/Disk/DiskService*.cs`, `Engine/Pages/CollectionPage.cs`.
- **Benefits:** all frameworks, all users, mostly small transactions. **API:** none.
- **Risk:** high for its size: this is commit and recovery code. Keep the confirmation page, the free-list links and every checkpoint verification step. Do not share a parsed collection page between snapshots unless it is proven immutable.
- **Tests:** transaction, `Checkpoint*`, `MvccCheckpoint`, power-loss and crash suites. **Size:** M. **Depends on:** slice 3 (`CollectionPage.cs`).

### Slice 8: generator coverage and transactions

- **Change:** (a) nested generated entities, `List<T>` and arrays of supported types, typed dictionaries; (b) init-only properties, constructors, positional records; (c) a generated-collection entry point for `ILiteTransaction`.
- **Saving:** none by itself. It decides how many users get slices 5, 6 and 9.
- **Files:** `LiteDB.SourceGenerator/**`, `docs/AOT.md`; for (c) `Client/Transactions/*`.
- **New public API, needs approval:** for (c), a `GetGeneratedCollection<T>` extension on `ILiteTransaction` backed by an optional interface. Adding a member to the existing interface would break implementers.
- **Risk:** medium. Stored documents must equal runtime mapping, and mapper customisations that generated code cannot honour must still be refused.
- **Tests:** compatibility vectors per new shape, generator diagnostics and incrementality tests, AOT smoke. **Size:** L; (a), (b) and (c) can ship separately. **Depends on:** slice 6 for the emitter; (c) is independent.

### Slice 9: generated direct writes (decide after slice 3)

- **Change:** the generated map writes fields straight into the encode buffer and supplies `_id` and simple index keys from properties. Collections with computed or vector indexes keep using documents.
- **Saving (estimated):** at most the write table in section 4: 0.6–3.2 KB per document.
- **New public API, needs approval:** a `GeneratedDocumentWriter` and another map constructor.
- **Files:** the emitter, `GeneratedEntityMap.cs`, `GeneratedLiteCollection.cs`, `Engine/Engine/{Insert,Update}.cs`, `DataService.cs`, `DocumentStorageCodec.cs`, `CompactDocumentWriter.cs`.
- **Benefits:** generated collections, all frameworks. **Risk:** high: two write paths must produce identical bytes, index keys and auto-ids.
- **Tests:** stored bytes and index contents compared with the document path for every supported shape. **Size:** L. **Depends on:** slices 2, 3 and 6.

## 7. Order and parallel work

| wave | slices | notes |
|---|---|---|
| A | 1, 2, 3, 4, 5 | Can run in parallel. The only shared file is `DataService.cs` (slices 1 and 2, different methods). |
| B | 6, 7, 8c | 6 needs 2 and 4. 7 needs 3. 6 and 7 share no files. 8c may need `GeneratedLiteCollection.cs`, which 6 changes; if so, do it after 6. |
| C | 8a, 8b | After 6, because both change the emitter. |
| D | 9 | Decide with new numbers after wave A. |

Merge order: **1, 2, 3, 4, 5, 6, 7, 8, 9.** If capacity is short, 1 and 2 give most of the gain for everybody, and 6 gives most of the source-generation gain.

**Overlap with `v6/phase7-storage`** (at `1ef3e5b5a`): none with any library file changed by the prototypes, and none with the extra files listed for slices 7–9. Slices that add `.github/safety` markers or ledger entries will touch files that branch also changes.

Each slice should rerun the allocation report with its parent commit as `baseline_ref`, and add a small allocated-byte test.

## 8. Do not do

| idea | why not |
|---|---|
| Generate LINQ predicates to save allocation | Translations are already cached. Under Native AOT it could save CPU time, which is a separate question. |
| Change `Query.EQ` and similar helpers to parameters | Already decided: their text is public and people compose it. `Query.Parameterized` exists as the opt-in. Mention it in the performance docs. |
| Pool `BsonDocument`, `BsonValue` or entities | Users can keep them. |
| Read links or keys lazily from returned index nodes | The page can be reused after a `yield` or safepoint. |
| Keep page slices across safepoints | Same reason. |
| Avoid boxing by changing `BsonValue.RawValue` | It is public API. |
| Drop corruption, bounds or checkpoint checks | Not allowed, and the cost is in how they are written, not in the checks. |
| Turn compact storage off | It would hide the regression and lose the space saving; slice 2 fixes the cause. |

## 9. Open product questions

1. **Approve the public API for the generated reader (slice 6)?** Recommendation: yes, marked as for generated code only. Without it, source generation has no large saving to offer.
2. **Approve a generated-collection entry point for transactions (slice 8c)?** Recommendation: yes, as an extension plus an optional interface.
3. **Which model shapes come first?** Recommendation: nested entities and lists of entities, then other element types, then records and constructors.
4. **Is generated direct writing (slice 9) in this PR?** Recommendation: decide after wave A. It is the riskiest slice and adds a second write path.
5. **One PR or a stack?** Recommendation: a stack with one PR per slice. Slices 1, 2, 6 and 7 each need their own careful review.

## 10. Evidence

| run (JKamsker/LiteDB) | what | commits |
|---|---|---|
| 51183618472 | **Baseline**: v5, v6, all APIs, compact and BSON storage, attribution | library `508928a7a`, harness `cabe7697d` |
| 51186255823 | Slice 1 prototype against baseline | `v6/wip-perf-proto-walk` `94892ae3a` |
| 51187846566 | Slice 2 prototype against baseline | `v6/wip-perf-proto-codec` `9b48e0b9d` |
| 51188827841 | Slices 1+2 against baseline | `v6/wip-perf-proto-both` `7b108865f` |
| 51189639345 | Slice 6 prototype against 1+2 | `v6/wip-perf-proto-direct` `8f42c85d5` |
| 51189896444 | Parts of 3, 4, 5 against the previous one | `6e6fd6466`, before the field-set fix |
| 51191176409 | **All prototypes against baseline** | `v6/wip-perf-proto-glue` `e3529970a` |
| 51181002881 | First baseline, superseded (see section 2) | |
| 51186212146 | Cancelled by me: wrong baseline commit | |

Artifacts: `/tmp/litedb-proto/phases/perf-alloc-design-evidence/run-<id>…/`. The scratch branches are on the fork.

**Local tests of the prototypes (net8.0, focused filters, not the full suite):**

- Slice 1: 1,450 passed.
- Slices 1+2: 775 passed with the `FullDocumentScan` counter expectation changed locally.
- All prototypes: 2,144 passed, 3 failed. Two are that counter expectation. One is `ExpressionCacheControl_Tests`, which lists the fields a bind must copy and needs the new ones.
- All prototypes: all 96 generated-mapping tests passed.
- Not run: the full test suite, Native AOT publish, Windows, macOS.
