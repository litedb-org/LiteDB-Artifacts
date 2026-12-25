# v6/review-fixes-linq-parse: invalid text that a LINQ query parses

One commit, `b5c2eca3e`, on the joined branch at `b7ecffb21`. No conflict with `5ee0683f7`. 44 code lines added or changed in the library, without comments and braces.

## Cause
`x.At > DateTime.Parse(text)` becomes `$.At > DATETIME(@p0)`. The engine parses with the culture of the database and answers null for
invalid or null text. Null sorts below every value, so `>` matches every document, and `DeleteMany` deletes them.

## Change
- Engine function `PARSED(value, text, function)`: gives the value, or throws `LiteException` (`INVALID_FORMAT`) when it is null, for example
  `DATETIME cannot convert "nonsense" in this query (culture of the database: 'en-US').` It is visible in SQL, like `LIFTED_COMPARE`.
- The translator puts it around a parser whose text does not read the document: `Parse` of `DateTime`, `Guid`, `int`, `long`, `double`, `decimal`;
  `new Guid(text)`, `new ObjectId(text)`; `Convert.ToInt32/ToInt64/ToDouble/ToDecimal/ToDateTime/ToBoolean`, `Convert.FromBase64String`.
- Text of the document (`int.Parse(x.Text)`) is translated as before: null for that document.
- Queries without a parser get the same expression as before.

## Not a check in advance, on purpose
`text == null || x.At > DateTime.Parse(text)` is valid and common; a check before the query would refuse it. So the text is parsed where the CLR
does it: when a document reaches it. Two places had to become lazy for that:
- the choice of an index leaves out a bound with text that it cannot read, and the filter decides (`x.Kind == 1 && text != null && x.At > ...`);
- `a ?? DateTime.Parse(text)` becomes `IIF(a != null, a, ...)`, because `COALESCE` evaluates both sides.

What follows from it:
- `DeleteMany(x => x.Id == 1 || x.At > DateTime.Parse(bad))` finds the bad text only at the second document. The statement is rolled back, so nothing
  is deleted. An open explicit transaction is rolled back as a whole, as after every error in a statement.
- No error when no document reaches the text (empty collection, or an earlier condition is false for all). Nothing matches then either.
- `Convert.ToInt32(null)` and its siblings throw, where C# gives 0. `Convert.ToBoolean(null)` is false in both and stays so.

## Tests
- `LinqParsedText_Tests`, 105 cases: 20 shapes with invalid and null text, with and without an index, first and cached translation, for
  `DeleteMany`, `UpdateMany`, `Count`, `Exists`, `Select`; valid text with a German database; text of the document; guards; rollback.
  Without the fix 102 of 105 fail. Without the index part 1 fails, without the `??` part 2 fail.
- `LinqBsonExpression_Tests`: 4 expected texts changed (`INT32(@p0)` -> `PARSED(INT32(@p0),@p0,"INT32")`, the same for `GUID`).
- Matrix of 326 LINQ shapes: `DateTime.Parse(bad)` went from wrong to refused, nothing else changed (1 null, 21 wrong as in 5.0.21, 133 ok, 171 refused).
- Guards with `--base` of the joined branch and the script tests (259) pass.
- Complete suites (run 51716525402, job `executed`, after one repeated job):
  - `RESULT net8.0 ubuntu-latest: 10135 cases of 4084 methods, 10107 passed, 0 failed, 28 skipped`
  - `RESULT net10.0 ubuntu-latest: 10136 cases of 4085 methods, 10108 passed, 0 failed, 28 skipped`
  - `RESULT net481 windows-latest: 7828 cases of 3047 methods, 7819 passed, 0 failed, 9 skipped`
  - `RESULT net462 windows-latest: 7828 cases of 3047 methods, 7817 passed, 2 failed, 9 skipped`
  - The net462 job was repeated because 5 vector tests lost their fixture download (HTTP 503); they passed then. The 2 failures of the repeat are
    `Issue3208Model_Tests.Disposals_end_only_their_own_calls(shared: True)`, which passed in the first attempt. That is the test that
    `0d338f0d9` repaired in the joined branch, after the commit this branch is based on.
- Native AOT on Linux (run 51716519316): `LiteDB.AotTests` pass and all `LinqParsedText_Tests` pass on net8.0 and net10.0. The 4 shards are red because of
  the joined branch: `Issue2255_Tests` (DateTimeOffset keys), `SharedOneFileRebuildInProgress_Tests.An_open_waits_for_a_rebuild_of_this_process`,
  `SharedLingerMove_Tests.Lingering_in_another_process_the_refusal_names_the_way_out`. The integrator's run 51728025534 has the same three without this commit.

## Not verified
- macOS, and Native AOT on Windows and macOS.
- No benchmark. A query with a parser calls one more function per evaluation.
