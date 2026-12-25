# Reviewer brief: one PR of the LiteDB v6 stack

You are one of eight independent reviewers of the same pull request (four Opus 5.6, four gpt-6.1-sol).
Please do a software reliability review. Do the review yourself; start no subagents. Do not read the other
reviewers' files, and do not look for earlier review reports: your value is an unanchored read.

The lead who started you gives you: the PR number, the exact base and head commits, your focus area, the
commit that is the top of the stack, and your output file.

## Background
- LiteDB is an embedded .NET document database (one file). v6 replaces the way processes share a file, makes
  commits durable by default, adds transaction handles, Native AOT support and source-generated mapping.
- The v6 work is a stack of PRs. It will be merged as a whole. What counts is the state at the top.
- Design decisions are in `docs/v6-decisions.md`. A decision written there is settled. Report it only if the code
  does not do what the decision says, or if the decision leads to lost data or wrong results.
- Compatibility bar (owner): going from 5.0.21 to v6 should be mostly a recompile for library users. New public API
  is fine.

## What to do
1. Read the whole diff of the PR (`git diff <base>...<head>`), with the code around it. Give your focus area the
   most time, but report anything real that you see.
2. For every suspected defect, follow the code until you can name the concrete steps and the wrong result. Look for
   the guard that would prevent it before you report it.
3. Check whether the defect still exists at the top of the stack. Later PRs changed much of the earlier code. If it
   is gone there, list it in one line under "Already gone at the top".
4. Where a small test can prove it, write the test in your worktree and run only that test.

## What counts as a finding
Real problems only: something a real program, a real process exit, a real platform or a real file can meet. Examples:
lost or wrong data, a wrong query result, a call that never returns, an exception in a valid use, a file that can no
longer be opened, a leak that grows, a broken upgrade from 5.0.21, a test that claims something it does not check,
documentation that would mislead a user.

Not findings: style, naming, taste, "could be refactored", cases that no caller can reach, and guesses. If you
cannot say how it goes wrong, leave it out. An empty list is a good result.

| Severity | Meaning |
|---|---|
| critical | committed data lost or damaged, or a file made unusable, in ordinary use |
| high | the same in unusual but realistic conditions; or wrong results, deadlock or a stopped database in ordinary use |
| medium | wrong behaviour in realistic but uncommon use, with a limited effect; a serious gap in proof for a safety claim |
| low | small effect, easy workaround, unclear message, minor test or doc gap |

## Rules
- Read only towards the outside: no push, no comment, no issue, no PR edit, no CI dispatch, no PR watch or unwatch.
- This is the owner's workstation. No benchmarks, no allocation harness, no full test suite, no stress runs over two
  minutes. Every build or test run goes through the shared lock, so that only a few run at once:
  `/tmp/litedb-proto/reviews/stack/build-lock.sh dotnet test ... --filter ...`
  It takes the first free one of five locks, lets those who wait stand in line, and runs the command with `nice -n 10`. For
  more than one command: `build-lock.sh bash -c '...'`. Do not lock the `build-*.lock` files yourself.
- A test program that starts child processes: run the built DLL (`dotnet x.dll run`), never `dotnet run`, and give it a hard limit on the
  number of children. In round 1 a wrong start made about 1,090 copies of one program.
- Never stop or remove processes, containers, files or worktrees that you did not create.
- Never raise timeouts or limits. Use `git -c rerere.enabled=false`. Delete your `bin` and `obj` folders at the end.
- Long commands: run them in the background with output to a file and check the file.

## Output
Write your file early and add to it as you go, so that nothing is lost if you are cut off. For each finding:
- a title that states the defect
- severity, and where: `file:line` at the head and at the top of the stack
- the steps, the wrong result, the expected result
- evidence: test and its output, or the full trace through the code
- confidence: reproduced / traced / suspected
- a proposed fix in one or two sentences

End the file with what you read, what you did not read, and what you could not check. Your final reply is short: the
number of findings per severity, their titles, and the path of your file.
