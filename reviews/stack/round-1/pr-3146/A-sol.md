# PR #3146 data safety review

Base `77713876f`, head `d1492819f`, stack top `bce0a5431`. One retained medium finding, reproduced at the stack top on Linux x64 / net10.0.

## Findings

### Rekey interruption can leave an intact database permanently refused by Shared

- **Severity:** medium (availability after interruption; committed DB/WAL remains intact, but every Shared reopen fails until the ephemeral authority is removed manually).
- **Where at head:** `LiteDB/Client/Shared/SharedMemoryAuthority.cs:344` (invalidation), `:309-312` (refusal). **At stack top:** same file `:360`, `:325-328`. `SharedMemoryMap.Zero` is a non-atomic `Span<byte>.Clear`, and `SharedMemoryEnvelope.IsInterruptedPublication` recognizes a written prefix followed by zeros, not a cleared prefix followed by old bytes.
- **Steps:** open a writable one-file Shared database, let its valid envelopes exist, and rebuild it. Maintenance durably installs the replacement and calls `Rekey`. A process exit inside the 8 KiB `Map.Zero` can leave the beginning of envelope A cleared while its tail and envelope B retain the prior valid bytes. Alternatively, power loss after rekey can leave new envelope A on media and old envelope B: neither the clearing nor either mapped write has an intervening durability barrier, and the copies occupy separate pages.
- **Wrong result:** the sole next opener holds bootstrap and exclusive DMS but rejects these images. The partial clear reaches `DecodeForReuse` and throws `Unknown Shared coordination magic`; the old/new pair reaches `Shared envelopes disagree`. The bytes are preserved, so retrying the open repeats the refusal. DB/WAL recovery never runs. **Expected:** known same-namespace ephemeral coordination left by this protocol should be reset under sole DMS and the intact DB/WAL independently recovered.
- **Evidence:** full trace above plus the focused two-case crash-image reproduction in `A-sol-repro.cs`. It rebuilds a real database, constructs only the interrupted envelope image, verifies all documents and secondary-index results through Direct, then requires Shared reopen to succeed. The image with new A/old B models page writeback loss; the cleared first 64 bytes model interruption of the non-atomic clear. These are protocol-produced images, not arbitrary substitution of database files.
- **Confidence:** reproduced with two protocol-permitted crash images at `bce0a5431` (Linux x64 / net10.0). Both cases pass the independent Direct data/index oracle and fail at the subsequent Shared constructor: partial clear → `Unknown Shared coordination magic` at `SharedMemoryEnvelope.Decode`; old/new copies → `Shared envelopes disagree` at `SharedMemoryAuthority.ReadExisting:328`. See `A-sol-test-final.log`; test source is preserved in `A-sol-repro.cs`. Physical power loss itself was not performed.
- **Proposed fix:** extend quiescent recognition/reset to cover interrupted invalidation and independently persisted old/new envelopes of the same namespace, while continuing to refuse incompatible live authorities. Add both interruption images to the bootstrap/rekey recovery tests; the existing prefix-write cases do not cover them.

## Limits (initial checkpoint, superseded below)

No test runs had completed at the initial checkpoint. The later Verification and continuation sections record the actual evidence and its limits.

## Already gone at the top

- Head `WalIndexService.Checkpoint.cs:95` treats sole-process conversion as having no readers, including snapshots held by another local facade; the top asks `mapped.LocalReaders()` instead, preventing the converter from draining a WAL still leased in its own process.
- Head `SharedMutexPin.cs:160` starts the retained holder with flowing ExecutionContext; top uses `SharedBackground.Start(holder)`, preventing request AsyncLocal state from living with an idle writer.

## Verification

A separate checkout at `/tmp/litedb-A-sol-3146-top` is pinned to `bce0a5431`. Targeted net10.0 conversion-power-loss, truncation-crash, maintenance-crash and handoff-checkpoint tests were submitted through the required shared build lock. Output: `A-sol-tests.log` alongside this report.

## Review coverage and limits

Read the library changes across native admission, mutex/WRITE tenure, request/wake handling, mapped bootstrap/envelopes, reader generations, peer truncation, conversion, final close, rebuild/upgrade recovery and the related transaction failure changes. Followed their surrounding storage and reader-admission implementations. Read the decision register at the stack top, relevant safety/compatibility/ownership rules, Shared protocol documentation, qualification runners, and the conversion power-loss, envelope-cut, maintenance/recovery process-death and rebuild directory-state test implementations.

The existing maintenance process-death cuts bracket the entire `Map.Zero` (`before-rekey` / `rekey-invalidated`) and entire envelope writes; the prefix tests start after a completed clear. The rebuild directory crash device models namespace transitions rather than persistence of the mapped envelopes. Those tests therefore do not exercise the retained finding's two images.

Did not exhaustively read every changed test, safety-registry entry, measurement tool or CI-workflow line in the 381-file PR. No full test suite, benchmark, stress campaign, hosted-CI verification, physical device power cut, or Windows/macOS/ARM64/32-bit execution was performed. The mixed-5.x safety boundary was assessed against the format/version barrier, mutex/file-sharing paths and documented unsupported mixed-runtime namespace case, without running a released 5.x process locally.

First targeted command reached compilation and failed because the new review reproduction omitted `using LiteDB.Tests` for `OneFileTheory`. Corrected that import and resubmitted the same target classes plus the two reproduction cases, now with `--settings tests.runsettings`. No product source changes were made. Final-run output is `A-sol-test-final.log`.

Build-lock correction: after the orchestrator clarified `flock -o`, cancelled only my queued rerun and resubmitted under `flock -o /tmp/litedb-proto/reviews/stack/build-0.lock` with `-p:UseSharedCompilation=false`. The first run's surviving shared compiler PID 1995286 has `/tmp/litedb-proto/reviews/stack/build-1.lock` open; I did not shut down a shared compiler that other reviewers may be using. This can leave slot 1 unavailable until that compiler exits.

## Continuation (2026-12-24)

Resumed at detached `d1492819f` as instructed. Existing finding and reproduction retained without rerunning. The saved final-run log contains the two finding failures but ends without a completed aggregate test summary; no aggregate pass claim is made for the earlier submitted filter. Continuing the previously limited test/fuzz/CI and safety-evidence review where it bears on data safety.

Additional review so far: read the mapped truncation, lease-admission/resumption, reset/cache reuse, empty-log ownership, final-close, read-only upgrade and failed-maintenance tests, the relevant child harnesses, the shared/legacy held-lease fuzz oracle and clear-crash tests, and the bounded Darwin allocator and cross-runtime-family qualification drivers. Read the relevant platform/CI qualification selection and TRX auditing code and the data-safety evidence additions. No additional finding established. The registry reference check found every newly added test reference still present at the stack top (187 contract, 34 fault-point, 13 coverage-ledger and 2 marker distinct references); this checks reference existence, not execution or sufficiency of proof.

The conversion power-loss model explicitly substitutes sole-conversion admission signals beneath LiteEngine and replays its saved images through real default/read-only/legacy/Direct opens. It does not claim that its fake streams execute the mapped bootstrap. The truncation tests distinguish a published lease (WAL retained) from an unpublished/cache-only reader (admission withdrawn/retried), and include a reclaimed-address negative control. Final-close failures check that uncertain storage is not published as recovered. Directory-model and device-level limits from the earlier review remain applicable.

### Continuation result and final limits

Review complete for focus A: **0 critical, 0 high, 1 medium, 0 low**. The previously reproduced rekey-interruption finding remains the sole retained finding. No new defect was established in the additional data-safety test/fuzz/qualification/evidence review. No product or test source was changed in this continuation.

Also read the safety-relevant legacy-rekey/rebuild regression repinnings, split-coordination replacement guard, failure-fence changes, lock-domain independence tests, offline-retirement interruption/resurrected-sidecar tests, fallback permission tests and deployment/recovery documentation. Checked that the additional reviewed test/qualification paths are materially unchanged at `bce0a5431` (the conversion power-loss settings gain the already identified local-reader guard at the top). The registry evidence is scoped to its stated process-death, exception, finite byte/directory models and actual-platform qualification; source/registry review is not hosted execution evidence.

Attempted additional verification command, against the existing Release/net10.0 build at `bce0a5431`:

```sh
flock -o /tmp/litedb-proto/reviews/stack/build-2.lock nice -n 10 dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net10.0 --no-build --no-restore -p:TestingEnabled=true --settings tests.runsettings --filter 'FullyQualifiedName~SharedOneFileEmptyLog_Tests|FullyQualifiedName~SharedOneFileTruncateFence_Tests|FullyQualifiedName~SharedOneFileReadOnlyUpgradeControls_Tests' --logger 'console;verbosity=normal'
```

This never obtained the build lock or started dotnet (the redirected log remained empty). Cancelled only my queued flock process; no other reviewer's process or lock was changed. A preceding queue on slot 0 was likewise cancelled before execution. **No additional tests executed, and no new passing-test claim.** The original two-case reproduction evidence remains in `A-sol-test-final.log`, with the aggregate-run completion limit noted above.

Not checked: exhaustive per-line review of unrelated query/API tests, benchmarks/measurement tools, every duplicated registry leaf or general CI infrastructure; hosted runs, released-5.x mixed-process execution and non-Linux-x64 runtime/device experiments. Those limits do not establish another defect. The earlier saved coverage applies to the core storage/conversion/recovery implementations; this continuation extends its safety-test, fuzz-oracle and qualification/evidence coverage rather than re-running the existing finding.

Cleanup: preserved reproduction source compared byte-for-byte with `A-sol-repro.cs`; removed the earlier-session temporary stack-top worktree, including its bin/obj outputs. The primary worktree remains detached at the requested PR head and has no source changes or bin/obj files from this continuation.
