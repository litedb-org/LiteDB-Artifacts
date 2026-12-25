# PR #3174 — area A reliability review

## Summary

- Base: `5f71605a3`; reviewed PR head: `39a63f931`.
- Stack references checked: `bce0a5431` and lease-once branch `67b60845d` (#3210).
- Confirmed findings: **0 critical, 0 high, 0 medium, 0 low**.
- Focused validation at PR head: **201 passed, 0 failed, 0 skipped**, Release/net8.0, `TestingEnabled=true`, Linux.
- This is a focused reliability review, not complete release safety qualification.

## Findings

None confirmed. No speculative findings retained.

## Already gone at the top

None independently established as a defect at the PR head during this review.

## Paths and safeguards examined

| Area | Trace checked |
| --- | --- |
| Idle entry and reuse | `SharedIdleStamp` captures data/shm identity, lengths/times/header and optional WAL edges, rejects failed probes and nonquiet publication, and compares content epochs. Registry inspection retains resources until validation completes; adoption rebinds coordination. Retained snapshots additionally validate fence/tenure/reuse/reset/structural epochs. |
| Settings and facade reuse | Field-based settings fingerprint, refusal of caller streams/delegates, constructed-settings comparison after rebuild, park admission checks, detached facade transfer, and rejection of calls through a released lease. Completed pins are pruned by `NoteEndingPin`; adoption does not leave an ever-growing completed-pin list. |
| Last writable leaver | Idle checkpoint checks reader generations, peer access/leaving hints, writer ownership, recovery fencing, disabled checkpoints, bounded reacquisition and checkpoint completeness. Non-durable deferral is paired with synced tenure publication and a WAL-bearing idle stamp. |
| Drain and final close | Ticker state transitions and cap accounting; separate drain lanes; inspection/close ordering; final-close bootstrap/exclusive-DMS/main acquisition, physical identity recheck, content-word recheck and coordination rebind before writable recovery. Foreign mismatch avoids storage work. |
| Sweep and exclusive requests | Post-detach sweep checks remaining peers and physical identity, performs a cold open/release without recursive sweep, and retains WAL on failure. Exclusive handoff waits only for idle peers; acquisition success remains the native lock operation succeeding. |
| Checkpoint and recovery | Full-WAL verification before copying, four-sync fallback conditions, two-sync copy flag/final generation publication, prior-generation selection through the recorded confirmation sequence, journal-prefix binding, repair-before-footer-removal ordering, salt publication before WAL reuse, and retirement-root/redo-sequence incompatibility. Rebuild's checksum reader uses the same generation choice. |

Read the head-to-stack differences in these areas, including later changes to admission, linger snapshot handling and transaction/lease lifetime. The core idle-stamp and checkpoint-generation implementation remains present at the stack top. No finding needed a later-stack reproduction.

## Executed evidence

All commands used the prescribed shared build lock and `nice -n 10`. Commands ran in the supplied review worktree, detached at `39a63f931`.

1. `flock /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 dotnet test LiteDB.Tests -c Release -f net8.0 -p:TestingEnabled=true --settings tests.runsettings --filter 'FullyQualifiedName~CheckpointModesPowerLoss_Tests|FullyQualifiedName~CheckpointModes_Tests|FullyQualifiedName~SharedLingerReuseValidation_Tests|FullyQualifiedName~SharedLingerRemoteCommit_Tests'`
   - **86 passed, 0 failed, 0 skipped**, reported test duration 27 s.
   - Output: `A-sol-tests/focused-head.log`.
   - Covers plain/encrypted modeled checkpoint power loss, mode switching, process crashes, stale generations, damaged redo, real-file reuse/replacement, and remote commit/drain ordering.
2. `flock /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 dotnet test LiteDB.Tests -c Release -f net8.0 -p:TestingEnabled=true --no-build --settings tests.runsettings --filter 'FullyQualifiedName~SharedLingerOptedOutLog_Tests|FullyQualifiedName~SharedLingerExclusiveHandoff_Tests|FullyQualifiedName~SharedLingerSweep_Tests|FullyQualifiedName~SharedLingerIdleCheckpointConditions_Tests|FullyQualifiedName~SharedLingerFingerprint_Tests'`
   - **115 passed, 0 failed, 0 skipped**, reported test duration 30 s.
   - Output: `A-sol-tests/linger-head.log`.
   - Covers non-durable WAL parking/release, exclusive handoff and killed participants/requesters, sweep boundaries, idle checkpoint exclusions, and fingerprint behavior.

No new reproduction test was needed. No product files changed. Build `bin`/`obj` directories created for the review were removed afterward.

## Coverage and limits

Read the reviewer brief, supplied agent rules, repository development/workflow/data-safety/validation/storage-ownership/compatibility rules, decision register, checkpoint-mode design, and migration/linger backup guidance. Review concentrated on the changed product paths listed above and their surrounding ownership/recovery code. Inspected selected new tests and relevant CI/fuzz changes; did **not** line-review every test, registry JSON entry, benchmark, script or documentation line in the 237-file diff.

Tests ran at the exact PR head, not a synthesized combined stack top. Stack-top checks were source comparisons using the supplied local objects. Did not run the full suite, net10.0, Framework, Windows/macOS/ARM64, Native AOT, device-level power-cut testing, long fuzzing or benchmarks. Modeled streams honor completed durable syncs; this evidence does not establish behavior on devices that violate that assumption. The checkpoint-mode document explicitly records remaining imaging limits for repeated power loss during recovery and the Shared busy-reset state with commits after Q; those scenarios were examined by code trace here, not independently fault-injected. No hosted-CI success claim is made.
