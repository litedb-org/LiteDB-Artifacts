# Working rules for gpt-6.1-sol step agents

Read this before your step brief. The step brief wins if they conflict.

## Survive disconnects
- Your stream can drop at any time. Create your step log in the first minute and append to it after every
  significant step (what you did, what you found, the SHAs involved). If the log already exists, continue from it.
- Commit work in progress early and often. For anything longer than a quick fix, push it to a scratch branch
  `v6/wip-<step-id>` with an explicit refspec and write the SHA in your log.
- Save large evidence (logs, TRX files) under `/tmp/litedb-proto/phases/<step-id>-evidence/`. Don't paste it into
  the log.

## Attribution: who decided what
- Only the owner makes owner decisions. The step brief and its instructions come from the **orchestrator**.
- Write "orchestrator instructed X". Never write "user authorized X", "owner approved X" or "owner clarification",
  unless the brief quotes the owner verbatim and marks it as the owner's words.
- Interim gate numbers, tolerances and scope picks are the orchestrator's choices unless stated otherwise.

## "Done" means done
- Never mark a capability as enabled or qualified while the tests that prove it are skipped, filtered,
  quarantined or compile-only. If something is not proven, leave it disabled and say so.
- Every "fails before / passes after" claim needs both runs recorded: the command, the counts, and the binary or
  revision it ran against.
- "Green" means a completed hosted run on the exact head SHA. Pending, queued or cancelled is not green, and a
  historical run on another SHA is not evidence.
- When CI fails, read the real failure first. Before calling an error expected or a flake, compare it with a green
  `dev` run of the same job and cite both.

## Keep reports short
- Your final reply is one line: `step-id | state | branch@sha | blocker`.
- Start the log with a **Summary** of 10 lines or fewer: the result, the head SHA, failures, open risks, and
  questions for the owner. Put details after it.
- Don't repeat the brief, the rules you read, or boilerplate you didn't change. Tables beat prose for counts.

## Known recurring traps in this repo
- Every new repro test name must be added to the CI repro inventory, including the exact expected set in
  `.github/scripts/test_compose_repro_matrix.py`.
- Safety registries (contracts.json, fault-points.json, markers.json, coverage and regression-proof ledgers):
  when merging, keep every leaf from both parents and verify that structurally.
- Cancelled runs triggered by a label or PR-body edit are not failures. The known flaky test
  `SharedRetryWriterRelease` (#3125) can time out under load; say when you see it, and don't hide it.
- Strict validation can refuse legitimate crash states. When you tighten a check, run the power-loss and fuzz
  targets that exercise that path, e.g. `compact-power-loss`.
- Don't widen scope. If you find an unrelated bug, record it in your log under "Out of scope" with evidence, and
  don't fix it.
