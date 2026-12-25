# Build brief: allocation and source-generation PR (all slices)

## Goal
The owner asked for: "Build a new pr on top of the AOT thingie which is all about performance optimization around reducing allocation and using source generation to its fullest extent."

The measured plan is `/tmp/litedb-proto/phases/perf-alloc-design.md`. Read all of it before you start. Your task message says which slice you own.

## How the work fits together
- **PR branch:** `v6/perf-sourcegen` on `origin` (litedb-org/LiteDB), at `ed0799232`. It sits on `v6/phase6-aot` = `508928a7a` (litedb-org/LiteDB#3184).
- **Your branch:** `v6/wip-perf-s<N>`, cut from `v6/perf-sourcegen`. Push only that branch. An integrator merges the slices into the PR branch later, in the order 1, 2, 3, 4, 5, 6, 7, 8, 9.
- **One PR, one commit per slice.** This is the orchestrator's choice, based on the owner asking for "a new pr". Squash your work into one commit before you hand it over. You may force-push your own `v6/wip-perf-s<N>` branch, nothing else.
- **Stay in your slice's files.** Other agents are working on the other slices right now. If you need a change in a file the plan gives to another slice, make it as small as possible and say so in your log.
- **Prototypes are throwaway.** They are on `fork` (JKamsker/LiteDB) as `v6/wip-perf-proto-*`. Use them to see what worked, then write proper code: the plan lists their known gaps, and nobody has reviewed them.

## Quality bar
- **Behaviour is unchanged** apart from allocation: same results, ordering, exceptions, stored bytes, recovery and durability. No corruption, bounds or checkpoint check is dropped or weakened.
- **Moving from 5.0.21 to v6 must stay mostly just a recompile.** Owner decision, 2026-12-22, verbatim: "New public api is fine as long as 5.0.21 => v6 is mostly just recompilation (small mechanical stuff is maybe acceptable)". Clarified the same day: "I meant it from the lib user perspective. The library user shouldnt need to change his code in any major way for v6". So the measure is ordinary application code that uses LiteDB, not code that replaces its internals:
  - New public API is approved in general. Keep it small, and still list every new public member in your log.
  - Code written for 5.0.21 must keep compiling and behaving the same. Watch for additions that break it anyway: a new member on a public interface that users implement or mock, a new overload that makes an existing call ambiguous, a new extension method that wins over a user's own, a changed optional parameter.
  - If you think a small mechanical source change is unavoidable, do not just make it. Report it with the exact edit a user would need.
- **Lifetimes:** nothing that points into a page or a rented buffer may survive a `yield`, a safepoint or the release of its page. Rented buffers have one owner and are returned on failure paths too.
- **All target frameworks** build, and there are no trim or AOT warnings.
- **Tests:**
  - An allocated-byte test per saving you claim. It must fail on the parent commit. Leave headroom so that it does not flake, and force a blocking gen0 GC just before reading the counter (see litedb-org/LiteDB#3159).
  - A differential test that compares the new path with an independent oracle, for every type and edge case your slice touches, not only the common ones.
  - Existing assertions stay as they are. If one checks an implementation detail that your slice changes on purpose, change only that assertion, explain why, and add the coverage-ledger entry.
- **Repository guards:** follow `AGENTS.md`. The file-size limit is 500 lines, so put new code in new partial files. Run the coverage, fault-point, contract, reachability and size checks under `.github/scripts` against your parent commit.
- **Simple beats clever.** If a saving needs code that is hard to prove correct, take the simpler version and report what you left out.

## Proof before you hand over
1. Release build of the solution with 0 errors and no new warnings.
2. Local focused tests for your area on net8.0 and net10.0. Run them with a filter; do not run the whole suite locally.
3. Hosted CI on your branch by `workflow_dispatch`, green. If a job fails, find the cause. Re-run a job only for a proven infrastructure fault, and record it.
4. The allocation report (`allocation-report.yml`) with your parent commit as `baseline_ref`. State the measured before and after, and any row that got worse.

## Rules
- **Never run benchmarks on this machine**, including BenchmarkDotNet and the allocation harness. It is the owner's workstation. Allocated-byte xUnit tests are ordinary tests and are fine.
- Never raise a timeout, a limit or a gate to get something passing.
- Never stop, kill or remove containers or processes you did not start.
- No PRs, no merges to `dev` or `main`, no pushes to `v6/phase*` or `v6/perf-sourcegen`, no comments on issues or PRs.
- Commit author: the stack's noreply identity (`git log -1 --format='%an <%ae>' origin/v6/phase5`), never a personal address. End commit messages with `Co-Authored-By: Claude Code <noreply@anthropic.com>`.
- In litedb-org text, write fork references as `JKamsker/LiteDB#NNN`.
- Start no subagents. Keep temporary files out of the repository.
- If you make a decision the plan leaves open, record it as yours, not as the owner's.

## Hand-over
- **Log:** `/tmp/litedb-proto/phases/perf-s<N>.md`: what changed and why it is safe, tests with their failing-before proof, run ids, before/after numbers, new public API, decisions, anything not done.
- **Final message, short:** branch head, run ids and their result, the main before/after numbers, new public API, open concerns.
