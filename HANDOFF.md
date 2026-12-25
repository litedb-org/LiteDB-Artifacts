# Handoff: LiteDB v6 stack, 2026-12-25

The work moves to another machine. The agents, worktrees and `/tmp` folders of the old machine are not reachable from there.
Everything needed is in this branch, on the fork `JKamsker/LiteDB`, or on `litedb-org/LiteDB`.
Check every PR head and run before relying on this text.

## Start on the new machine
1. Clone `litedb-org/LiteDB` and add the fork `JKamsker/LiteDB` as a second remote. Check `git remote -v` before pushing.
2. Copy `reviews/` and `phases/` of this branch to `/tmp/litedb-proto/`, because the briefs and scripts use these paths; or change the paths.
   `~` in the files stands for the home folder of the old machine.
3. Read this file, then `reviews/stack/round-1/fixes/INTEGRATE.md`, then `LEAD.md`, `REVIEWER.md` and `FIXER.md` in `reviews/stack/`.
4. The old agents are gone: start new ones. Each fix branch has a log in `reviews/stack/round-1/fixes/`.
   T3 thread ids in the files are only useful on the old machine.

## Goal
Get the v6 stack (GitHub stack #3133 on litedb-org/LiteDB) into a state in which the owner can merge it with confidence.
Chosen way: a review loop. Each stack PR gets 4 Opus 5.6 high and 4 gpt-6.1-sol high reviewers under one orchestrator;
medium and high findings are fixed, lows go into issue #3226; repeat until a round finds nothing above low.

## Rules from the owner (still valid)
- Nothing is merged to `dev` or `main` without the owner's explicit go for that PR. Everything has to be green and ready to merge.
- PRs of others (#3122, #3151, #3152, #3204): review and report only.
- Compatibility: 5.0.21 to v6 is mostly a recompile for the library user. New public API is fine; small mechanical edits are maybe acceptable, bring them up.
- Fix real issues only, no far-fetched ones. Defensive programming is good.
- Delegate to Opus 5.6 high (`claude-opus-5-6`), not 5.5; `gpt-6.1-sol` high for reviews. Reviews with astra only when asked.
- PRs only on litedb-org, dependent ones as GitHub stacked PRs. Throwaway and hand-over branches go to the fork.
- Speed comparisons with v5 use v6 without durable commits; the cost of durable commits is reported separately.
- A short question ("X?") asks for an explanation; it is not a go. No repeated status messages.

## Working rules of the orchestrator
- Commits use the GitHub noreply identity that the stack's commits already have (pushes with a private address are rejected) and end with
  `Co-Authored-By: Claude Code <noreply@anthropic.com>`. PR bodies need the section `## Safety / regression evidence` with every contract touched.
- No benchmarks and no full test suites on a workstation; use hosted runs (`reviews/stack/HOSTED-SUITE.md`).
- Never raise test timeouts or limits. Re-run a CI job only for a proven infrastructure fault.
- Agents never stop, delete or change what they did not create.
- Do not push all nine stack branches at once: that queued about 1,150 jobs. Full CI runs once per PR, on the final heads (`workflow_dispatch`).
- Read a dispatched Full CI job by job before calling a PR green, and look for tests that passed only on a retry.

## 1. Waiting for the owner's merge go (all into `dev`)
| PR | Content | State |
|---|---|---|
| #3225 | frequent counters without 64-bit atomics (fixes #3224) | head `02c4167ed`, 33 checks passed, 7 skipped, none failed, reviewed |
| #3229 | the `IN` query memory test measures five indexes (test only) | head `5eab1d60e`, 20 checks passed, 5 skipped, none failed, CodeRabbit without findings |
| #3228 | CI fetches pinned fixtures with one git checkout (ends the HTTP 503 failures) | head `7bae74457`, PR checks: see the PR; Full CI passed on `0c00021aa` (run 51753843935); later commits change only rules, tests and descriptions |

After these merges: update all v6 branches from `dev` once, then Full CI on every final head.

## 2. The stack (all drafts, no merge go)
Heads: #3131 `6db558e2b`, #3132 `77713876f`, #3146 `d1492819f`, #3147 `5f71605a3`, #3174 `39a63f931`, #3184 `b4bd009b5`,
#3187 `bb3e305e0`, #3189 `919caaabe`, #3210 `af3112b2b` (top). #3209 (`9e938ed3d`) moves on top later and gets the same review.

Full CI on these heads: only #3187 and #3210 passed. #3189 has one failed test job, the test that #3229 fixes (Safety evidence failed with it).
The Full CI of #3131, #3132, #3146, #3147, #3174 and #3184 was cancelled to free the queue: `phases/v6-ci-cancelled-2026-12-24.md`.
The run 51676874264 of #3147 that passed is the normal `CI` workflow, not Full CI.

## 3. Review round 1
Finished for all nine PRs: 0 critical, 19 high, 56 medium, 77 low. Results: `reviews/stack/round-1/pr-<n>/RESULT.md`.

Fixes are joined on `v6/review-fixes` (fork, on top of #3210), head `f96e2399f`. Tests so far: 30 groups on net8.0 and net10.0 at
`5ee0683f7`, 0 failed; hosted Native AOT passed (Windows shards on `953c71453`, the rest on `45057b748`).

Only `v6/review-fixes-storage` (#3187 H1, M1 to M7, K2) is not joined yet: fork, head `461a2e184`. Its log is
`reviews/stack/round-1/fixes/v6-review-fixes-storage.md`.
- **Open macOS job:** run https://github.com/JKamsker/LiteDB/actions/runs/51752603733. net8.0 part 1 and net10.0 parts 1 and 2 passed; net8.0 part 2 and
  the closing job `executed` were still queued. If GitHub cancels the job again for lack of a runner:
  `gh run rerun 51752603733 -R JKamsker/LiteDB --failed`. Delete the branch `tmp/hosted-review-fixes-storage` on the fork afterwards.
- **Trial merge** with `f96e2399f` is solved: fork branch `v6/wip-storage-join` (commit `368bb8f9a`), and the resolved files in
  `reviews/stack/round-1/fixes/v6-review-fixes-storage-merge/`. Six conflicts; `SharedEngine.cs` would have 501 lines (limit 500), the saved
  version is one line shorter. It builds on net8.0, guards and affected tests pass; no complete suite has run on it.
- **Not verified yet:** a complete suite on that merge, complete Linux and Windows suites on `461a2e184` itself (they passed on earlier commits),
  Native AOT, writing on real macOS FAT/exFAT volumes and the Windows network share (both only in the normal CI).

## 4. Next steps, in this order
1. Read the last macOS job of the storage branch, join the branch into `v6/review-fixes` (start from `v6/wip-storage-join`); complete hosted
   suites, guards, hosted Native AOT.
2. Final run of the joined branch. Must include macOS net8.0 (`SharedOneFileRekey_Tests`, `SharedLingerDrainGuards_Tests`,
   `LinqDateKind_Tests` never ran there), net462, FAT/exFAT. Hosted speed comparison against `af3112b2b`: `WalFileStream` on Windows,
   100 ms idle tenure, `GeneratedConversion.Read`, `UninterruptedLock` on hot paths.
3. Open ONE draft PR for `v6/review-fixes` on litedb-org on top of #3210, add it to the stack, Full CI.
4. Review round 2: the PRs that had findings above low, plus the fix PR. Repeat until nothing is above low.
5. #3226: add about 13 more lows (generator 9, linq-storage 2, compat 1, linger 1; from the logs), tick off what got merged.
6. #3209 on top of the finished stack (take-over list in `INTEGRATE.md` and `v6-review-fixes-generator.md`), review, Full CI,
   hosted speed and allocation reports.
7. Before 6.0.0: a dry run of the release workflow; "Require the tested commit", packing and publishing never ran.

## 5. Open questions for the owner
- Merge go for #3225, #3229 and #3228.
- #3188: maintainer review of the stack, or a waiver. Hard requirement (D-11).
- NuGet uploads fail with 403; the key has to be renewed. Newest published version: `6.0.0-prerelease.355`.
- Small API points: R2 decimal vs double (recommended: yes), R9 inherited `<Type>Id` opt-in (recommended: yes), drop `[Obsolete]` on
  `BeginTrans`/`Commit`/`Rollback` for 6.0 (recommended).

## 6. Decisions made in this phase
- D-42 (owner): `ulong` IDs above 2^53 get a documented migration step, no fallback lookup.
- D-41 (orchestrator): a reader with a read-only account owns the database mutex per read, as in 5.0.21. D-40 is reserved for the storage branch.
- Orchestrator: invalid text in LINQ parsers throws `LiteException` instead of matching everything; releasing revisions from before #3228
  with the new workflow is not supported.
- .NET 8 Native AOT exception defect: dotnet/runtime#101772, fixed by dotnet/runtime#104531 in .NET 9. No duplicate report; both numbers are in the code comment.

Full register: `docs/v6-decisions.md` on `v6/review-fixes` (fork); the version on the stack branches is older.
