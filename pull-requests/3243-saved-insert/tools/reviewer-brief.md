# Brief for an independent reviewer (one of four)
Do a software reliability review of one commit range of LiteDB v6 (embedded .NET document database). Do it yourself, start no subagents.
Do not read other reviewers' files (/tmp/review-out/*), and do not look for earlier reports: your value is an unanchored read.

Your worktree and range are in the message that started you. `git diff <base>..<head>`; also `gh api` is not needed.
The change is about https://github.com/litedb-org/LiteDB/issues/2821 (remaining part): an insert whose commit is durable was reported as
failed when the automatic checkpoint after it failed (disk full, I/O error); after a reopen the document is there, a retry duplicates it.

Invariants the change must keep:
1. A commit that is durable is reported as committed. 2. A commit that is not durable (or may be lost) is never reported as committed.
3. The WAL stays complete until a checkpoint succeeded. 4. No write or sync goes through handles that failed.
5. The failure stays visible (next call or diagnostics). 6. Explicit `Checkpoint()` still throws.
7. All of it for disk full, I/O error and failed sync, for Direct, Shared (one-file mapped and legacy), encrypted, opted-out durability
(`DurableCommits=false`), explicit transactions, transaction handles, caller streams and grouped commits (WalCommitGroup), also when Dispose,
Thread.Interrupt or another thread's failure comes at the same time.

Read AGENTS.md, docs/rules/data-safety.md, storage-ownership.md, validation.md, safety-evidence.md. Settled decisions: docs/v6-decisions.md.

What counts: real problems only, which a real program, process exit, platform or file can meet; wrong claims in tests or docs; an untested safety claim.
Not findings: style, naming, taste, unreachable cases, guesses, and defects that already exist in the base and that the change does not touch
(name those in one line under "Already in the base"). For each suspicion follow the code to concrete steps and a wrong result; look for the guard
that would prevent it first. Prove it with a small test in your worktree where you can. An empty list is a good result.
Severity: critical = committed data lost in ordinary use; high = the same in unusual but realistic conditions, or wrong results, deadlock or a stopped
database in ordinary use; medium = wrong behaviour in realistic but uncommon use, or a serious gap in proof for a safety claim; low = small effect.

Rules: work only in your worktree; no push, no GitHub comment, no change elsewhere; stop or delete nothing you did not create. No full test suite.
`export PATH=/root/.dotnet:$PATH`. Every build or test goes through the lock: `/tmp/build-lock.sh dotnet build LiteDB.Tests -c Release -f net8.0 -p:TestingEnabled=true`
then `/tmp/build-lock.sh dotnet test LiteDB.Tests -c Release -f net8.0 --no-build -p:TestingEnabled=true --settings tests.runsettings --filter ...`.
A complete suite runs on the same machine, so allow for a loaded CPU.

Write findings to your output file as you go: title, severity, file:line, steps, wrong and expected result, evidence, confidence
(reproduced / traced / suspected), proposed fix in one or two sentences. End with what you read, did not read and could not check.
Your final reply: number of findings per severity, each with its title, file:line and the core of the argument, and the path of your file.
