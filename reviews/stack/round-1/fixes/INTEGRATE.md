# Notes for the integrator of the round-1 review fixes

## State of the stack
All nine v6 branches were pushed on 2026-12-24, 22:16 UTC, with dev `d88022ca3`, the macOS FAT fix and `be06bf293` merged in. New top (#3210): `af3112b2b`.
The new PR with the fixes starts there. The rule text of `779c696ec` in `storage-ownership.md` is already in. Full CI per head: run ids 51676860907 (#3131), 51676865425 (#3132),
51676869451 (#3146), 51676873238 (#3147), 51676877321 (#3174), 51676881809 (#3184), 51676886385 (#3187), 51676890474 (#3189), 51676894390 (#3210). The runs of #3131, #3132, #3146, #3147, #3174 and #3184 were cancelled, so these heads have no Full CI result.

## Joined branch `v6/review-fixes` (fork, on top of `af3112b2b`)
Pushed 2026-12-24 23:14 UTC, head `a7ce433c2`. Tests: see the report; engine and Shared groups ran on `f2949b024`, the last commits were checked with issues, query, internals, remaining. Merges: close `e587d1db5`, handles `f2949b024`, tempfile `3da9d0f61`, then `a7ce433c2` (guards, see below).
- `a7ce433c2`: ledger entries for the test that `close` renamed (its branch fails `check_coverage_regression` and `check_contracts` alone), and `LogIsVolatile` + `SharedLogIsEmpty`
  moved to `EngineSettings.Log.cs`, because `close` + `handles` made `EngineSettings.cs` 502 lines (limit 500; now 481).
- `ci` joined 2026-12-24 23:58 UTC as `e04f3d652`. One conflict, in `contracts.json` with `close`'s renamed test: the entries `ci` removed stay removed, the new test name and texts stay. Guards pass.
  From now on a test that fails under the JIT and as Native AOT fails the gate unless `known-host-failures.tsv` lists it.
- `compat` joined 2026-12-25 as `ceaec1d17`, no conflict, guards pass.
  **For `linger`:** it moves `RebuildRecovery.EnsureAvailable`. Keep the text of the joined branch there ("..., which names the files involved. Preserve all of them. ..."), not the old one that `linger` carries along; `RebuildRecoveryMarker_Tests.Following_the_message_keeps_the_commits_of_the_log` checks it.
- `generator` joined 2026-12-25 as `18797760d`, no conflict, guards pass.
  **For the later move of #3209:** the list "What #3209 must take over" in `v6-review-fixes-generator.md` still has to be worked off (ID rule, `GeneratedConversion`, `CollectionOperations`, hidden members, comparison test over nested models).
  Also (from `linq-storage`): `BsonMapper.Clone` of #3209 must copy `_builtInSerializer` as well (clear, then every entry of the source). No merge conflict shows it; without it a cloned mapper takes the built-in converters for the application's and loses part of the fix of #3189 H1.
- `1cb5b9044`: fix of a defect from `close`, found by the hosted Native AOT run. .NET 8 Native AOT sends the `throw;` of an earlier catch into a later catch of the same `try` that contains a `lock` or `try`, so
  `WalCommitGroup.EnsureDurable` reported an IOException for a commit that a Dispose overtook. Now an exception filter. **Do not write that shape in new code**; no other place in LiteDB has it at `1cb5b9044`. It is dotnet/runtime#101772, fixed in .NET 9 by dotnet/runtime#104531 and not in 8.0. **The rule is wider than `throw;`** (tested 2026-12-25): every exception that leaves the earlier catch goes astray (`throw e`, `throw new`, an exception from a call in it), if a later catch up to the matching one contains a `lock`, `try`, `using` or `foreach`. No place in LiteDB has the wider shape at `f36258eaf`. For `interrupts`: keep the filter if it touches this method.
- `admission` joined 2026-12-25 as `02f67c7f6`. Two text conflicts with `ci`: `contracts.json` (entries of `ci`, plus the one new entry) and `docs/AOT.md` (text of `ci`, with the three phrases about the path fence of `admission`).
  Its new workflow step sits in the existing job `storage-matrix`, which `ci-evidence.json` and `needs` already list. `CreateFileFenced` is gone; use `Create`. For `interrupts`: `DirectProcessHost.Attach` is reordered.
- `linq-storage` joined 2026-12-25 as `65e928ddb`. Conflicts: ledger (both entries) and the dictionary loop in `BsonMapper.GeneratedExecution.cs` (duplicate check of `generator`, then `SerializeConstant` of `linq-storage`).
  Known and not from this branch: `Issue3208Model_Tests.Disposals_end_only_their_own_calls(shared: True)` fails in about 1 of 100 complete runs, also on the base; it belongs to the author of #3210. A job that it turns red stays red.
- `linger` joined 2026-12-25 as `b7ecffb21`. Conflicts: ledger (both entries) and `NativeAdmission.PathFence.cs`: the class `PathFence` of `admission` stays, with the new parameter `wait` of `linger`; `EnterPathOfRebuild` creates a `PathFence`.
- `interrupts` joined 2026-12-25 as `6cc203a49`. 12 files with conflicts, resolved as its log says. By hand, without a conflict: `HandleReaders.cs` (3 locks), `TransactionHandleNestedCalls_Tests` (an interrupted `Checkpoint()` returns), and from `linger` `LastWritableToLeave`, `DetachFacade` and the two locks of `FileStreamFactory.ReadLocks.cs`. The `lock`s that stay in files of the joined branches: `PathGate.Enter`, `TransactionGate.TryEnter*Lock`, the waits for another host. A commit's automatic checkpoint goes through `LockService.TryEnterExclusive`, which answers "not now" to an interrupt (D-38(c)). The scan for the .NET 8 Native AOT shape finds nothing. A later branch with a new `lock` on a release path needs `UninterruptedLock`.
- `shared-open` (`f70c13906`) joined 2026-12-25 as `e787fd4d6`: six conflicts, both sides kept (the entry of a native admission has `ReadOnly` and `ProtectedReads`; D-41 stands after D-39). Its new locks and waits read again: none needs `UninterruptedLock`.
- `model-test` (`0d338f0d9`) joined 2026-12-25 as `5ee0683f7`, no conflict.
- `linq-parse` (`b5c2eca3e`) joined 2026-12-25 as `2972f0728`, no conflict. On top `d0495d379`: Native AOT findings of run 51728025534 (typed dictionary keys on .NET 8, message of a refused open after a move, two tests).
- `ci-fixtures` (`6864c93d4`, #3228 plus the jobs that exist only on v6) joined 2026-12-25 as `45057b748`, no conflict; the 263 script tests and the guards pass. Its v6 jobs have not run hosted yet. The later merge of dev brings the same content again.
- On top, 2026-12-25: `f36258eaf` (docs: D-42, owner: large `ulong` IDs get a documented migration step, no fallback lookup; D-40 stays reserved for `storage`) and `534ad997e` (comment only: the .NET issue behind the filter in `EnsureDurable`).
- **For `shared-open`** (from its author, 2026-12-25, head `380d6b102`; joined since, see above; the read-only reader stays by the orchestrator's choice). `git merge-tree` with `6cc203a49`, not built: conflicts in `NativeAdmission.Storage.cs` and `NativeAdmission.cs` (keep both: the `new Entry { ... }` line needs `ProtectedReads` and `ReadOnly`), `contracts.json`, `coverage-ledger.json`, `migration-v6.md` (one place in the table; the two JSON files were not read). Not marked: an idle writer tenure ends after 100 ms, so a test that writes, waits and then expects the tenure needs `PinIdleLimit = SharedOneFilePublicationFixture.LongIdle`: check the new tests of `linger`. `SharedRangeLocks.ShareDms` is a test helper now (`SharedDmsWait.cs`), `SharedMutexPin.AcquireTenure` has `idleLimit`. Its author read its new locks against D-39: none needs `UninterruptedLock`.
  The text of `EnsureAvailable` is the one of `compat`.
- For the next branches: resolutions for `interrupts` are in its log; it was tried on the same order (handles, close).

## Open points for the final run of the joined branch
- **macOS net8.0 has to be in it.** Two updated cases of `SharedOneFileRekey_Tests` and the new `SharedLingerDrainGuards_Tests` (`linger`), and the time-zone tests `LinqDateKind_Tests` (`linq-storage`), have never run on macOS.
- Not run by the author of `linger`: Native AOT, FAT/exFAT, net462.
- `interrupts` is final (`b28eb527e`): complete hosted suites on net481, net8.0 and net10.0 (Linux, Windows) passed. Not verified there: net10.0 on macOS, net462, Native AOT.
- **Speed, hosted runners only, joined branch against `af3112b2b`:** `WalFileStream` on Windows (`interrupts`), the 100 ms idle tenure (`shared-open`), `GeneratedConversion.Read` (`generator`), `UninterruptedLock` on hot paths. Report before the PR is called ready.

## Branches (all based on `15992ab07`, the old head of #3210)
| Branch | Content | State |
|---|---|---|
| `v6/fix-3208-aot-interrupt-list` (fork), `be06bf293` | goes into #3210 itself: Windows AOT list, tests | **in #3210** |
| `v6/phase7-storage-fix` (fork), `5a2287dd4` | macOS FAT/exFAT, goes into `v6/phase7-storage` (#3187) | **in #3187**, proven on macOS 15 and 26 |
| `v6/review-fixes-close` (fork), `779c696ec` on top of `be06bf293` | #3210 findings 1, 2 (`4a5bccfd9`), 10 (`af5c64afe`), rule on the snapshot lock (`779c696ec`) | **joined** (`e587d1db5`) |
| `v6/review-fixes-compat` (fork), `6a06eda79` | #3189 M3, M5 to M7, docs of H3 (owner decision 2026-12-25: documented migration step, no fallback lookup) | **joined** (`ceaec1d17`) |
| `v6/review-fixes-tempfile` (fork), `274923d7f` | test helper leaves files behind | **joined** (`3da9d0f61`) |
| `v6/review-fixes-interrupts` (fork), `b28eb527e` | #3210 findings 3 to 9, #3218 | **joined** (`6cc203a49`); complete hosted suites of the author still running |
| `v6/review-fixes-generator` (fork), `190ba5b80` | #3184 H1, M1 to M6, M10; list for #3209 in its log | **joined** (`18797760d`) |
| `v6/review-fixes-linq-storage` (fork), `2a703b7d5` | #3184 H2, H3, M7 to M9; #3189 H1, H2, M4 | **joined** (`65e928ddb`) |
| `v6/review-fixes-linq-parse` (fork), `b5c2eca3e` | follow-up: invalid text in `DateTime.Parse(text)` and other parsers throws instead of matching everything | **joined** (`2972f0728`) |
| `v6/review-fixes-model-test` (fork), `0d338f0d9` | `Issue3208Model_Tests` failed about once in 100 full runs: defect of the test, not of the product | **joined** (`5ee0683f7`) |
| `v6/review-fixes-ci` (fork), `40fe89e5c` | #3184 M11, M12, L11, L13 to L15, L17; #3147 L8 | **joined** (`e04f3d652`) |
| `v6/fix-ci-fixtures` (fork), `6864c93d4` | #3228 (dev) for v6: fixtures through git, no raw.githubusercontent.com | **joined** (`45057b748`) |
| `v6/review-fixes-admission` (fork), `093a53f7b` | #3131 H1, H2, M1 | **joined** (`02f67c7f6`) |
| `v6/review-fixes-handles` (fork), `eb4ce0ddd` | #3147 H1, M1 to M5, L5 texts; decision O-05 | **joined** (`f2949b024`) |
| `v6/review-fixes-linger` (fork), `f3c4cca82` | #3174 M1 to M6 and the open rebuild point, #3132 8 to 10 | **joined** (`b7ecffb21`) |
| `v6/review-fixes-shared-open` (fork), `f70c13906` | #3146 1 to 7, #3132 2, 5, 7 | **joined** (`e787fd4d6`) |
| `v6/review-fixes-storage` (based on the joined branch, not on `15992ab07`) | #3187 H1, M1 to M7, K2; M5 and M6 only after `admission` and `interrupts` are joined | in work |

## Conflicts between the fix branches
Read the "Merge notes" in the log of each branch (`<branch with - for />.md` in this folder).
- `handles` and `close`: `WalIndexService.Checkpoint.cs` (both add a parameter to `TryCheckpointCore`; keep both, and the call through `TryEnterExclusive(readerWait, ...)`), end of the interrupt block of `known-aot-differences.tsv` (keep both lines).
- `handles` and `interrupts`: both change `TransactionGate` and `LockService`; unchecked, because `interrupts` had no commits yet. An interrupted wait that reaches the caller of a commit whose data is already saved belongs to `interrupts` (D-38(c)); check after the merge that the automatic checkpoint inside a commit no longer lets it through.
- `handles` and later `perf-sourcegen`: `LiteTransaction.Query`, `TransactionGate.Wait`; resolutions in the handles log.

## Lows solved on the way (tick off in #3226 when merged)
- #3147 L5 (handles branch).
- #3184 L11, L13, L14, L15, L17 and #3147 L8 (ci branch). Not solved: #3184 L8, L9, L10. L11: the steps "Require the tested commit", packing and publishing of the release workflow never ran.

## #3226
Complete on 2026-12-25 with the lows of all nine PRs and the contract gaps (74 entries). Still to add when the authors are done, from their logs, all proposed as low:
- `generator`: about nine mapping differences; `linq-storage`: two; `compat`: one (too many new collections in one transaction); `linger`: one (a refused auto-rebuild is not retried on the same connection).

## Merge of dev into #3210, from its author (not tried by them)
- `TransactionService.CopySnapshots`: keep the version with `lock (_snapshots)`; dev's version with `UnsynchronizedCopy` must not replace it.
- `docs/rules/storage-ownership.md`: the corrected bullet in `779c696ec` starts with the same words as dev's and replaces it. Keep that one, drop dev's.
- `SysSnapshots.cs`: keep dev's `Math.Max(0, snapshot.LocalPages.Count)`; the count can be -1 for a moment in v6 too.
- Modified pages: #3210 has `Snapshot.EstimateModifiedPages`, dev has `CountModifiedPages` with `UnsynchronizedCopy`. Keep dev's and remove the other. dev's `Issue3202_Tests` uses `UnsynchronizedCopy`.

## Tests on the joined branch, 2026-12-25 (integrator)
- `6cc203a49` (interrupts): 30 groups, net10.0 7,555 / net8.0 7,554 passed, 0 failed.
- `5ee0683f7` (shared-open, model test): 30 groups, net10.0 7,609 / net8.0 7,608 passed, 0 failed; index compatibility script passes.
- `d0495d379` (linq-parse, AOT fixes): 8 groups, net10.0 5,301 / net8.0 5,300 passed, 0 failed; 280 AotTests pass.
- `45057b748` (ci-fixtures): 263 script tests and guards pass; pushed to the fork. Hosted Native AOT run 51736162865: 12 of 14 jobs passed; Windows shard 3/3 failed on both frameworks.
- `608d92fcc`: that failure. Five `LinqDateKind_Tests` failed in the helper `LocalTimeZoneScope`, which on Windows sets a private field of `TimeZoneInfo` by reflection; trimming removed the field's metadata. Fixed in the helper, no list entry, LiteDB is not involved.
- `b940be5c3`: hidden behind the retry of the AOT script. On Windows AOT `InterruptStress_Tests` (from `interrupts`) fails as listed, but its eight threads went on writing, and 4 to 12 group-commit tests after it failed and passed on the retry. The test now stops its threads.
- `953c71453`: 117 entries removed from `known-aot-differences.tsv` (116 pass on Windows, Linux and Alpine, net8.0 and net10.0; one test no longer exists), 113 left. **For `storage`: take this file from here on a conflict, and add only its own new entries.**
- Hosted check of the Windows shards on `953c71453`: run 51749636435, all six jobs passed, no test needed the retry.

## CI runs of 2026-12-25 on the stack heads
Full CI exists only for #3210, #3187 and #3189. The run of #3147 below is the normal `CI` workflow.
- #3210 (51676894390, `af3112b2b`): passed.
- #3187 (51676886385, `bb3e305e0`): Windows x86 .NET 8 failed on HTTP 503 from raw.githubusercontent.com (`HnswMutation20000_6b2ecd3af.zip`); "Safety evidence" only follows from it. Covered by `45057b748` (#3228). Job restarted.
- #3189 (51676890474, `919caaabe`): Windows x86 .NET 10, `Issue3197_Limits_Tests.IN_query_reads_a_fixed_number_of_entries_per_value`. The test left the outcome to the random levels of the index entries. Not #3224: it measures allocated bytes, not time. Fixed by `f96e2399f`. The same test is in dev (`be8d737e8`), which needs this commit too.
- No green AOT job of the three runs has a test that passed only on the retry. macOS and Linux ARM64 have the same list entries that do not fail as Linux x64, so the shorter list of `953c71453` should hold there.
- 2026-12-25: `f96e2399f` also went to dev as draft PR litedb-org/LiteDB#3229 (branch `fix/issue3197-limits-test`, head `5eab1d60e`). The file is textually the same as here, so the update from dev does not conflict in it.
- 2026-12-25, Full CI: #3187 (`bb3e305e0`, run 51676886385) passed on attempt 2. #3189 (`919caaabe`, run 51676890474): only Windows x86 .NET 10 failed (the IN query test) and Safety evidence because of it; windows-2022 x64 .NET 10 passed without a retry marker. #3147 (`5f71605a3`, run 51676874264, workflow `CI`, not Full CI): windows-2022 x86 .NET 8 passed after its restart; windows-latest x64 .NET 8 (HTTP 503) restarted once.
- 2026-12-25: dev PR #3229: Linux .NET 8 failed on HTTP 503 for `HnswAsymmetric_6b2ecd3af.zip` (four attempts each, two tests); failed jobs restarted once (run 51755398850, attempt 2).
- 2026-12-25: the `CI` run of #3147 (`5f71605a3`, run 51676874264) passed on attempt 3; its Full CI (51676873238) was cancelled; dev PR #3229 passed on attempt 2.
