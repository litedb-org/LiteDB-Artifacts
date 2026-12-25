# v6/review-fixes-compat: #3189 M3, M5, M6, M7 and the documentation part of H3

Base `15992ab07` (`origin/v6/fix-3208-lease-once`). Branch on the fork, no PR.

"Before" = the new tests against the old product code (only the helper `HeaderJournal.IsDrainDescriptor` kept, because a test
calls it): 37 focused test cases fail, 13 of them only because of the message text (2 journal page, 5 `LegacyWalPageBound`,
6 rebuild message). "After": 161 of 161 focused cases pass (net8.0, local). Hosted results at the end.

## M3 v6 takes its own journal page in a 5.x log for damage (`f39fcda5e`, ledger `6a06eda79`)
- Cause: the drain appends a header journal (unconfirmed header copy + descriptor, page 0 with type 0) to the 5.x log. After a
  kill 5.0.21 appends behind it, so the journal is no longer the footer and `RestoreIndex` applied `IsLegacyPage` to the descriptor.
- Change: `HeaderJournal.IsDrainDescriptor` (magic, own position, page 0, type 0, unconfirmed) and `continue` in `RestoreIndex`.
  The checksum is not asked: the page is skipped whole, also torn. The strict check stays for every other page, also for the same
  page at another position or confirmed: a damaged commit must not be dropped silently.
- Real files, production DLLs (5.0.21 package, v6 before and after): 5.0.21 killed with 60,001 documents in the log, v6 killed
  1.5 and 1.6 s into the open, 5.0.21 commits one more and is killed. Before: refused ("commits a page (ID 0) ..."). After:
  60,002 documents, also on the next open. Kills before the journal (0.3 to 1.4 s) and after the log was emptied (1.7 to 2.3 s)
  worked before and after.
- Permanent tests: `InterruptedDrainLegacyTail_Tests` (released fixtures, plain and encrypted, every write of the open is a stop;
  read-only, converting and second open) and new steps of `scripts/test-index-compatibility.py` (5.0.21 package, killed
  processes, plain and encrypted, three stops; already part of the CI). Both fail before the fix.
- Rebuild was read, not changed: `FileReaderV8` takes confirmed transactions only.

Messages, all of recovery and conversion read:
| Message | Before | Now |
|---|---|---|
| page not valid, page out of range, log of another database (`WalIndexService`) | "move the log file aside to open without its uncheckpointed transactions" | nothing was changed, keep both, the log can hold commits of its own; invalid page: let 5.0.21 open and close copies |
| converted WAL beside a legacy header (`DiskService.Validation`) | "Move the log file aside" | keep both, put the matching data file back; a copy of the data file alone opens as before the conversion |
| 139 rebuild incomplete (`RebuildRecovery`) | "restore a complete database before removing this marker" | the marker names the files; the original is data **and** log, each at its live or backup name |
Unchanged because sound: journal/primary refusals ("preserve both files"), mapped rebuild, index migration, conversion blocked,
collation, vector metadata. `SharedMemoryAuthority` "remove the damaged ephemeral authority" is removed on `v6/review-fixes-shared-open`.
- Test: `RebuildRecoveryMarker_Tests.Following_the_message_keeps_the_commits_of_the_log` does what the message says in all six
  installation phases; the only document is in the log.

## M5 Query.ToSQL (`14b539bbc`)
- Cause: the vector change moved the WHERE block to the end. Change: back between INCLUDE and GROUP BY. Vector numbers are
  written with the invariant culture (a decimal comma added elements to the vector).
- Test: `QueryToSql_Tests` runs the text and compares with the query itself; all five fail before.
- Not changed, same in 5.0.21: conditions joined with AND get no parentheses, so `a OR b` in a list of conditions changes meaning in the text.

## M6 JsonReader (`136a9fdf1`)
- Cause: end-of-input check in the public reader. Change: in `Deserialize(string)` only. `Deserialize(TextReader)` does not check
  (it did in v6 so far): 5.0.21 did not, and on a connection the check would wait for data.
- Found on the way: the stricter strings threw `FormatException` where every other JSON error is `LiteException` 203; the
  expression function `JSON()` catches only that and failed the query. Now 203.
- Compared on both versions with 25 texts. 5.0.21 read and v6 refuses: anything after the value (also `;` and NUL), an unknown escape
  (`"it\'s"`, `\q`; 5.0.21 dropped both characters), `\u` without four hex digits, a lone string without its end. v6 reads and
  5.0.21 refused: integers beyond Int64. In the migration guide and the release notes.
- Test: `JsonInput_Tests`; 6 fail before.

## M7 pragma value of the wrong type (`8f83bed8d`)
- Cause: conversion only in the commit callback. Change: each `Validate` converts. First exception as in 5.0.21.
- Also refused now: `TIMEOUT`/`CHECKPOINT` = `'-5'` and `TIMEOUT` = `0.4` (5.0.21 took them; after `TIMEOUT = '-5'` every call failed). One line in the release notes.
- Test: `PragmaValues_Tests`, all 6 pragmas x 31 values plus 7 SQL statements; 10 fail before.
- Other commit callbacks (insert, drop and rename collection, index migration): one difference to a normal user error left. More
  collections in **one** transaction than the header can name (207 with 30-letter names) fail at commit with 999. **5.0.21 does
  the same**, and later calls fail in both, so not a regression and not changed. Proposal for an issue (low).

## H3 large `ulong` in raw documents, documentation only (`2b4be52cd`)
- Guide: row in the first table, corrected API row, new section with who is affected, `(double)id`, and the loop. Release notes corrected.
- The loop was run on a file written by the 5.0.21 package (5 keys): 3 missed by the exact value before, all 5 found after, a second run
  changes nothing. Permanent: `UnsignedKeyMigration_Tests` runs the same loop on documents with Double keys.
- A `ulong` key above `long.MaxValue` cannot be in a 5.0.21 file through `Insert` with an automatic sequence (OverflowException); fields can.

## Notes for the integrator
- `RebuildRecovery.EnsureAvailable`: text also moved by `v6/review-fixes-linger`; take this text there.
- `WalIndexService.cs`: small hunk in `RestoreIndex` and the four messages; `v6/review-fixes-interrupts` touches the file too.
- `docs/migration-v6.md`, `docs/release-notes.md`, `contracts.json`, `coverage-ledger.json`: additions only, several branches add to them.
- Trial merge (`git merge-tree`): no conflict with the fork branches admission, close, generator, handles, interrupts. #3209
  (`v6/perf-sourcegen`) conflicts with this base anyway; from this branch only `coverage-ledger.json` may add to it. It does not touch the
  JSON reader, the tokenizer, `Query.cs` or `EnginePragmas.cs`.

## Results on `6a06eda79`
- Hosted run 51674269069 (JKamsker/LiteDB), job `executed`:
  - `RESULT net8.0 ubuntu-latest: 9484 cases of 3949 methods, 9460 passed, 0 failed, 24 skipped`, without a result: 0
  - `RESULT net10.0 ubuntu-latest: 9484 cases of 3949 methods, 9460 passed, 0 failed, 24 skipped`, without a result: 0
  - `RESULT net481 windows-latest: 95 cases of 46 methods, 95 passed, 0 failed, 0 skipped` (the ten classes this branch touches)
- `scripts/test-index-compatibility.py` passes locally (before the fix it stops at the first interrupted database).
- Guards: contracts, fault points, reachability, coverage regression, C# sizes, 240 unit tests of `.github/scripts`: pass.

## Not verified
Native AOT, macOS, the complete .NET Framework suite, net8.0/net10.0 on Windows. Power loss (only killed processes, and one torn journal
modelled in a test).

## H3: a lookup that also tries the rounded Double (decided 2026-12-25 by the owner: not built, D-42)
- Where: at the equality seek on `_id` (`IndexService.Find` behind `FindById`, `Update`, `Upsert`, `Delete`). Only when the key is an
  Int64 with an absolute value above 2^53, the exact seek missed, and `(double)key` is not equal to the key: seek once more with
  `(double)key` and accept only a node whose key is a Double.
- Cost: one comparison per miss; one more index seek only for a miss with such a key. That includes every `Upsert` of a new document
  with a large ID, for ever, unless the file remembers that it has no such keys.
- What can go wrong:
  - Two IDs that round to the same Double (steps of 128 around 10^18): the lookup of B returns the document of A. For `Update`, `Upsert`
    and `Delete` that overwrites or deletes the wrong document. 5.0.21 had this fault as well; v6 would bring it back.
  - `Update`/`Upsert` have to choose: keep the Double key (the returned document has another `_id` than the one asked for) or
    replace it by the exact key (an update that moves a document, and references with the old key break).
  - It covers `_id` only. Ranges, `Count`, `Query.EQ` on other fields, LINQ, joins by `$ref` and unique indexes stay exact, so
    the same ID is found on one path and not on another.
- Middle way: only `FindById` falls back, writes stay exact. Then `Upsert` still inserts the second document.
- Recommendation: no fallback; the documented `(double)id` and the loop leave the choice to the application, which knows the IDs.
