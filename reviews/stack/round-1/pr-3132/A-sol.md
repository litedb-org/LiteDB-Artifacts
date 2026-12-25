# PR #3132 data-safety review (focus A)

Head reviewed: `77713876f` (base `6db558e2b`). The later stack was checked at `bce0a5431` plus `67b60845d` for whether any candidate remained at the stack top.

## Findings

No confirmed findings.

## Trace and evidence

- Mapped coordination is ephemeral metadata. Bootstrap uses an exclusive DMS and bootstrap mutex; both envelope copies are invalidated before resize and storage validation runs before Ready publication. A successor validates DB/WAL under main + WRITE before `Opened` clears the recovery fence.
- Writer publication fences are odd/even sequence transitions. Commit version is published only after WAL durability; a crash during publication leaves an odd sequence or recovery owner, so warm admission rejects it and protected recovery is required.
- WAL writes call `ValidateWrite`; reuse invalidates the reuse epoch before destructive overwrite, while active reader versions prevent reuse of their needed positions. Checkpoint begins a structural fence, syncs WAL/header recovery material before data overwrite, and only then clears/reclaims WAL.
- Grouped commits retain a read-version cap until the ticket's device barrier; failures stop the engine and retain the fence. Unsupported sync downgrades durability and does not publish a mapped durable version.
- Process-death cuts in the existing targeted suite passed at this head: `SharedOneFilePublicationReview_Tests`, `SharedOneFileDurablePrefix_Tests`, `SharedOneFileCheckpointFences_Tests`, and `SharedOneFileBootstrap_Tests` (66 passed, 0 failed, net8.0). Additional `SharedOneFileWarmReads_Tests`, `SharedOneFileWarmPrefix_Tests`, `SharedOneFileWarmRecovery_Tests`, `SharedOneFileWalBatch_Tests`, and `SharedConvertedWalValidation_Tests` passed (60 passed, 0 failed, net8.0). Build also emitted unrelated framework-targeting/restore limitations when run without `-f net8.0`.

## Already gone at the top

None recorded; no candidate defect was confirmed at `77713876f`.

## Scope and limits

Read the reviewer brief, `~/priv/repos/LiteDB/artifacts_temp/AGENT-RULES-sol.md`, `docs/rules/data-safety.md`, `docs/rules/storage-ownership.md`, the full PR diff (`6db558e2b...77713876f`), relevant mapped coordination/WAL/checkpoint code, and `docs/shared-one-file-prototype.md` / `docs/shared-one-file-ownership.md`. I did not inspect other reviewers' reports, push/comment/PR state, or run a full suite, power-loss hardware tests, non-Linux-x64 mapped runs, or the later stack's tests.
