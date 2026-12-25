# Review D: PR 3210

## Summary

- Complete: no confirmed findings (critical 0, high 0, medium 0, low 0).
- Base: d178ff7d2e99dfbca554eb30bc228c6d27f5a569.
- Reviewed head and stack top: 15992ab07bd6157ec43b91974d1ee87e13536e67.
- Pristine-head targeted tests: 181 passed, 0 failed, 0 skipped.
- Two isolated product mutations each caused all four intended test cases to fail; both restored.
- No tracked changes, push, scratch branch, remote write or delegated work.

## Findings

None. No entries under “Already gone at the top”: head is the stack top.

## Evidence and test discrimination

Environment: this detached worktree, Linux, .NET SDK 10.0.400, tests running on net8.0, Release, TestingEnabled=true. All builds/tests used the shared flock with `-o` and `nice -n 10`. One initial queued invocation was cancelled before it acquired its lock and resubmitted on another shared lock. No other reviewer's processes or files were changed.

Common command prefix:

```sh
flock -o /tmp/litedb-proto/reviews/stack/build-2.lock nice -n 10 dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true --settings tests.runsettings
```

Subsequent commands additionally used `--no-restore`.

| State | Filter appended with `--filter` | Result | Log beside this report |
| --- | --- | --- | --- |
| Pristine head, initial baseline | `FullyQualifiedName~Issue3208Interrupt_Tests\|FullyQualifiedName~Issue3208LateOpen_Tests\|FullyQualifiedName~Issue3208SystemQuery_Tests` (the backslashes here mark literal filter pipes; shell argument was single quoted) | 27 passed, 0 failed, 0 skipped; 8 s | D-sol-baseline.log |
| Mutant: remove only the `using (UninterruptedLock.Enter(_sync)) { }` body of `WalCommitGroup.WaitForSync` | `FullyQualifiedName~Issue3208LateOpen_Tests.The_next_database_can_write_its_log_as_soon_as_Dispose_returned` | 4 failed, 0 passed, 0 skipped | D-sol-mutant-sync.log |
| Mutant: omit only `this.WaitForOpens()` in `StreamPool.Dispose` | `FullyQualifiedName~Issue3208LateOpen_Tests.Dispose_returns_only_when_no_call_opens_a_file_any_more` | 4 failed, 0 passed, 0 skipped | D-sol-mutant-open.log |
| Both mutations restored, pristine head | `FullyQualifiedName~Issue3208\|FullyQualifiedName~Issue3212` (same pipe notation) | 181 passed, 0 failed, 0 skipped; 1 m 45 s | D-sol-final.log |

Each mutation was applied alone. Both failed the assertion that Dispose must not return before the contested action ends (`closedFirst` was true). The sync test's simulated Windows sharing rules also exposed the next opener's sharing refusal on this Linux run. The stream-open cases cover both data/WAL pools, plain/encrypted. These tests therefore detect their named missing waits; their success does not depend solely on an eventually successful cold reopen. Neither mutation is a defect at the reviewed head.

Traced the guards for transaction registration and return, ordinary-call entry/exit, disposal of idle versus executing transactions, cursor pause/resume and cleanup, transaction-specific system collection sources, Direct maintenance ownership, Shared writer-turn admission/refusal cleanup, file-open publication and grouped-sync teardown. Read the assertions and hook positions in the new Issue3208 and Issue3212 tests, including their cold-open and unaffected-peer checks. The final targeted run also executes their short concurrent model tests. No retained assertion or registry/documentation mismatch was established.

## Scope and limits

Read `git diff d178ff7d2...15992ab07`, file by file in the supplied name ordering, and relevant surrounding implementation/callers: product code, tests, repro runner, fuzz project references, workflow, safety registries, documentation and VectorCompatibility tool. Applied the reviewer brief and repository development, workflow, validation, storage/ownership and data-safety guidance; checked the settled D-38 decision. The already-reviewed #3207 changes (Issue3206 tests, registration-int handoff and their dedicated ARM64 CI additions) were excluded from substantive review as instructed.

Did not use the PR page as source, read other reviewers' files or files under `/tmp/litedb-proto/phases`, run a full suite or benchmark, or run independent crash/power-loss campaigns. Real Windows/macOS, .NET Framework, net10.0 runtime, ARM64 without LSE and Native AOT execution were not checked locally. The ReproRunner package expectations and VectorCompatibility adjustments were read/traced, not executed. This is a focused review and the reported local evidence, not a qualification of all storage behavior or hosted CI.

Both mutations were restored and `git diff --exit-code` passed at the exact requested head. Generated bin/obj directories from this review were removed after tests.
