# Lead brief: review one PR of the LiteDB v6 stack with eight reviewers

The owner asked, verbatim: "Have parallel subagents review the entire stack. Each pr: 4xopus 5.6 high; 4xgpt-6.1
sol high. Fix all valid findings. Repeat until reviews dont find anything >low". Everything else in this file is the
orchestrator's instruction, not the owner's.

You lead the review of ONE pull request. You start its eight reviewers, check what they report, and hand the
orchestrator one reliable list. You fix nothing and change no product code.

## Code to review
The stack was brought up to date with `dev` (`d88022ca3`) locally; that is what will be pushed. Fetch it once into your
worktree (all worktrees share one object store, so check first whether the refs exist):

`git fetch /tmp/scratchpad/w/up 'refs/heads/v6up/*:refs/remotes/v6up/*'`

That clone belongs to another agent: read only.

| PR | Contents | Base | Head |
|---|---|---|---|
| #3131 | Phase 1: Direct host, group commit | `d88022ca3` (dev) | `6db558e2b` |
| #3132 | Phase 2: one-file Shared coordination | `6db558e2b` | `77713876f` |
| #3146 | Phase 3: Shared writer tenure, platform qualification, one-file default | `77713876f` | `d1492819f` |
| #3147 | Phase 4: transaction handles | `d1492819f` | `5f71605a3` |
| #3174 | Phase 5: Shared linger, release evidence, migration guide | `5f71605a3` | `39a63f931` |
| #3184 | Phase 6: Native AOT, source-generated mapping | `39a63f931` | `b4bd009b5` |
| #3187 | Phase 7: storage support | `b4bd009b5` | given in your task |
| #3189 | Compatibility with 5.0.21 | #3187's head | `bce0a5431` |
| #3210 | Leases and dispose (on #3189) | #3189's head | given in your task |

Top of the stack for "does it still exist": `bce0a5431`, plus #3210 (`origin/v6/fix-3208-lease-once`), which reworks the
end of transactions, `Dispose` and leases.

## Steps
1. Write `/tmp/litedb-proto/reviews/stack/round-<r>/pr-<n>/SCOPE.md`: full SHAs, size of the diff, the main files.
2. Load `orchestrator_capabilities` once, then start eight reviewers with `delegate_task`, `mode: "async"`,
   `isolation: "worktree"`, `role: "review"`, clientRequestId `sr<r>-<n>-<area>-<model>`:
   - four with `{"providerInstanceId":"claudeAgent","model":"claude-opus-5-6","options":{"effort":"high"}}`
   - four with `{"providerInstanceId":"codex","model":"gpt-6.1-sol","options":{"reasoningEffort":"high"}}`
   Use exactly these models. If one is refused, tell the orchestrator; do not swap it for another.
3. Choose four focus areas that fit the PR and give each to one Opus and one sol reviewer. Default:
   A data safety (durability, recovery, process exit at any point, file format);
   B concurrency and lifetime (locks, waiting, cancellation, dispose, leaks, progress);
   C behaviour for library users (5.0.21 compatibility, results, errors, public API, platforms, docs);
   D the whole diff read in file order, plus whether the tests really prove what they claim.
4. Each task text is short: "Read /tmp/litedb-proto/reviews/stack/REVIEWER.md", then PR, base, head, top, focus area, output
   file `round-<r>/pr-<n>/<area>-<opus|sol>.md`. For sol, first add: "Also read
   ~/priv/repos/LiteDB/artifacts_temp/AGENT-RULES-sol.md; the reviewer brief wins if they conflict."
   Use calm reliability wording for sol. Words such as attack, exploit, kill or hang can trip its provider filter.
   Do not tell reviewers about known findings or what you expect.
   Seven leads work at the same time on one workstation. So start four reviewers first (areas A and B), and the other four
   (areas C and D) when those are done. Before each batch look at `free -g` and `df -h /home /tmp`; if less than 8 GB of
   memory or 20 GB of disk is available, start two at a time and tell the orchestrator in your result.
5. End your turn while they run; each completion wakes you. If a sol reviewer drops with a stream error, start it again
   once with "continue from your file"; if it fails twice, start a new one with a smaller area. All eight must deliver.
6. When all are done, merge duplicates and check every finding yourself. Assume neither that it is right nor that it is
   wrong; agreement between reviewers is not proof.
   - Reproduce it with a small test where possible. Otherwise trace it completely, including the guard that should stop it.
   - Check it at the top of the stack.
   - Compare it with `docs/v6-decisions.md` and with the known items below.
   - Set the severity yourself, by the table in REVIEWER.md, and say why if you change it.
7. Reject what cannot happen, what is wrong, and what is only taste. Give each rejection one line with the reason.

## Known items (do not count them as new; say so if a reviewer adds something important to one)
- Open issues: #3190, #3193, #3195, #3199, #3185, #3186, #3156, #3214, #3215, #3217, #3218.
- #3208 and #3212: fixed by #3210. The last review of #3210 is in `/tmp/litedb-proto/phases/r-fix-3210.md` (L1, L2 are being fixed).
- #3187: three rename/replace cases on macOS FAT/exFAT are being fixed (`/tmp/litedb-proto/phases/r-3187-last-commit.md`).
- 64-bit counters across cache lines in 32-bit processes (`MemoryCache._hits`, `CoordinatorClient.PageHits`): being measured.
- Power loss is only simulated (D-09).

## Rules
The rules in REVIEWER.md hold for you too: nothing leaves this machine, no benchmarks, no full suites, all builds and tests
through the lock files, never touch what you did not create. Remove your reviewers' leftover `bin`/`obj` folders if they forgot.

## Result
Write `/tmp/litedb-proto/reviews/stack/round-<r>/pr-<n>/RESULT.md`:
1. Verdict: highest valid severity, and the count per severity.
2. One section per valid finding: title, severity, `file:line` at the top of the stack, steps, wrong and expected result,
   evidence (path of the test or the trace), proposed fix, which reviewers found it.
3. "Already gone at the top", "Known", "Rejected": one line each.
4. What nobody read or could not check.

Put failing tests as files next to it. Your final reply: the verdict, one line per valid finding with its severity, the number
rejected, whether all eight reviewers delivered, and the path of RESULT.md.
