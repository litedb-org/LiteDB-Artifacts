# Slice 10: compile a query expression only when it is executed

Branch `v6/wip-perf-s10`, one commit `7ac7b7df3046dbf3f5132a768ab3d35a29f885c6` on `v6/perf-sourcegen` (`dd57fadd9`).
It replaces the reviewed head `c0f1696e5`, which "final head" means below. The library code is the same.
Evidence: `/tmp/litedb-proto/phases/perf-s10-evidence/`.

## What changed and why it is safe

- **Constants** (`BsonExpressionLiteral`, new). A tree made only of constants, arrays and documents is evaluated directly: no
  compilation and no cache entry. A constant returns the same instance each time. An array or document is built anew by the same
  operator the compiled code calls, so a caller who changes a result does not change the expression.
- **Comparisons** compile on first execution, as AND and OR did (`DeferredScalar`). After that the expression calls the compiled
  delegate directly, so AND and OR also lose the extra call they had per document.
- **IN and BETWEEN lists** are covered by the first point. They need no code of their own.
- **No retained parameters.** What waits for compilation holds the tree, its context, the text and the delegate mode, never the
  `BsonExpression`. AND and OR captured the expression, so a cached template kept the first caller's parameters alive. Fixed.
- **One field instead of two.** `_funcScalar` and `_funcEnumerable` were never both used. `_function` now holds either delegate or
  the pending compilation. My first version added a field and made 118 allocation rows 8 to 120 B larger.
- **It compiles its own tree and does not look in the cache again.** `Source` does not identify the code: `a ALL = 1` and
  `a[*] ALL = 1` have the same one but differ when `a` is missing.
- **Predicates rebuilt by the optimizer** take over the functions of their operands. This fixes a crash, see Findings.

## Errors

Type errors come from building the tree, which still happens in `Create`, so they appear at the same point. To look for errors raised
by compiling, I temporarily compiled every deferred expression at once and logged failures: none in the focused suites (the Index
and Memory part stopped at the 300 s session limit) and none in 6,000 LINQ shapes. What remains is theoretical: running out of
stack or memory while compiling a very deep comparison now surfaces at the first execution. It is not turned into another
exception, does not stop the engine, and the next execution tries again.

## What a user could notice

- `$database` `cache.compiledExpressions` is lower, because it counts only what was compiled. No code reads it apart from tests.
- Queries that ended the process with a stack overflow now work.
- After a failed first compilation, AND and OR try again instead of repeating the same exception for ever.
- Several expression objects with the same text, all created before the first one runs, compile once each.

No public API added or removed.

## Tests

- `QueryCompilation_Tests`: compilations per query for 24 forms (`Query.*`, `Find(string)`, SQL, LINQ, Count, Exists, DeleteMany,
  UpdateMany), with and without an index. With an index: 0 for all. Without: 0, or 1 where the compiled predicate is needed.
  On the parent 46 of 48 fail with 2 to 4 compilations. The two LINQ cases pass there because LINQ was already parameterised.
- `ExpressionDeferral_Tests`: every operator compiles once on first execution; literals; same or new instance; parameters released;
  16 threads racing; retry after a failure; equal `Source`; rebuilt predicates. On the parent the comparison, literal, parameter,
  race (`=`, `IN`) and retry tests fail, and the rebuilt-predicate test ends the test host with a stack overflow.
- `ExpressionDeferralParity_Tests`: generated expressions against direct compilation of every node.
- `ExpressionDeferralAllocation_Tests` (4): all fail on the parent. net10.0 bytes: `Query.EQ` 16,484 -> 4,247, `Between`
  19,135 -> 5,925, `In` 19,869 -> 6,645, indexed `FindOne` 23,192 -> 10,968 (measured before the fields were merged).
- One existing assertion changed on purpose: the field list in `ExpressionCacheControl_Tests` names `_function` instead of the two
  old fields. Ledger entry `perf-s10-expression-field-inventory`. The checker warns that it matches no finding.

## Comparison with the parent

Production builds, net8.0 and net10.0, seeds in `parity/`.

- **60,000 generated expressions, 2.78 million observations** (results, exception type and text, public properties; every
  operator, value type, nesting, collations, parameters mixed with literals): identical to the unpatched parent.
- **1.14 million engine queries** with and without indexes: identical. The parent needed the crash fix below to finish, so this
  part compares with "parent plus that fix".

## Measurements (hosted)

**Index lookup with a new literal value**, `JKamsker/LiteDB` 51284497214 (success), first head `b1e4685c4`, microseconds:

| Linux net10.0 | 5.0.21 | Parent | Here |
|---|---:|---:|---:|
| `Query.EQ`, build only | 209 | 235 | 3.55 |
| `Find(Query.EQ)` | 285 | 316 | 10.9 |
| `Find("Key = 1")` | 287 | 318 | 10.6 |
| `Query.Between` | 375 | 406 | 11.3 |
| `Query.In` | 693 | 781 | 11.7 |
| SQL text | 292 | 317 | 11.3 |

The other three platforms give the same picture: 14 to 18 us here, against 310 to 1,425 us before and in 5.0.21. Methods compiled
per operation: 2.00 -> 0.00. Parameterised and LINQ queries are unchanged.

**Final head**, `JKamsker/LiteDB` 51296303074: `indexed_point_10k` takes 0.036 to 0.050 of the parent's time (20 to 28 times faster).

**Scans are not slower.** Same run, after/before by median: Linux 0.95 to 1.03, Windows net8.0 0.97 to 1.01. Windows net10.0 showed
1.00 to 1.07, some of it beyond the noise range, so I repeated the run: 51299635074 gives 0.97 to 1.01 there, and 0.95 to 1.04 for
all platforms measured. The selective scan never executes a compiled expression, so this change cannot slow it per document.

**Allocation report**, `JKamsker/LiteDB` 51296298586 (success), 148 rows per framework: 115 lower, 20 equal, 13 higher.

| `BsonDocument`, small, net10.0 | Parent | Here |
|---|---:|---:|
| query_index_eq | 24,611 | 13,132 |
| exists_index_eq | 23,528 | 12,052 |
| projection_range | 85,871 | 77,708 |

The higher rows are generated-entity LINQ queries, by 16 to 84 B (at most 0.2%): each execution that translates the query
creates the object that waits for compilation. Slice 5 caches those translations.

### Runs that did not finish

- 51296307741 (lookup speed, final head) **failed, and the harness is the cause**: its scenario `find_emulated_deferral` sets the
  private field `_funcScalar`, which no longer exists. All 14 real scenarios had finished. The scenario can be removed, since the
  library now does what it emulated. I did not touch that branch.
- macOS legs of 51284492365 and 51296303074 were cancelled: GitHub never assigned a runner. In 51299635074 macOS net10.0 passed.

## Checks

- Release build of the solution (`-m:1`): 0 errors, the same warnings per code and file as the parent. A parallel build fails with
  the same 18 errors on the parent too.
- Focused suites on `c0f1696e5`: 5,285 passed on net8.0 and on net10.0, none failed, 1 skipped (a test that matches two filters counts twice).
- Coverage, fault points, reachability, contracts, size against the parent: passed.
- As Native AOT binaries (local test host, linux-x64): all 392 expression and query-count tests passed on net8.0 and on net10.0.
- On top of the other slices (scratch copies, expression, generated, allocation and plan tests, both frameworks):
  - slice 6 head: 664 passed.
  - slices 4 and 5 moved to `dd57fadd9`: 603 passed.
  - slice 5's own branch: 13 query-count cases without an index fail. That branch starts before slice 3, so compact documents
    still need the compiled predicate there. They pass once slice 3 is present.
- Hosted CI, same commit and workflow (`ci.yml`, `workflow_dispatch`):
  - `JKamsker/LiteDB` 51303652263: 31 jobs passed, no job failed. The four macOS Native AOT jobs were cancelled because GitHub never
    assigned a runner, so the run as a whole says "failure".
  - litedb-org/LiteDB 51296293420: **green at the first attempt**, 35 jobs passed, including all four macOS Native AOT jobs. The 4 skipped jobs
    (macOS build and tests, Linux ARM64 tests, repro-runner) do not run at this tier.

## A flaky test of mine, found and fixed

A query-count test failed in about 1 of 25 local runs. The delegate cache is process-wide, and once other tests have filled it, a
new entry can evict the field path the test expects to find. The count tests now start with an empty cache: 2,880 of 2,880 passed
with the cache refilled before every round.

## Findings

1. **Stack overflow that ends the process, fixed here (litedb-org/LiteDB#3198).** Example: `Count("(a = 1 OR LENGTH(b) = 2) AND (c = 1 OR false)")`. The
   optimizer compiled a wrapper under the text of the operand it calls, so it called itself. The code is also in `dev` and in the
   v6 phase branches. Repro: `findings/rebuilt-predicate-overflow.cs.txt`.
2. **`DeleteMany` answered from a multikey index stops the engine, not fixed here (litedb-org/LiteDB#3197).** Example: index `$.tags[*]`,
   `DeleteMany("$.tags[*] ANY <= 5")`, 45 documents: "get only index below highest index". Also in 5.0.21 and `dev`.
   Repro: `findings/multikey-deletemany.cs.txt`.
3. **Two different expressions can share one cached delegate, not fixed (litedb-org/LiteDB#3199).** `a ALL = 1` and `a[*] ALL = 1` have one `Source`, so a
   result for a missing field can depend on which one ran first.

## Decisions (mine, not the owner's)

- Fixing finding 1 here, because deferral touches the same code and the comparison could not run without it.
- One untyped field for the function instead of a third field.
- Not looking in the cache again at first execution, at the price of an occasional second compilation.

## For the integrator

My commit applies on slices 5 and 6 with conflicts only in the field list of `ExpressionCacheControl_Tests` (keep `_function` and
`_sharedFields`) and the coverage ledger (keep both entries). It applies on slice 7 without conflicts.

## After the review (`r-perf-s10.md`)

Only `ExpressionDeferral_Tests`, one sentence in `docs/memory-management-proposal.md` and the commit message changed.

- **Minor 1:** the equal-`Source` test now uses the real texts `f[*] ALL = 1` and `f ALL = 1`. It fails when the first execution looks in
  the cache again (M3) and when it uses the delegate `Add` returns (M4).
- **Nit 1:** the document now names the exception. `[1, 2] ANY = $._id` compiles two functions per new list, even as an index seek.
- **Nit 2:** new tests that an executed expression holds the compiled delegate itself (fails with M5) and that the tree is released after
  compiling (fails with M6).
- **litedb-org/LiteDB#3198** is named in the commit message and at the regression test.
- **Checks on `7ac7b7df3`:** expression, query and SQL tests 1,391 passed on net8.0 and on net10.0. Native AOT binaries 395 passed on both.
  All five guards passed. No new full CI run, as asked.
