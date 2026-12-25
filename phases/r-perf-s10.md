# Review: slice 10, compile a query expression only when it is executed

Reviewed `c0f1696e59306f47e9ab19a049c750b37b2e2c93` against its parent `dd57fadd9`.
Evidence: `/tmp/litedb-proto/phases/r-perf-s10-evidence/`.

## Verdict: approve

0 blocking, 1 minor, 2 nits. I found no input for which the slice returns a different value, type, order or exception than
the parent, apart from the crash it fixes. The minor finding is about a test, not the product code. It should be fixed when the slice is integrated.

## Minor

### 1. The test for "do not look in the cache again" does not test it

- **Where:** `LiteDB.Tests/Expressions/ExpressionDeferral_Tests.cs:173`, `An_equal_source_executed_in_between_does_not_replace_the_expression`.
- **Problem:** the test gives two expressions the same text with `value.Source = array.Source` after `Create`. The pending
  compilation copied the old text during `Create`, so the two never meet in the cache.
- **Shown by:** I made `GetOrCompile` look in the cache first (M3), and separately made it use the delegate `Add` returns (M4).
  All 104 tests of the slice that I ran pass with either change. With M3 or M4 the product returns wrong results for `f[*] ALL = 1`.
- **Why it matters:** `docs/rules/query-expressions.md` states this as a rule, because breaking it gives wrong results. With M3 and without
  `ShareFunction` (M1), the stack overflow is back. Each guard hides the loss of the other: M1 alone and M3 alone both pass
  every test. Someone could remove one as redundant and see green.
- **Fix:** use two real texts, `f[*] ALL = 1` and `f ALL = 1`. Create both, execute the second, then the first.
  `ReviewS10_EqualSource_Tests.cs` does this. It passes on the slice and fails with M3 and with M4.

## Nits

1. **`[1, 2] ANY = $._id` with new literals still compiles twice per query**, also with an index (`any-literal.txt`). The list becomes
   `ITEMS([1,2])` and then `ARRAY(ITEMS([1,2]))`, which are neither literals nor comparisons. It is no worse than the parent, but
   `docs/memory-management-proposal.md` says "an index lookup compiles nothing". LINQ `Contains` uses parameters and is not affected.
2. **Two effects have no test.** The tests still pass if the expression never stores the compiled delegate (M5, one extra call per
   document), or if the pending object keeps its tree after compiling (M6).

## What I checked and found correct

- **Same results.** 15,000 engine queries from my own generator, checked document by document against expressions compiled the old
  way: AND, OR, `= true`, `= false`, BETWEEN, IN, LIKE, ANY, ALL, literal and parameter lists, nested four deep, constant branches
  that force rebuilt predicates, with and without indexes, binary and IgnoreCase collations (en-US, tr-TR). A third of the texts
  come back with other parameters. All equal on net10.0 Debug, net8.0 Release, and in the mode for runtimes without dynamic code.
- **Shared values.** A constant returns one instance per expression, as before. Arrays and documents are new at every level.
  Changing the results of `Select` or `UpdateMany` with a literal document does not reach the next row or execution.
- **Late failures.** I made the first compilation throw (stack, memory, invalid operation) inside Find, Count, DeleteMany, UpdateMany
  and Select, with and without an explicit transaction: 30 cases. The caller gets the original exception, no lock or transaction
  is left, the next execution works, and writing, checkpoint and `EnsureIndex` work afterwards. DeleteMany and UpdateMany roll
  back an explicit transaction, as they do for any error while running.
- **Do real expressions fail to compile late?** I compiled every pending expression at once and logged failures: none in about 190,000
  (my generator and stress tests, and about 1,300 LINQ, SQL, GROUP BY, expression and vector tests), apart from the 30 I injected.
  In those runs only tests that inject a failure or count compilations failed, as they must with this change.
- **Depth.** Long comparison chains, OR chains and nested literal arrays on 256 KB and 1 MB stacks (`depth-probes.txt`): the slice
  never fails earlier than the parent. For comparison chains it gets further (900 levels at 256 KB, where the parent overflows).
- **Threads.** The field is read once per decision and only ever changes from pending to compiled. The pending object is complete
  before it is stored, and the compiled delegate is published with a volatile write inside a lock. Without the lock the slice's
  race tests fail. My test with 12 threads, 3,000 texts each used four times, and a full cache gave right results.
- **Self-calls.** Both places that rebuild an expression (`RebuildLogical`, `NormalizeContains`) share the operands' functions. A
  rebuilt expression only calls expressions with a shorter text, so a cycle cannot form. I found no third place.
- **The crash fix.** The author's example ends the test host with a stack overflow on the parent and returns 4 on the slice.
- **Lifetime.** Parameters and the `LiteDatabase` are collected after queries with rebuilt predicates, `ANY` lists and nested filters.
  The pending object holds only LiteDB's own tree and delegates, no user type, so slice 5's rule for unloadable assemblies still holds.
- **Other readers of the function.** Only the files in `Document/Expression` read the field. Index keys, vector index, ORDER BY, GROUP BY,
  HAVING, Include and primary-key deletes all go through `Execute` or `ExecuteScalar`. Indexes on `a = 1` and on an OR work and reopen.
- **Compiling twice** is the only cost I found of not looking in the cache again.
- **The slice's tests** catch a shared literal array (M2), a missing lock (M8) and a wrong key in a literal document (M9).
- **Hosted CI:** litedb-org/LiteDB run 51296293420 is for this commit: 35 jobs succeeded, 4 skipped, Native AOT parity included.

## With the other slices

I put `5abf878b9` (4), `ff0582261` (5), `1b507fee1` (7) and `30b8c4f0a` (6) on top of the slice, one commit each.

- Git reports conflicts only for slice 4, in the coverage ledger and the field list of `ExpressionCacheControl_Tests`.
- No conflict in behaviour found. The combined tree passes 1,807 tests on net10.0 (expression, query, mapper, slice 5's cache and
  unloading tests, and mine).
- Pick the commits, do not merge the branches: slices 4, 5 and 7 were cut from older bases, and merging 7 brings back older versions of
  slices 1 to 3 as conflicts.

## Not checked

- Speed and allocation numbers: no benchmarks on this machine. I did not check them against the hosted runs.
- Native AOT binaries and ARM64 locally. I relied on the hosted run and on reading the code.
- .NET Framework and Mono at run time; the netstandard2.0 build succeeds.
- The two known findings in the author's log, as asked.

## Side effect of my work

This repository has `git rerere` switched on. My first trial merge saved 12 throwaway conflict resolutions in the shared
`.git/rr-cache`, where they could have been replayed in a real merge. I deleted those 12 and left all others alone.
