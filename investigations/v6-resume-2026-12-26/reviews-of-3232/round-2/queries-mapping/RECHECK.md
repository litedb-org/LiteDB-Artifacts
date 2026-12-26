# Recheck of the fixes, PR #3232 head `9b233a86e` (2026-12-25)

One reviewer (the lead of round 2), Linux x64, net10.0. Fix commits read: `8071d2b23`, `b61e4d3e8`, `b9898ebd3`.

| Finding | Result |
|---|---|
| H1, M1, M2 (null filters) | closed, first and repeated calls |
| M3 (`utc.Date` with lists) | closed for the four shapes in the report; **one shape is left, see R1** |
| M4 (`Thread.Interrupt`) | closed: 0 of 25 rounds hang, before 2 of 12. `ReadWriteLock` read: no lost wake-up found |
| M5 (Native AOT test) | commit `d8bfe58d0` not proven: needs the CI of this head, which was still queued |
| K1 (captured casts) | closed |
| L2 to L7 | closed. The getter-only override now gets `LDBSG002`. L1 and L8 have code and a test; not mutated again |
| `required`, `file` models | open, known (#3226) |

Tests run here: LINQ, mapper, `ReadWriteLock`, `QueryToSql` 571 of 571 (net10.0); `LiteDB.AotTests` 286 of 286 (net8.0).
Matrix of 3,015 comparisons with C# in two time zones (`repro/recheck-matrix.cs`): 758 differ on 5.0.21, 875 on `9fb89093f`, 134 on `9b233a86e`. Except for R1, what is left throws in 5.0.21 too.
From the "and" variant of the matrix I left out shapes that already contain both `&&` and `||`, because they run into #3198.

## New or left
**R1, medium: `new[] { utc.Date }.Any(d => d == x.At.Date)` still finds nothing outside UTC.** Rest of M3; the reviewer's text in round 2 named it, my table did not.
- Vienna, `utc` = 2024-03-12 05:00 UTC: 5.0.21 finds one document, head none. `DeleteMany(x => !new[] { utc.Date }.Any(d => d == x.At.Date))` deletes all 5 documents instead of 4 (`repro/recheck-any-delete.cs`).
- Cause: `Quantifier` receives the array already translated, before `CompareDates` runs. `Contains` on the same array is right.
- Fix: decide on calendar dates before the source of the quantifier is translated.

**R2, low: the release notes promise more than the code does.** "A captured value that cannot be computed fails the query only when a document needs it" names only calls of your own code as the exception.
A member of a null object also fails while the query is translated: `filter == null || x.I == filter.I`, and `sp == null || x.I > sp.Value.TotalHours`. Same in 5.0.21 (`repro/recheck-guards.cs`).
This is a common way to write a search form, so capturing it too (`TranslateMember`, `if (!Test(node)) return Bind(Evaluate(node), node)`) is better than correcting the text.

## Known, but heavier than its title: #3198
The stack overflow of #3198 is still on this head, on the base and on dev `da9b000a7`. 5.0.21 answers. It ends the process at the first call and cannot be caught.
A normal optional filter is enough: `x.Active && (text == null || x.Name == text || x.City == text)` with `text` set (`repro/issue-3198-shapes.cs`, 8 of 10 shapes).
Cause as I read it (not proven by a fix): `RebuildLogical` puts a delegate that calls the lazy delegate of the same text into the cache under that text; the lazy one then finds it there and both call each other.
PR #3231 (dev, waits for its merge) closes it: all 10 shapes answer like 5.0.21 on its head. v6 must not be released before it has that fix.

# Second recheck, head `fd35dc881` (2026-12-25)
One reviewer, Linux x64, net10.0. Read: `425ad0c05`, `bf330701f`.

- **R1 and R2 closed.** `repro/recheck-any-delete.cs` deletes 4 documents, `repro/recheck-guards.cs` answers with a null object. The matrix has 66 differences to C# in 3,015 comparisons, in Vienna, New York and Tokyo; all are refusals with an exception that 5.0.21 gives too.
- **Index scans in a transaction that has written (`bf330701f`): no defect found.** `repro/scan-changes-random.cs` runs random transactions: 26 query forms (one is invalid SQL and not counted), random indexes, and deletes, updates, replacements and new documents ahead of and behind the reader. It checks that each untouched document comes exactly once, in order and with its own content, that no deleted one is returned, and that all indexes agree after commit or rollback.
  - `fd35dc881`: 0 faults in 3,107 valid runs. The old head `9fb89093f`: 808 faults in 1,734. 5.0.21: 1,203 in 2,694.
  - Not covered: vector queries, dropping an index or collection, several scans open at once, Shared mode.
- Tests here: 1,890 of 1,890 (`QueryTest`, `Mapper`, `ScanChangesAhead`, #3197, #2795; net10.0).
- Open: the Native AOT test (M5) needs hosted CI, and #3198 still ends the process on this head until the fix of PR #3231 is in.

## Native AOT test (M5), head `f0060321a`, 2026-12-25 17:10 UTC

Closed on Linux x64. The hosted runs were cancelled by newer pushes, so I published `LiteDB.AotTestHost` as Native AOT
here (net8.0 and net10.0) and ran `AdmissionGate_Tests` three times each. Every run gave the same result: 9 pass, 9 fail.
All 9 failures are the refusal of Shared connections under Unix Native AOT, with the text that
`scripts/validate-aot-test-suite.sh` accepts. `Two_opens_of_one_new_file_create_one_database` passes for Direct and gives
that refusal for its two Shared cases; before the fix it failed with another error, which the gate does not accept.

Not covered: the full Native AOT gate, Linux on ARM, Alpine, macOS and Windows. Hosted CI has to show those.

## Index scans again, head `f0060321a`

`2868479b7` changed the scan code after the second recheck: round 3 found faults there that my review and random program
had not (dropping an index during a query, moving all documents ahead, copying a collection into itself). I reran
`repro/scan-changes-random.cs` on this head with two seeds: 0 faults in 8,942 valid runs. (The 359 reported errors are all
the invalid `NOT(a=9)` query of the program itself.) I did not review `2868479b7` itself.
