# Review of perf-s4 (cheaper query opening) and perf-s5 (LINQ cache for generated collections)

- Slice 4: `v6/wip-perf-s4` = `fcfcb0259`, parent `ed0799232`.
- Slice 5: `v6/wip-perf-s5` = `695665da5`, parent `fcfcb0259`.
- Evidence: `/tmp/litedb-proto/phases/r-perf-s4-s5-evidence/` (`probes/` programs, `out/` output, `mutations/` deliberate breaks).

## Verdicts

| | Slice 4 | Slice 5 |
|---|---|---|
| **Verdict** | **approve** | **approve** |
| Blocking | 0 | 0 |
| Minor | 1 (test gap; the code is correct) | 1 (keeps unloadable assemblies loaded) |
| Nit | 1 | 0 |

I found no query for which either slice returns a different result, plan or exception than its parent.

## Findings, slice 4

### Minor 1: two rewritten rules have no test

I broke each rule on purpose. The author's 66 tests for both slices still pass, and so do 1,256 tests from the
query, mapper, expression and cursor suites plus the tests of the four issues that use HAVING.

| Broken on purpose | What a user would see |
|---|---|
| `QueryOptimization.cs:177`: fields used by HAVING are not loaded | `SELECT @key FROM c GROUP BY A HAVING SUM(*.B) > 9` returns no group instead of one. Silent wrong result. |
| `QueryExecutor.cs:153`: no `try/finally` around `RemoveCursor` | If removing the cursor throws, the query's transaction stays open. The log names this as preserved. |

- **Why the first one passes:** every grouped query in `QueryPlanCorpus.cs:132-140` selects `COUNT(*)`, which loads the whole
  document, so `DefineQueryFields` returns before it reaches HAVING.
- **Reproduced with:** `probes/gap` (output `out/gap.txt`) and `probes/cur` (`mutations/cur-diff-release-not-in-finally.txt`).
- **Suggested fix:** add the SQL query above as a test, and add a corpus shape that selects `@key` with `HAVING SUM(*.Score) > 9`.
  For the second rule, a cursor test in which `RemoveCursor` fails; `probes/cur` does it by setting `_openCursors` to null.

### Nit 1: three smaller breaks also pass those tests

- `QueryExecutor.cs:137`, the "no more active transaction" check removed: the query still fails, but with a different message.
- `QueryExecutor.cs`, the last `Elapsed.Stop()` removed: the timer keeps running after a query ends inside a read.
- `QueryOptimization.cs`, fields of includes not collected: the reported plan changes. I saw no changed result.

My comparison with the parent notices all three.

## Findings, slice 5

### Minor 1: a cached query keeps an unloadable assembly in memory

- **Where:** `LinqExpressionCache.cs:116`. `Entry._tokens` holds the `Type` and `MemberInfo` of the captured closure.
- **Input:** a long-lived mapper; a plugin in a collectible `AssemblyLoadContext`; the plugin queries a generated collection
  and captures its own field or property, for example `x => x.Score == b.N`. Then the context is unloaded.
- **Expected**, as on `ed0799232` and slice 4: the assembly unloads. **Actual:** it stays until the entry is evicted or the
  mapper is released. After 1,200 other query shapes it does unload.
- **Reproduced with:** `probes/mem` and `probes/plug`, net8.0 and net10.0 (`out/mem-*.txt`, "1 query kinds" and "2 query kinds").
- **Why it does not block:** the amount is bounded by the 256 entries. Runtime-mapped collections already do this on the parent,
  and there queries that capture `b.A.First()` did not unload in my test either, for generated collections too.
- **Suggested fix:** do not publish a shape that contains a type or member from a collectible assembly (`Type.IsCollectible`,
  not available on netstandard2.0), for both caches. Or accept it and add one line to the slice's log.

## Your questions

### Slice 4

**1. Can anything change a shared field set? No.**
- In the library, sets are only filled before they are assigned. The places that extend one (`ReadDocument`, `CompactDocumentReader`,
  `VectorIndexQuery`) copy it first. The shared set is never returned publicly.
- 2,000 random sequences of create, bind, And/Or, LINQ, change any node's public `Fields`, and query: identical to the parent (`probes/fld`, net8.0).
- The author's tests notice all four ways I broke the sharing rules, including the race between two first readers.

**2. Plan choice: unchanged.**
- 120,000 random queries per framework, plan and result, from my own generator (`probes/plan`): byte-identical to the parent on net8.0 and net10.0.
- Covered: 4 collations; unique, non-unique, dropped and vector indexes; index ties; several usable predicates; repeated terms;
  ordered and legacy-ordered planning; the same `Query` object run twice.
- Mix: 45,922 with includes, 19,976 grouped, 62,703 ordered, 12,498 with a vector target, 15,060 that raise an exception.

**3. Cursor and transaction release: unchanged.**
- 96 scenarios, identical traces on parent, slice 4 and slice 5, on both frameworks (`probes/cur`). They cover every case you listed,
  plus I/O errors, `SELECT INTO`, `FOR UPDATE`, interleaved cursors, and rollback, commit or close under an open cursor.
- **Order:** the trace does not show whether the cursor or the transaction goes first, so I tested that separately (`probes/ord`). While the
  cursor is being removed, the transaction is still registered, for six ways a query can end. A swapped version is detected.
- The same program makes `ReleaseTransaction` itself fail. The outcome is identical on the parent.

### Slice 5

**4. Wrong reuse: none found.**
- 200 query families with changing captured values, 300,000 calls per framework, each compared with a direct translation (`probes/linq`): 0 differences
  in source, parameters and their types, fields, number of getter calls, results under two collations, and the full exception chain.
- They cover every case in your list. Mapper settings and converters change between calls. About 167,000 calls per framework were served from a template.

**5. Isolation: holds.**
- One mapper shared by four databases with different collations, generated and runtime collections mixed, 6 threads, 8 mapper settings,
  72,000 queries per framework (`probes/iso`): every answer equals that of a fresh mapper and database.
- This uses real source-generated maps. Two mappers and changed member metadata are covered by the author's tests, which notice a shared or static cache.

**6. Memory: bounded, apart from minor 1.**
- No captured object stays alive (0 of 12, including nested closures and failing getters).
- 16 threads and 3,412 different queries: exactly 256 entries, at most 4 per bucket (`probes/conc`).

**7. Shapes marked as not reusable: correct.**
- An exception during translation leaves before anything is published, so an unrelated failure cannot mark a shape.
- The mark only leads to a direct translation, so it can cost time but cannot give a wrong result.
- A shape first seen with one constant node used twice stays marked, and later trees with separate nodes are then always translated. Performance only.

**8. Trimming and AOT: the justification is true for every caller.**
- `SerializeCaptured` has two callers, `Bind` in the translator and `Entry.Bind`. Both use model mapping only for a runtime-mapped root other than `BsonDocument`.
- That path is reached only through APIs marked `RequiresUnreferencedCode`. For `BsonDocument` collections, an existing test fails when the cached path uses model mapping.
- This is from reading the code; I did not publish an AOT build myself.

## Tests, savings, simplicity

- **Deliberate breaks:** 36, of which 21 fail the author's tests. Of the other 15:
  - 5 fail an existing suite: vector index accepted, enum setting ignored, predicate flag ignored, shared node reused, model mapping on `BsonDocument`.
  - 5 are listed under slice 4 above, and the swapped release order fails only `probes/ord`.
  - 2 changed nothing I could observe: the preferred index despite an include, and the engine's error handler in `MoveNext`, which I take to be covered by `BsonDataReader`.
  - 2 are in cache rules that exist on the parent and have no test there either: the 256-entry limit and the redirected abstract id for runtime maps.
- **Independent oracle:** yes. The recorded plans and the cursor tests pass on `ed0799232`. The LINQ tests compare with a direct translation.
- **Allocation tests:** all 8 of slice 4 fail on its parent. On slice 4, slice 5's 5 allocation cases, 2 tree-expansion cases and 2 cache tests fail and the
  other 19 pass, once assertions on the new counter are removed. Both match the logs.
- **Savings:** real, and measured against the right parents. I recomputed the medians from the CI artifacts. The measured commits have the same library as the reviewed heads.
  - Slice 4: 137 of 148 rows lower, 11 equal, none higher, on both frameworks.
  - Slice 5: 41 lower and 1 higher on net8.0; 30 lower and 7 higher on net10.0. The higher rows are as small as the log says.
- **Hosted CI** 51232420945 on `695665da5`: success, 35 jobs passed, 4 skipped (macOS build and tests, Linux ARM64 tests, repro-runner).
- **Simplicity:** the code is proportionate. `QueryExecutor` is easier to follow than before.

## Existing on the parent, does not block

- On runtime-mapped collections a cached query wraps an `InvalidOperationException` from a getter or converter in `NotSupportedException`; the first call does not. The author reports this too.

## Suspicion, not reproduced

- `BsonExpression.Fields.cs`: if a caller adds `null` to a public `Fields` set, the default name of a scalar result could differ from the parent.

## Not checked

- macOS, Windows, .NET Framework, and encrypted or Shared-mode files.
- An AOT publish of my own, and the complete test suite locally.
- The allocation harness was not run here, as instructed.
