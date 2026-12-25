# PR #3131 — focus A: commit, WAL, recovery and data safety

## Summary
- Base: d88022ca3; PR head: 6db558e2b.
- Reviewed storage implementation against stack top bce0a5431; inspected the relevant differences to #3210 at 67b60845d.
- Retained findings: **0 critical, 0 high, 0 medium, 0 low**.
- Targeted local validation at bce0a5431: **103 passed, 0 failed, 0 skipped**, Release/net8.0 with TestingEnabled=true on Linux.
- No production edits, added tests, commits, pushes or external mutations. This report is review evidence, not merge approval.

## Findings

None established. In particular, I did not retain speculative durability or race concerns without a reachable failing trace.

## Already gone at the top

No independently established head-only defect to list.

## Reviewed safety paths and guards

- **Acknowledgement and visibility:** `WriteLogDisk` issues grouped tickets only after a successful confirmation append. `WalCommitGroup.EnsureDurable` captures the target, flushes managed bytes and captures the descriptor under the writer monitor, performs the native device barrier outside it, and retires only that captured prefix. Readers cap their versions while writer snapshots capture predecessor dependencies. Transaction completion covers dependencies even when it emits no frame; recoverable statement errors cover them before returning. Callback-bearing commits retain their synchronous path.
- **Uncertain writes and errors:** the WAL writer publishes terminal stop before handing off an uncertain batch. Group buffer-flush errors do the same under the writer monitor; device errors publish stop before another barrier leader can proceed. Pending waiters validate terminal state and cannot publish acknowledgement after a peer's uncertain append. The unsupported-sync transition retains completion through the existing group and reports degraded durability.
- **Checkpoint interaction:** checkpoint owns commit/header, index and WAL writer exclusion for verification and publication. Its live-version set retains the reader cap and each pending version, preserving any intermediate prefix a device barrier can expose. Active committers retain transaction admission, preventing a full generation reset during their wait. The optimized verification checks frame/transaction proofs and the exact confirmed transaction set, and only reuses its body hash when materializing padding cannot change the hashed bytes. Retirement invalidates that reusable hash. The existing journal/barrier/data/salt/truncation ordering remains in place.
- **Physical WAL writes:** inspected final-frame/padding coalescing, reusable buffer slices, logical/physical length mapping, the fallback paths for encryption and caller streams, extent reservation without EOF growth, Windows EOF checks, overlapped write/read completion lifetime, positional reader bounds, and optional Linux writeback hints. I found no concrete path that overwrites an acknowledged frame or treats reserved capacity/padding as a committed frame.
- **Open, upgrade and rebuild:** inspected opening-header ownership and the clone needed for read-only recovered-header images; surrounding legacy/checksum opening and recovery; the changed rebuild admission wrapper and original data/WAL backup/rollback sequencing. Read the decision register before assessing format/admission policy. Checked the #3210 changes to transaction call/lease ownership, completion and disk disposal for their interaction with this review; the central group/WAL append/checkpoint verifier files are unchanged between the supplied top and #3210 revision.

## Validation

The supplied worktree was at 7b71bc4dd, not the requested review revision. I exported **bce0a5431** with `git archive` into `/tmp/litedb-A-sol-src` and tested that source without changing the shared checkout. The detached-version fallback in Directory.Build.props was used. Each invocation used the required shared build lock; no full suite, benchmark or stress campaign was run.

Common command, run from that export:

```sh
flock /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 \
  dotnet test LiteDB.Tests -c Release -f net8.0 -p:TestingEnabled=true \
  --settings tests.runsettings --filter '<selection>'
```

The second and third runs also passed `--no-build --no-restore` against the same built binaries.

| Selection (`FullyQualifiedName~` alternatives) | Result | Duration | Output |
| --- | --- | --- | --- |
| CheckpointVerification_Tests, GroupCommitJournalAuthority_Tests, WalCombinedPowerLoss_Tests, WalFileAllocation_Tests | 20 passed, 0 failed/skipped | 37 s | A-sol-focused-tests.log |
| GroupCommitStop_Tests, GroupCommitDependency_Tests, GroupCommitFreePage_Tests, GroupCommitUnsupported_Tests, NativeFileSync_Tests, WalCombinedFailure_Tests | 73 passed, 0 failed/skipped | 9 s | A-sol-failure-tests.log |
| LiteDB.Tests.Internals.GroupCommit_Tests, GroupCommitReviewCrash_Tests | 10 passed, 0 failed/skipped | 4 s | A-sol-process-tests.log |

Logs are beside this report. The last selection includes actual child-process termination before first sync and after first acknowledgement, followed by exact indexed-row/reopen checks. Power-loss tests model torn/lost/reordered sectors and retained successful-barrier images; they do not cut physical device power. Build output included existing package/analyzer warnings, with successful exit status for all three commands. Created bin/obj directories in the export were removed after validation.

## Coverage and limits

Read the reviewer brief, supplied agent rules, repository development/workflow/data-safety/validation/compatibility/storage-ownership rules, and the top's v6 decision register. Read the PR changes in the disk/WAL/checkpoint/native-sync/rebuild paths, their transaction/snapshot callers, Direct host/admission integration, and the nearby query/update/delete/mapper changes. Followed the key paths in surrounding stack-top code and read the selected tests and recovery helpers.

This is **not a line-by-line completion of the entire 201-file PR diff**: remaining test classes, CI/safety registries, fuzz corpus repinning, benchmark tooling and peripheral documentation were not exhaustively audited. I did not independently test all legacy published-package upgrades or every rebuild interruption boundary, run the full compatibility scripts/fuzz suites, or execute Windows/macOS/ARM/native Framework/netstandard variants. No #3210-plus-top merged binary was built; its relevant source changes were inspected separately, and runtime evidence above applies only to bce0a5431. No test was run at 6db558e2b. Passing these focused checks does not establish safety for the untested platforms, actual device power loss, or every storage fault model.
