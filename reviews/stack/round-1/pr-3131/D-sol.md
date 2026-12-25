# PR #3131 — review D

Summary: **1 medium, 1 low** finding; no critical/high finding established. Base `d88022ca3`, PR head `6db558e2b`; findings checked against `bce0a5431` and lease-fix head `67b60845d`. The medium finding is reproduced at `67b60845d`. Focused run: 21 passed, 2 failed (the two new repro cases), 0 skipped. Python checks: 69 passed. No commits, pushes or external writes.

## Findings

### D1 — Custom auxiliary streams permanently retain abandoned Direct facades and their files

**Severity: medium. Confidence: reproduced.**

Where: `LiteDB/Client/Direct/DirectProcessHost.cs:40` and `:22`, at both `6db558e2b` and `67b60845d` (also present at `bce0a5431`).

1. Open a physical Filename with a caller-provided `LogStream` or `TempStream`.
2. The custom stream retains its engine, directly or through callback/request state.
3. Drop the application references without explicit disposal, then collect/finalize repeatedly.

The facade remains alive indefinitely. The new static registry roots `host -> Settings -> LogStream/TempStream -> facade -> DirectFacadeLifetime`, so the lifetime finalizer never queues release. Repeating this pattern for different files leaks storage cores, file/admission handles and request graphs. Expected: an otherwise unreachable facade can be released despite a callback cycle, as the existing ReadTransform abandonment test requires.

Only `ReadTransform` is wrapped weakly at line 41. Auxiliary streams remain strongly held in Settings and their storage factories; no guard excludes stream callbacks/backreferences. This is a cycle introduced by the process-host registry, not merely a stream retaining an externally live owner. Explicit disposal works; the defect concerns the finalizer fallback this PR supplies and tests.

Evidence: [D-sol-StreamLifetime.cs](D-sol-StreamLifetime.cs) has four cases. Both physical-file cases fail after eight collection/finalization cycles (LogStream and TempStream). Both equivalent caller-DataStream controls pass. Each failing case explicitly disposes its retained engine in `finally`, so the repro leaves no leaked host behind. The existing 19 selected group-commit cases also pass, including the three transaction-handle cases selected at the stack top.

Test revision/configuration: `67b60845d` plus this single test file, Linux x64, Release, net10.0, `TestingEnabled=true`, `GitVersionEnabled=false`. Command:

```sh
flock -o /tmp/litedb-proto/reviews/stack/build-1.lock nice -n 10 \
  dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net10.0 \
  -p:TestingEnabled=true -p:GitVersionEnabled=false --settings tests.runsettings \
  --filter 'FullyQualifiedName~GroupCommitReview_Tests|FullyQualifiedName~GroupCommit_Tests|FullyQualifiedName~DirectHostGroupCommit_Tests' \
  --logger 'trx;LogFileName=D-sol-group.trx' \
  --results-directory /tmp/litedb-proto/reviews/stack/round-1/pr-3131
```

Output: `Failed: 2, Passed: 21, Skipped: 0, Total: 23, Duration: 10 s`.
Both failures: `Expected weak.IsAlive to be False ... but found True` for `hosted: True`, with `log: False` and `log: True`.
Full evidence: `D-sol-group.log`, `D-sol-group.trx`; loaded assembly hashes: `D-sol-binaries.txt`. The first queued attempt was stopped before it acquired its build lock; the completed run above supplies all .NET results. No historical baseline run or fixed-after claim is made.

Proposed fix: prevent the static host/core from strongly retaining caller-owned auxiliary stream graphs that can lead back to a facade, while live facades retain those streams for actual storage access. Extend abandonment coverage to both auxiliary streams, alongside ReadTransform.

### D2 — Concurrency design documentation specifies locks the code deliberately avoids

**Severity: low. Confidence: traced.**

Where: `docs/group-commit.md:18`–20 at `6db558e2b`, `bce0a5431` and `67b60845d`; related stale statement at `docs/direct-process-host.md:22` at the stack top.

The group-commit guide says dependency capture takes the WAL writer monitor after the index lock. At the PR head, `WalCommitGroup.cs:49`–59 instead explains and implements an atomic ticket read under index publication ordering, without taking the writer monitor: waiting there stalled unrelated readers. The host guide also says new-host construction uses the registry gate. That is true at this PR head, but false at the stack top: `DirectProcessHost.cs:163`–168 explicitly constructs outside Gate, using the Opening reservation.

A maintainer using these descriptions gets the current safety/lock-order argument wrong and can reintroduce the liveness problems these paths deliberately avoid. Expected: the design documents identify the actual synchronization relied on. This is a documentation defect; the current code has the intended guards.

Proposed fix: describe index-lock publication ordering plus the atomic ticket read, and document construction outside the host registry gate with an Opening reservation.

## Already gone at the top

No additional independently established defect was classified here. Earlier platform/storage policy differences were treated as superseded decisions, not findings.

## Review coverage and limits

Read the change inventory and reviewed the main Direct host/admission, transaction, group-commit, WAL/checkpoint/journal, mapper, delete/update and scan changes with their focused tests. Particular attention went to forced barrier schedules, dependency results/errors, unsupported sync, terminal failure publication, retained page versions, recovery images, repeated reopen, child-process handshakes and auxiliary-stream ownership. Reviewed the benchmark runner/evaluator and synthetic checks, fuzz generation/re-pin code and tests, CI filters/inventories, and relevant design/compatibility prose. Ordinary CI verifies that every discovered test belongs to exactly one partition; the two branch-only P1 safety workflows are supplementary.

Executed the focused .NET command above and three Python checks at `67b60845d`: benchmark evaluator (38), repro matrix (24), fuzz finding triage (7), all passed. `D-sol-python.log` contains their output. `python` was unavailable; these successful runs used `python3`. No benchmark, full suite, stress campaign, hosted CI dispatch or remote fetch was run.

**Breadth limitation:** this is not a certified complete, in-file-order line-by-line pass of all 201 files. Large initial reads were truncated; safety-registry prose, parts of native binding declarations, and historical benchmark/CI documentation received less complete inspection than commit/log/recovery/Direct tests. The findings above do not depend on omitted portions. I did not independently verify historical hosted-run claims, run Windows/macOS/Framework, replay the full fuzz corpus, or exercise physical power loss. Local passing tests are not hosted-CI evidence or merge approval.

The repro source is retained next to this report. Temporary project test source and build `bin`/`obj` directories are removed after the completed run; no source changes are retained in the checkout.
