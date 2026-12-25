# dev (d88022ca3) into the v6 stack, local only (2026-12-24)

Clone: /tmp/scratchpad/w/up, branches v6up/<branch>. Nothing pushed. State: merges and checks DONE. The push waits for the macOS FAT commit on phase7-storage and for #3210.
Also as local branches refs/heads/v6up/<branch> in ~/.t3/worktrees/LiteDB/t3-09c47711-1df8cbf3f29dd6d5 (use the full ref name: refs/remotes/v6up/* exists there too).

| Branch | Old head | Merge | Conflicts |
|---|---|---|---|
| phase1 | b0519fac5 | 6db558e2b | none |
| phase2 | 11d20d0f4 | 77713876f | none |
| phase3 | 74acf6712 | d1492819f | test_compose_repro_matrix.py: all names kept |
| phase4 | c984ea526 | 5f71605a3 | none |
| phase5 | e5acfa8ba | 39a63f931 | none |
| phase6-aot | 508928a7a | b4bd009b5 | none |
| phase7-storage | 1ef3e5b5a | aab7f42c2 | none |
| compat-5021 | d178ff7d2 | bce0a5431 | none |

Phase 3 merge also changes: SharedMutexOwnerLostCommand_Tests (Dispose cases) and the repro Issue_3213 use the lease-file protocol
(SharedOneFile = false), because one-file is the default from phase 3 on and does not go through SharedMutexOwner for a transaction.

## Checks
| Branch | Script tests | Regression tests (#3194 #3197 #3202 #3206 #3213 #3221, downloader), net8.0 / net10.0 |
|---|---|---|
| phase1 | 206 | 260 / 260 |
| phase2 | 212 | 264 / 264 |
| phase3 | 236 | 264 / 264 |
| phase4 | 242 | 264 / 264 |
| phase5 | 255 | 268 / 268 |
| phase6-aot | 256 | 268 / 268 |
| phase7-storage | 256 | 268 / 268 |
| compat-5021 | 256 | 268 / 268 |

Build and guards (base = lower branch, and base = old head) pass on each.
compat-5021: net8.0 all 45 CI groups, 9475 passed, 24 skipped, 0 failed; net10.0 37 affected groups, 8315 passed, 23 skipped, 0 failed
(not run on net10.0: rebuild, vector-mutation-counts, mvcc*, internals*). `engine` and `shared` hit the 300 s session limit on this loaded
machine and were repeated in four parts with the same limit (551 and 463 tests, all listed tests ran); CI needs about 90 and 115 s for them.
Native AOT linux-x64, 253 new tests, net8.0 and net10.0: 248 pass, 5 refused by the Unix Shared guard; regular build 253 pass.
Counter-check, old v6 production code with the new tests: 156 of 231 fail (each of #3194, #3197, LikePrefixOrder, #3202, #3206).
Three #3206 ones need the claim itself; the ARM64 defect was not reproduced here (x64).
Repro #3213: PROVEN_HANG on old v6 code, FIXED_VERIFIED on the merge.

## Trial merge with #3210 (head 15992ab07): refs/heads/v6up-trial/3210 = 2df20bac3, NOT for a push
Conflicts: coverage-ledger.json (keep both), Issue3206_Tests.cs (#3210), Snapshot.Lifetime.cs (both usings, dev's CountModifiedPages),
TransactionRegistry.cs (#3210), TransactionService.cs (#3210's CopySnapshots with lock), SysTransactions.cs (CountModifiedPages),
docs/rules/storage-ownership.md (#3210's text). Open: the rule "add no lock to the transaction (#3202)" (line 63) contradicts
CopySnapshots() { lock (_snapshots) ... } of #3210. Builds; 416 regression tests pass on net8.0 and net10.0.

## Next
1. Merge the FAT commit into v6up/phase7-storage, then up into compat-5021. 2. Real merge into #3210, using the trial resolutions. 3. Check, push all together.

# PUSHED 2026-12-24 22:16 UTC (one atomic push, no force)
phase1 6db558e2b, phase2 77713876f, phase3 d1492819f, phase4 5f71605a3, phase5 39a63f931, phase6-aot b4bd009b5,
phase7-storage bb3e305e0 (+ FAT fix 5a2287dd4), compat-5021 919caaabe, fix-3208-lease-once af3112b2b (+ be06bf293; real merge = trial + those two + rule text of 779c696ec).
Conflicts new here: docs/v6-decisions.md (D-33 row and note), both sides kept. PR bodies updated. Full CI dispatched on each head.
Local: p7 and compat: admission/host/path tests + dev regression tests on both frameworks; #3210: 21 of 45 CI groups, 8262 tests on each framework, 0 failed.
