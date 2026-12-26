# Review round 3 of PR #3232: shared mode and concurrency

Head `fd35dc881`, Linux x64, .NET 10. Four Opus 5.6 reviewers; the lead reproduced every finding below unless it says otherwise. No gpt-6.1-sol reviewers were available.

**Verdict: 0 high, 8 medium, 6 low. Not clean yet by the rule "nothing above low".**

## Round 2 findings
All tests, programs and scripts of round 2 ran again at this head: 61 of 61 selected tests pass, and H1 to H5, M1 to M6, L3, L4 and L6 behave as expected.
- `rights.sh` in full and `Starve.cs` under load, which the fixer had not repeated, pass: 8 readers and a busy peer give a longest write of 228 ms without errors (before: a lock timeout after 10 s).
- L1 still refuses for the linger time, now with a message that explains it. L2 still waits (23.7 s with TIMEOUT 3 s) and is documented. L5 was checked by a reviewer.
- With the fixes switched off, the shipped tests fail for H1, H2, H3, M3 (locks), M5, M6, L4, L5 and L6 (reviewers). The gaps are L4 and L5 below.
- `Stress.cs` of round 2 can print a false "stale read" when `B_ABANDON` and `B_INT` are both set. `programs/Stress.cs` is corrected.

## Medium
| | Finding | Where | Age |
|---|---|---|---|
| M1 | An account that rebuilt the database once keeps a personal right to it after it has left the group | `Client/Shared/DatabaseFileRights.Names.cs:60` | new with the round 2 fix |
| M2 | Two accounts that open a database for the first time at the same moment can refuse each other | `Client/Shared/DatabaseFileRights.cs:47-66` | from this PR |
| M3 | Files of two-file Shared keep the umask; after a killed process other accounts cannot use default Shared | `Client/Shared/SharedCoordinationFile.cs:31` | older |
| M4 | `DropIndex` during an `IN` query over a unique index stops the engine | `Engine/Query/IndexQuery/IndexIn.cs:46` | older, 5.0.21 too |
| M5 | A loop that moves all documents ahead in the scanned index stops the engine with a false "Detected loop" | `Engine/Services/IndexService.cs:383`, `IndexNotEquals.cs:28` | older, 5.0.21 too |
| M6 | `rows.Insert(rows.FindAll().Select(copy))` never ends | `Engine/Services/IndexService.cs` (`FindAll`) | v6; 5.0.21 stops its engine instead |
| M7 | Direct: `Dispose` beside a waiting `Rebuild` takes the whole TIMEOUT | `Engine/LiteEngine.cs` (`Dispose(bool)`), `Client/Direct/DirectProcessHost.cs` (`Release`) | older |
| M8 | `EnsureIndex(expression)` throws `NullReferenceException` while another thread drops any collection | `Engine/SystemCollections/SysIndexes.cs:17`, same pattern in `SysPageList.cs:53` (read only) | older in v6; a regression against 5.0.21 |

- **M1.** `member.sh`: B rebuilds, owner A rebuilds, B leaves the group. The list of `t.db` still has `u:B:rw`; B reads and may write. An account that never rebuilt is refused. B must be able to enter the directory (2775). Proposed: when a named former owner takes the file back, give the other one its former entry or none.
- **M2.** `race.sh`: 250 new databases, starts aligned; 38 and 22 opens refused with advice to `chmod`; every retry worked. The new file is 0600 until its rights are set. Proposed: set the rights under a temporary name, then link it to the final one, or retry briefly.
- **M3.** `s7.sh`: 0660 database, A uses `shared one file=false` and is killed. B's default Shared open is denied at `-shared-state`. After B used two-file mode as well, both accounts are refused until somebody deletes the files. The reviewer said low; raised, because nobody can open in the default mode and the file stays. Proposed: `DatabaseFileRights.Copy` before the rename.
- **M4, M5.** `ReviewC3_Cases_Tests` (`A_...`, `B_...`), `programs/scan-cases.cs`. Leftovers of round 2 H4. M5: 100 documents pass, 200 and 400 fail. The transaction is lost and every later call fails.
- **M6.** Same program, no `BeginTrans` needed: from 50 documents it went past 100,000 until the test stopped it. Nothing was written after the stop. For handles the docs mention `ToList()`; the plain call has no such note. Proposed: do not return documents added after the query opened.
- **M7.** `ReviewD3_DisposeBehindRebuild_Tests`: with an open transaction or half-read result, `Dispose` waits until `Rebuild` gives up (60 s by default), and the transaction cannot be ended meanwhile. Contradicts D-38 (b).
- **M8.** `ReviewD3_EnsureIndexBesideDrop_Tests`; inside a handle it fails as well. The reviewer ran 5.0.21: no failure in 141,280 calls.

`trial-fixes/M4-M5-M7-M8.diff` makes the tests of these four pass. The reviewer's model test of scans (4 x 300 seeds) also passes with it. No wider suite has run with it.

## Low
- **L1.** A sorted query that needs only index keys drops documents that were updated ahead: 40 of 50, `{ rank, x }` returns 50. The release notes say only that such documents may show their change.
- **L2.** `TopKNear` returns documents deleted meanwhile, with their old content.
- **L3.** Docs: "`readonly=true` still reads" beside an old log holds only if the account may read that log. `s6.sh`.
- **L4.** No test notices when the call that applies H5 (`SharedEngine.cs:95`) is removed, and most tests of the M1 names return early when not run as root. Checked by a reviewer.
- **L5.** No test notices when `Abort` in `LiteTransaction.Enter` (M3 of round 2) is removed. Checked by a reviewer.
- **L6.** `docs/shared-one-file-ownership.md:177-182` still says that only the abandonment hint permits the five-second retry; every writer waits now. By reading.

## Checked without a finding
Model test of 33 query shapes with changes during the scan (about 430,000 rows); multi-process acknowledgement stress with kills, pauses and interrupts; Dispose, Rebuild and interrupts beside calls on memory, stream, Direct and Shared databases, some encrypted; copy, move, delete and replace during the linger interval.

## Not checked
Windows, macOS, ARM64, .NET Framework, .NET 8, Native AOT, real power loss. No full suite. The open point about a failed log sync was left out as asked.
