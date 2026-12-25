# Slice 4: cheaper query opening

Branch `v6/wip-perf-s4`, one commit `5abf878b916850bf346dcfa77dc2b434bf630ee6` on `ed0799232` (`origin/v6/perf-sourcegen`).

## What changed and why it is safe

**Shared field sets** (`BsonExpression.Fields.cs`, new). An expression keeps one `_sharedFields` set, which nothing changes
after it is assigned. Bound copies and cached templates share it instead of copying it for every node of every bind.
- Public `Fields` still gives the caller a set of its own. The first public read makes a copy (`_callerFields`,
  published with `CompareExchange`). A caller who changes it changes that expression and later binds of it, as before,
  never a template or another expression.
- The library reads through internal `UsedFields` and copies through `ShareFields()`.

**Planning** (`QueryOptimization*.cs`)
- Field collection stops at once when `$` is selected. The empty set is created per plan, not shared statically.
- LINQ and closures became loops. Index candidates keep the collection page's order, so ties resolve as before.
- Vector planning keeps its LINQ; only vector queries reach it.

**`QueryExecutor`**: one private iterator with `try/finally` replaces the iterator plus the `OnDispose` and
`StartDisposable` wrappers. The order on close is unchanged: remove the cursor, then release the transaction if this
query opened it, also when removing the cursor throws.

## Files outside the plan's list (small edits)

- `.Fields` to `.UsedFields`: `Index.cs`, `VectorIndexQuery.cs`, `QueryOptimization.IncludedFields.cs`,
  `IndexExpressionIdentity.cs`, the `BsonExpressionFactory*` files and `BsonExpressionParser.cs`.
- LINQ removed: `IndexCost.cs`, `OrderBy.cs`, `QueryPlan.cs`, `HashSetExtensions.cs`.
- `EnumerableExtensions.OnDispose` is no longer used by the library. It stays because it has a test.

## Tests

- `QueryPlanParity_Tests`: 1,188 plans over 12 index sets, recorded from the parent commit in `Resources/QueryPlans.txt`.
  A larger dump of 77,892 plans, not checked in, is byte-identical between parent and slice on net8.0 and net10.0
  (sha1 `63ad4603...`; the recorded set is `47b6550f...`).
- `LiteDB.AotTestHost.csproj` embeds `QueryPlans.txt` too, because that host lists its resources itself. Without it the
  parity test failed there under both JIT and Native AOT, which CI reports but does not gate.
- `ExpressionFieldSet_Tests`: public reads own their set, binds are independent, library reads neither copy nor change sets.
  Changing one internal read back to `Fields` makes it fail.
- `QueryCursorRelease_Tests`: cursor and transaction release on every way a query can end. 24 pass on parent and slice.
- `QueryOpeningAllocation_Tests`: 8 cases. All 8 fail on the parent and pass here.
- Changed assertion: `ExpressionCacheControl_Tests` lists the fields of `BsonExpression`. `Fields` became `_sharedFields`
  (copied) and `_callerFields` (excluded on purpose). Ledger entry `perf-s4-expression-field-inventory`.

Bytes per operation, parent -> slice (where net8.0 and net10.0 differ, both are given):

| Step | Before | After |
|---|---:|---:|
| Bind `Age = @p` | 752 | 360 |
| Bind `Age > @p AND Name = 'x'` | 1,792 | 840 |
| Plan `_id = 5` or `Age = 5` | 1,928 / 1,872 | 840 |
| Plan `Age = 5`, select and order by `Name` | 2,648 / 2,592 | 1,392 |
| Plan full scan | 1,560 / 1,504 | 600 |
| Plan single field `Age` | 2,608 / 2,456 | 1,224 |
| Open and close a cursor | 2,464 | 2,168 |

## Checks

- Release build of the solution: 0 errors, the same warnings as the parent.
- Focused tests: net10.0 1,412 passed on this commit. net8.0 1,391 passed before `QueryCursorRelease_Tests` was added;
  the net8.0 run on slice 5's head (1,645 passed) includes those.
- As a Native AOT binary (local test host, net8.0 and net10.0): all new and changed tests of this slice passed.
- Coverage, fault points, reachability, contracts, size, regression proof and net proof: passed. The coverage check
  prints a warning that the ledger entry matches no change in the diff; it does not fail.
- Local runs left out `VectorIndex` tests and `tests.runsettings` (its 300 s session limit cut a local run short after
  497 tests). CI runs both.

## Public API

None added or removed.

## Decisions (mine, not the owner's)

- `Fields` keeps giving out a mutable set per expression instead of becoming read-only.
- Vector planning was left alone.

## Allocation report

`JKamsker/LiteDB` run 51202828904 (success): baseline `ed0799232`, candidate `3280856ad`. The final commit `5abf878b9` differs from it only in
tests and the test host project; the library is identical.
On net8.0 and on net10.0, 137 of 148 rows are lower, 11 are equal and none is worse. Bytes per operation, `small` entity:

| Row | net8.0 | net10.0 |
|---|---:|---:|
| doc find_by_id, one document in the collection | 10,656 -> 8,872 | 10,536 -> 8,808 |
| doc find_by_id | 31,209 -> 29,337 | 31,089 -> 29,273 |
| doc query_index_eq | 38,690 -> 37,205 | 38,629 -> 37,175 |
| doc sql_find_by_id | 31,385 -> 29,345 | 31,266 -> 29,282 |
| mapped query_index_eq | 25,223 -> 23,351 | 25,039 -> 23,223 |
| mapped projection_range | 136,960 -> 134,344 | 136,092 -> 133,572 |
| generated query_index_eq | 27,919 -> 26,431 | 27,769 -> 26,421 |

## Hosted CI

One run on slice 5's head covers both slices; see `perf-s5.md`.

## After the review (`r-perf-s4-s5.md`)

Tests only; the library is unchanged. All of them pass on `ed0799232` too, on net8.0 and net10.0. Each rule was then broken on
purpose, and the listed test failed:

| Rule broken | Test that notices |
|---|---|
| HAVING fields not collected | `GroupBy_Tests.Having_reads_a_field_that_nothing_else_selects` and the recorded plans |
| No `try/finally` around `RemoveCursor` | `QueryCursorRelease_Tests.A_cursor_that_cannot_be_removed_still_releases_its_transaction` (2 cases) |
| "No more active transaction" check removed | `QueryCursorRelease_Tests.A_cursor_refuses_to_read_on_after_its_transaction_was_rolled_back` |
| Last `Elapsed.Stop()` removed | `QueryCursorRelease_Tests.An_open_cursor_is_timed_only_while_it_reads` (extended) |
| Include fields not collected | the recorded plans |

- The corpus has three new shapes: `SELECT @key` with HAVING on `Score`, grouped by `Age` and by `Name`, and `SELECT Name INCLUDE Customer`.
  The 12 new plans were recorded on `ed0799232`, identically on net8.0 and net10.0. None of the old lines changed.
- Nothing from nit 1 was skipped.

## For the integration

`origin/v6/perf-sourcegen` has moved to `6e4acc71a`. A trial merge of both slices conflicts only in
`.github/safety/coverage-ledger.json`, where both sides append an entry; keep both.
