# PR 3210 — C: public API review

## Summary

- Findings: **0 critical, 0 high, 0 medium, 0 low**.
- Reviewed detached head/top: `15992ab07bd6157ec43b91974d1ee87e13536e67`.
- Base: `d178ff7d2e99dfbca554eb30bc228c6d27f5a569`; reviewed the three-dot diff, excluding the already-reviewed dev #3207/Issue3206 work as instructed.
- Focused head run: **185 passed, 0 failed, 0 skipped**, Release/net8.0, 1m58s.
- Final application-facing matrix: **10 passed, 0 failed, 0 skipped**, Release/net8.0, 952ms.
- Installed NuGet **5.0.21** consumer comparison passed the common transaction, system-collection, read-only and caller-stream cases.
- No push, branch creation, external review action or delegation.

## Findings

None confirmed. No "already gone at the top" findings: the reviewed head is also the supplied stack top.

## Evidence

All builds/tests used `flock -o /tmp/litedb-proto/reviews/stack/build-2.lock nice -n 10 ...`. An earlier command waiting on another build lock was cancelled before it started.

1. `dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true --filter 'FullyQualifiedName~Review3210C_Tests|FullyQualifiedName~Issue3208|FullyQualifiedName~Issue3212'`
   - 185 passed, including the first four review cases. Covers the PR's forced cutoff/commit/rollback interleavings, ordinary and handle transactions, open readers, system queries, maintenance refusal, late file opens, interrupted cleanup and Windows-sharing simulation.
   - Log: [C-sol-existing.log](/tmp/litedb-proto/reviews/stack/round-1/pr-3210/C-sol-existing.log).
2. `dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true --no-restore --filter 'FullyQualifiedName~Review3210C_Tests'`
   - Final 10/10 pass: public `LiteDatabase` Direct/Shared transaction returns and persisted results; transaction handles; two objects on one file; a surviving peer's open result; foreign-thread Dispose with a reader open; `$dump`, `$indexes`, `$transactions`, `$snapshots`, `$page_list`; read-only BeginTrans/Commit/Rollback; caller-owned stream survival/reopen; lazy-input self-disposal; ReadTransform disposing self or peer.
   - Log: [C-sol-public-final.log](/tmp/litedb-proto/reviews/stack/round-1/pr-3210/C-sol-public-final.log).
   - Initial expanded run was 9/10: my assertion incorrectly required Shared to throw when its callback disposed the connection. Shared can complete the already admitted buffered snapshot; its callback close is deferred to call exit. Traced this in `SharedEngine.Query.cs` and `docs/shared-mode-safety.md`. The corrected case requires all ten rows on successful Shared completion, or a disposal exception; Direct must fail with a disposal exception. This was a review-test expectation error, not a product finding. Initial log retained as [C-sol-public.log](/tmp/litedb-proto/reviews/stack/round-1/pr-3210/C-sol-public.log).
3. `dotnet run --project artifacts_temp/review3210c-legacy/legacy.csproj -c Release`
   - Separate net8.0 consumer references `~/.nuget/packages/litedb/5.0.21/lib/netstandard2.0/LiteDB.dll`. Both Direct and Shared passed BeginTrans/Commit/Rollback with independent expected counts, all five system collections, and read-only transactions; caller stream ownership/reopen passed.
   - Log: [C-sol-legacy.log](/tmp/litedb-proto/reviews/stack/round-1/pr-3210/C-sol-legacy.log).
   - This is a behavioral comparison of the common APIs, not a complete differential suite. New transaction handles were checked only on the head.

Review-only test and consumer sources are retained in [C-sol-evidence](/tmp/litedb-proto/reviews/stack/round-1/pr-3210/C-sol-evidence/Review3210C_Tests.cs). No library code or permanent tests were changed. Temporary worktree tests and build outputs were removed after validation.

## Read and limits

Read the reviewer brief and agent rules, repository development/workflow/validation/storage/data-safety guidance, v6 decision register (especially D-38), changed production code and its surrounding public transaction/query/reader/close paths, changed tests and supporting harnesses, changed documentation, and remaining non-dev diff. Traced one-time transaction admission return, owner-specific cutoff, system queries using their entered transaction, Shared write-turn cleanup, caller-stream ownership, and the ordering of stream opens/WAL writer/sync release before last close returns.

Windows sharing: the retained data/WAL reader uses read access and shares read/write, so it admits a new writer that shares read; lack of delete sharing can delay deletion/replacement, as documented. The PR's simulation tests passed. **Native Windows sharing was not exercised on this Linux workstation.**

Did not read the PR page, other reviewers' files, anything under `/tmp/litedb-proto/phases`, or the excluded Issue3206 tests. Did not run the full suite, Windows/macOS, .NET Framework/net10.0, new cross-process crash/power-loss campaigns, allocation measurements or benchmarks. Passing bounded tests is evidence for the selected paths, not a proof of every disposal interleaving or platform behavior.
