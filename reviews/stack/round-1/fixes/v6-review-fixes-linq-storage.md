# v6/review-fixes-linq-storage: H2, H3, M7, M8, M9 (L16 dropped, scope change)

Base `15992ab07` (`origin/v6/fix-3208-lease-once`). Head `2a703b7d5`, 7 commits. Part 1: `H3, M9` and `H2, M7, M8`. Part 2 below: H1, H2, M4 of #3189.

## H3 Compile(bool) missing on .NET Framework 4.6.2; M9 span calls in closed sub-expressions
- Cause: both places that evaluate a closed sub-expression called `Compile(preferInterpretation: true)`. The method does not
  exist on 4.6.2 (MissingMethodException), and the interpreter cannot call methods with span parameters (C# 14 binds
  `ids.SequenceEqual(ids2)` to `MemoryExtensions`).
- Change: `Compile()` in `LinqExpressionTranslator.Evaluate` and `LinqBindingEvaluator`. It interprets by itself without
  dynamic code. The surface test below found one more: `Enumerable.Prepend` in `StringResolver` (`string.IndexOf`), replaced.
- How often something is compiled (by reading): the shape cache is unchanged. First use of a shape compiles once per closed
  sub-expression that is not a constant or a member chain; the second use compiles one evaluator per slot; after that nothing.
  Plain captured variables never compile. 5.0.21 compiled on every query.
- Test: `NetFramework462_Tests` compares all type and member references of the netstandard2.0 build with the 4.6.2 reference
  assemblies and names the caller. Without the fix it lists the 2 `Compile(bool)` calls and `Prepend`; with it, nothing.
  `Compatibility5021_Tests.Closed_expressions_answer_as_5_0_21` fails without the fix (span call) and passes with it.
- One allowed entry: `BsonExpressionCompiler.CompileSingleArgument` still calls `Compile(bool)`. It runs only without dynamic
  code, which .NET Framework never is. The test fails if the entry becomes stale.
- Limit: span calls on captured values still fail under Native AOT (no other evaluator there). New limit 9 in `docs/AOT.md`.

## H2 file storage ignores converters and mapper settings; M8 LINQ on the members of a class ID
- Cause: `LiteFileInfoMapping` was a hand-written map that did not depend on the mapper's configuration, and LINQ took its
  members from generated maps only.
- Change: deleted. `LiteStorage` uses `GetCollection<LiteFileInfo<TFileId>>` and `GetExpression` like 5.0.21.
  `AotCompatibility.KeepMappedMembers` (empty method with a trimming annotation) keeps the members of `LiteFileInfo`.
- Test: `Compatibility5021_Tests` (38 tests). The scenario source runs against the released 5.0.21 package
  (`scripts/generate-5021-mapper-corpus.py`) and against this build: 25 mapper configurations x 7 ID types; per case the stored
  records with a hash of their bytes, what is read back, 14 queries, overwrite and delete. Before the fix all 25 storage
  tests fail (M8 makes even the default mapper fail); after it all pass.

## M7 LINQ on BsonDocument collections ignores converters
- Cause: captured values went through `SerializeGeneratedConstant`, which skips converters for BSON-native types and for the
  declared item type of a list.
- Change: `SerializeDocumentConstant` gives scalars and values with a converter to the mapper. Application objects are still
  refused on `BsonDocument` collections and also on string-ID `FileStorage`, because neither carries a trimming warning.
- Test: the 12 `Linq_on_documents_answers_as_5_0_21` cases; 7 fail before, all pass after.

## Differences to 5.0.21 that remain (listed in the test)
5.0.21 threw and v6 answers: enum in a typed list, `Array.IndexOf`, list index, captured lambda, overwriting a file whose
converter stores no chunk count.

New differences found by the comparison, not fixed:
- Low: v6 calls an overridden `BsonMapper.ToObject` for every document a typed query reads (all collections, not only file
  storage); 5.0.21 called only `Deserialize`. Comes from the earlier projection fix c38e6dc2b (#2033) and is not in the
  migration guide.
- Low: with a `BsonDocument` converter that drops the chunk fields, `OpenRead` reports the damage (`LiteException`); 5.0.21
  returned an empty stream. Intended consistency check of v6.

---


# Part 2: H1, H2, M4 (and the test of M1) of the review of #3189

## H1 LINQ that the engine cannot compute compares with null
- Method: a matrix of 326 LINQ shapes (dates, spans, text, numbers, casts, enums, collections, dictionaries, own operators,
  raw BSON), each answered by C#, by the released 5.0.21 and by this build. Before: 29 null and 49 wrong answers in v6.
  After: 1 null (`Raw["x"][0]` on a missing field, plain BSON semantics) and 22 wrong, all with the same answer in 5.0.21 (below).
- Cause: `TranslateMember` made a path from every member, `TranslateBinary`/`TranslateUnary` dropped or accepted operators
  that do not fit the stored value, and strings, byte arrays and dictionaries went through the functions for arrays.
- Change: `LinqExpressionTranslator.Unsupported.cs`. Refused with `NotSupportedException` when they read the document:
  date - date; members of `TimeSpan`, `DateTimeOffset`, `Uri`; elements of a string, `byte[]`, dictionary; index of a dictionary
  whose key is no string; casts fraction -> short/byte/uint..., char -> number, enum by name -> number outside ==/!=;
  `Convert.To*` of bool/char/enum by name and with a number base; operators of application classes; `&`/`|` on integers
  (failed only in the engine before); unknown unary operators. Without a member of the document the client computes the value
  (`x.Length > end - start` compared with null before).
- Answered now instead of refused, because it was as short: `x.Char == 'b'`, `Count`/`Count()`/`Any()` of a dictionary or
  `BsonDocument`, `(int)`/`(long)` of `float` and nullable fractions (same function as for `double`), `new T[0]`.
- A type with a converter of the application is left alone: only the application knows its stored form.
- Test: `LinqUnsupported_Tests`.

## H2 `x.At.Date` against `utcValue.Date`
- Cause: v6 reduces the captured side on the client and keeps kind UTC; the engine builds the left side without a kind.
- Change: `LinqExpressionTranslator.Dates.cs`. In a comparison where one side is a calendar date of the document, the
  captured `.Date` is bound without a kind. The shape cache keeps that per slot. Unchanged against a plain member, and for a
  date in its own variable (as in 5.0.21).
- Test: `LinqDateKind_Tests` with its own time zone (`LocalTimeZoneScope`: `TZ` on Unix, the cached zone of the process on
  Windows and .NET Framework; it asserts that the zone is active), 5 hours ahead and behind, `UtcDate` on and off.

## M4 range on a nullable member with a computed value
- Change: `LinqComparisonTranslator`: a bound that does not read the document keeps the plain comparison, first the comparison,
  then the null guards. The bound is evaluated once per document, also for null members, so errors are not hidden and `NOW()`
  is not repeated.
- Test: `A_computed_bound_that_does_not_read_the_document_seeks_the_index_of_a_nullable_member` (plan, rows, `FindOne`).

## M1 is H2 of #3184
- Test with a data file written by the 5.0.21 package: `Files_stored_by_5_0_21_with_a_converter_are_read_back`
  (`FileStorage_5_0_21.zip`: `DateTime` as text, as ticks, encoded `string`).

## Found by the matrix, same answer as 5.0.21, not changed
- Medium, needs a decision: `(int)x.Price` rounds (7.6 -> 8), C# truncates (7). `INT32`/`INT64` in the engine.
- Medium, needs a decision: arguments that the translation drops: `Trim('x')`, `Regex.IsMatch(s, p, options)`,
  `Replace(a, b, StringComparison)`, `IndexOf(s, start, count)`, `Guid.ToString("N")`; `AddDays(1.5)` rounds to 2.
- Medium: `x.At > DateTime.Parse(text)` with text that is no date compares with null and matches every document; C# throws. The
  same for `int.Parse`, `Guid.Parse`. The parser runs in the engine with the culture of the database, so the client cannot check it.
- Low: `x.Int / 2` gives 3.5; unsigned and narrowing arithmetic does not wrap; `x.At.ToString()` gives JSON text.

## Tests of part 2
- Before (new tests on the library of `d292171f3`, run 51671090511): 70 of 158 fail, among them the M4 test and all 5 kind/zone tests of
  `LinqDateKind_Tests`. After: none.
- The `Answered` test of H1 failed as Native AOT in its first form (run 51675317265), because of the test, not of the library: on .NET 8 it read
  whole rows back, whose dictionaries reflection cannot build there, and it compiled a predicate that searches an array
  through a span. `2a703b7d5` reads the ids only and writes out the counts of the array searches. No entry in
  `known-aot-differences.tsv`, no test excluded.
- Native AOT shard 2/2 on `2a703b7d5` (run 51691669775): net8.0 and net10.0 pass; shard 1/2, feature parity and `LiteDB.AotTests`
  passed on `ef1d413b0` (run 51675317265); only the test file changed after that. All Linq tests on `2a703b7d5` under the JIT:
  336 passed, 0 failed, on net8.0 and on net10.0.
- Guards on `2a703b7d5` with `--base 15992ab07`: coverage regression, fault points, reachability, contracts and C# size all exit 0.
- Complete suites on `ef1d413b0` (run 51675306769, job `executed`):
  - `RESULT net8.0 ubuntu-latest: 9571 cases of 3946 methods, 9547 passed, 0 failed, 24 skipped`
  - `RESULT net10.0 ubuntu-latest: 9572 cases of 3947 methods, 9547 passed, 1 failed, 24 skipped` (below)
  - `RESULT net481 windows-latest: 7333 cases of 2946 methods, 7324 passed, 0 failed, 9 skipped`
  - `RESULT net462 windows-latest: 7333 cases of 2946 methods, 7324 passed, 0 failed, 9 skipped`
- Mapper, 5.0.21 and storage groups on Windows (`ef1d413b0`, run 51675312765): net8.0 and net10.0 each 421 passed, 0 failed. This includes the
  time-zone tests.
- `LinqUnsupported_Tests` as changed in `2a703b7d5` on .NET Framework (run 51705280850): net462 and net481 each 84 passed, 0 failed.

## The one failure: `Issue3208Model_Tests.Disposals_end_only_their_own_calls(shared: True)`, not from this branch
- "Another connection (Shared facade) owns the writable transaction on this thread", from `FindById`, taken for a call on a disposed database.
- Loop of the two `shared: True` cases on net10.0 (run 51699428682): **untouched base `15992ab07` 2 of 344 rounds failed**, this branch 3 of 329.
  So it fails without this branch. The counts are too small to compare the rates. This branch changes nothing in `Client/Shared` or `Engine`, and
  the test uses no LINQ and no file storage.
- On the base the message was "Another LiteDB facade owns an explicit transaction on this thread"; both messages occurred on this branch.
- Possible cause, not checked: after an error the test waits for the `Dispose` of the other thread only for `BeginTrans` (kind 3), not for a
  transaction handle (kind 4), which may also still own the thread. If so, it is the test; if not, #3210. Medium until known, because it turns
  about 1 complete run in 100 red. Not changed here.

## Merge notes
- `fork/v6/review-fixes` (`02f67c7f6`, which has `generator`): `coverage-ledger.json` and `BsonMapper.GeneratedExecution.cs` (next point).
- `v6/review-fixes-generator` (`190ba5b80`): the dictionary loop in `BsonMapper.GeneratedExecution.cs`. Keep their
  `ContainsKey ... throw DuplicateDictionaryKey(key)` before my `document[key] = this.SerializeConstant(...)`.
- `v6/perf-sourcegen` (`5364fe718`): `coverage-ledger.json`, `GeneratedEntityMap.cs`, `LinqExpressionCache.cs`, `LinqExpressionTranslator.Bind.cs`;
  `QueryExecutor.cs` and `TransactionService.cs` conflict without this branch too.
- **No conflict, but it breaks H1:** `BsonMapper.Clone.cs` of `perf-sourcegen` copies `_customSerializer`. It must copy `_builtInSerializer`
  too (clear, then add every entry of the source). Otherwise the clone takes each built-in converter for one of the application and
  refuses no `TimeSpan`, `DateTimeOffset` or `Uri` member any more. Found by reading; not tried.

## Not verified
- macOS: no runner accepted the jobs, in two attempts ("The job was not acquired by Runner of type hosted"). The time-zone tests have not run there.
- Native AOT on Windows and macOS for part 2.
- No benchmark was run for part 2. The new checks run when a shape is translated; a cached shape has one null check per captured value more.
  Comparisons with a captured `char` are not cached and are translated for each query.
