# Review B — concurrency and lifetime

## Summary
- Review in progress for PR #3131, base d88022ca3, head 6db558e2b; stack top bce0a5431.
- Focus: commit groups, transaction monitor/service, checkpoint/readers, direct host/facade lifetime, admission and file/path locks, waiting/cancellation/disposal/leaks/progress.
- No findings recorded yet.

## Findings

No reliability findings in focus area B.

## Already gone at the top

None identified. The review considered the PR head (`6db558e2b`) and the requested stack top (`bce0a5431`) together with the later transaction/lifetime tip `67b60845d` (#3210), and no suspected issue from the phase-1 paths could be shown to remain or to have been fixed only by an unreviewed guard.

## Review evidence

- Read the complete base-to-head file diff with `git diff d88022ca3...6db558e2b`, then traced the resulting top-stack blobs at `bce0a5431` and the requested lifetime tip `67b60845d`.
- Read `docs/rules/data-safety.md`, `development.md`, `workflow.md`, `storage-ownership.md`, and `docs/v6-decisions.md` from the top stack.
- Traced `WalCommitGroup`, `DiskService.CommitGroup`, `DiskService.WalWrite`, `WalIndexService` checkpoint/version pinning, `TransactionMonitor`, `TransactionService`, `TransactionRegistry`, `TransactionGate`, `QueryExecutor`, `DirectProcessHost`, `DirectFacadeLifetime`, `NativeAdmission`, `DatabaseFileLock`, `DatabasePathLock`, and replacement/admission helpers.
- Focused checks included commit-group leader/follower failure propagation, durable-prefix reader caps, checkpoint inclusion of pending versions, transaction cut-off and foreign cleanup, final/non-final Direct host release, failed host construction, and native admission identity/path-lock ordering.
- A focused `dotnet test` command was launched against `GroupCommitReviewVisibility` and `DirectHostGroupCommit` on the top-stack worktree under the shared build lock; the harness emitted no usable result before the session ended, so it is not counted as pass/fail evidence.

## Limits

I did not run the full solution, stress/fuzz campaigns, cross-process Windows/macOS tests, or device-level power-loss tests. I did not inspect other reviewers' reports, push, commit, comment on, edit, or watch the PR.
