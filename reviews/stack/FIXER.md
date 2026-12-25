# Fixer brief: valid findings of the v6 stack review

**Change of 2026-12-24, by the owner:** "Can you fix medium and high ones right away and file one issue with all low ones". So fix critical,
high and medium findings only. Low findings go into one issue, which the orchestrator files. Keep a low fix only if it is already committed or
falls out of a medium or high fix without extra code, and name it in your report so that the issue can tick it off.

The owner's words: "Fix all valid findings. Repeat until reviews dont find anything >low". Everything else here is the
orchestrator's instruction; write it that way, never as an owner decision. Do the work yourself; start no subagents.

Your task names a RESULT.md with checked findings, the numbers that are yours, and your branch. Read RESULT.md, REVIEWER.md
(severity table), AGENTS.md and `docs/v6-decisions.md` first.

## Where
- Base: `origin/v6/fix-3208-lease-once` at `15992ab07` (top of the stack; remote `origin` = litedb-org/LiteDB).
- All review fixes go into ONE new pull request on top of the stack. You deliver a branch; an integrator joins the branches.
- Push your branch only to the fork (remote `fork`, JKamsker/LiteDB) as a hand-over. No PR, no push to litedb-org, no comments,
  no issues (propose an issue in your report if one is needed).
- Several fixers work in parallel on other findings. Keep changes in shared files small and leave their findings alone.

## How
- Check each finding again before you change code. If one is wrong or cannot happen, say why and leave it.
- Fix the cause with the simplest code that works. Look for the same defect in similar places.
- Every behaviour fix has a permanent test that fails without it. The tests next to RESULT.md are a good start.
  No fixed waiting times as proof, no raised timeouts, no weakened checks.
- Compatibility bar (owner): 5.0.21 to v6 should be mostly a recompile for library users; new public API is fine. If a fix
  changes what a 5.0.21 user sees, add it to the migration guide. If the change would be more than small, stop on that
  finding, describe the choice and report it.
- No measurable cost on hot paths: no allocation and no atomic operation per page or document that was not there before.
- `origin/v6/perf-sourcegen` (#3209, performance) will be moved on top later. Look at it if you touch the mapper, the
  generator, LINQ or the readers: do not fix what it replaces in a form that it cannot take over, and note conflicts.
- Update what your change makes wrong: docs, migration guide, coverage ledger, fault points, regression proofs,
  known AOT differences. The guards in `.github/scripts` must pass.
- Commits: one per finding or per tight group, with the finding number in the message. Identity from
  `git log -1 --format='%an <%ae>' origin/v6/phase5` (never a private address). Message ends with
  `Co-Authored-By: Claude Code <noreply@anthropic.com>`.

## Rules for this machine
It is the owner's workstation: no benchmarks, no allocation harness, and **no full suites**: those run on GitHub from a throwaway branch of the
fork, see `/tmp/litedb-proto/reviews/stack/HOSTED-SUITE.md`. Locally only the test groups you need. All builds and tests through a lock:
`/tmp/litedb-proto/reviews/stack/build-lock.sh dotnet ...` (takes the first free one of five; for more than one command
`build-lock.sh bash -c '...'`; do not lock the `build-*.lock` files yourself). Never stop
processes or remove files, containers or worktrees that you did not create. Use `git -c rerere.enabled=false`.
For Windows, macOS, .NET Framework or Native AOT use a throwaway branch on the fork with only the jobs you need, and delete it
afterwards. Do not re-run a job unless an infrastructure fault is proven.

## Report
Before you report: suites on net8.0 and net10.0, guards, and a read of your own diff as a critical reviewer would do it. Eight
reviewers read it next. Keep a log at `/tmp/litedb-proto/reviews/stack/round-1/fixes/<branch>.md`: per finding the cause, the
change, the test with its result before and after, and what is not verified.
Final reply, short: branch and head, one line per finding (fixed / not valid, why / needs a decision), test results, limits.
If you end a turn while something still runs, send the orchestrator a message with `t3_thread_send`
(thread `855c2dab-3fe7-4b93-aa8e-e9ca3b566faf`) when you are really done.
