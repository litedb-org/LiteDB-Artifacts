# PR 3210 — B: leases and call counting

Summary: **1 medium finding**, reproduced at head/top **15992ab07bd6157ec43b91974d1ee87e13536e67**. Base: d178ff7d2e99dfbca554eb30bc228c6d27f5a569. The already-reviewed #3207 registration change is excluded. No production changes, commits, branches, pushes or external review writes.

## B1 — An interrupted lease return permanently retains transaction-gate admission

- **Severity:** medium (requires Thread.Interrupt during a contended cleanup monitor entry).
- **Where at head and top:** `LiteDB/Engine/Services/TransactionMonitor.Calls.cs:129–130`, calling `LiteDB/Engine/Services/TransactionGate.cs:80`; lease claim at `LiteDB/Engine/Structures/TransactionLease.cs:50`.
- **Confidence:** reproduced.

**Steps / wrong result:** Open a query, then dispose its public reader on a worker while another thread briefly holds the transaction gate's private monitor. Interrupt the disposing worker while it waits on that monitor. The reader's transaction has already been disposed and removed from the registry; `ReturnLease` first changes its lease to RETURNED, but `ExitReadLock` uses an ordinary `lock (_sync)` and throws `ThreadInterruptedException` before decrementing `_readerCount`. The reader is marked disposed and the lease cannot win `TryReturn` again, so later reader disposal cannot repair it. The gate continues counting one reader when no transaction remains. Exclusive admission from another thread can no longer succeed until the engine is closed; checkpoint/rebuild cannot obtain a clean exclusive turn. In a retained host this affects surviving facades too.

**Expected:** Cleanup must return the actual gate admission exactly once before propagating/restoring the thread interrupt, just as this PR already does for `_opening` and `_acquiring` counts.

**Evidence:** Review-only test `Review3210LeaseInterrupt_Tests.Reader_dispose_returns_lease_when_gate_entry_is_interrupted` uses public `Query`/reader `Dispose`; reflection only locates the monitor to force contention. It waits until the worker is blocked before interrupting it, verifies that worker received `ThreadInterruptedException`, and asserts the remaining transaction count is zero. At the supplied head it fails with **Expected: 0; Actual: 1**. The execution itself took 119 ms; one test ran, failed 1, passed 0, skipped 0.

Command (the initial random lock queue was cancelled before it started; execution used the free shared slot):

```sh
flock /tmp/litedb-proto/reviews/stack/build-0.lock nice -n 10 dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true --filter FullyQualifiedName~Review3210LeaseInterrupt --settings tests.runsettings
```

Source: `/tmp/litedb-proto/reviews/stack/round-1/pr-3210/B-sol-repro.cs`.
Output: `/tmp/litedb-proto/reviews/stack/round-1/pr-3210/B-sol-test.log`.

**Proposed fix:** Make transaction-gate release uninterruptible (acquire `_sync` with `UninterruptedLock`, complete the decrement/pulse, then restore the interrupt). Audit the analogous collection-lock/pin release monitors rather than assuming an atomic claim alone establishes completed cleanup.

**Attribution limit:** `TransactionGate.ExitReadLock` was already interruptible at the base. This finding is a surviving reliability hole in the PR's new centralized exact-once return protocol and interrupt-safety coverage; it is not a claim that this PR first introduced interruptible gate release. No before/after-fix comparison was performed.

## Already gone at the top

None identified; PR head is also the supplied stack top.

## Read and validation limits

Read the base-to-head changes outside the excluded #3207 work, including all changed production files, added Issue3208/Issue3212 tests, changed existing tests/helpers, documentation and safety/CI changes. Followed surrounding transaction gate, collection lock, rollback, handle lifetime, BsonDataReader, Direct lifecycle, Shared admission/disposal/waiter, stream-factory and grouped-commit paths. Read the reviewer brief, supplied agent rules, repository development/workflow/validation/data-safety/storage-ownership rules and v6 decisions.

The int-based call/cutoff and lease claim operations use interlocked/volatile operations; no additional confirmed memory-ordering or lock-cycle finding was established. This is a focused review, not proof of all interleavings. Only the one focused repro was executed, on Linux x64 .NET 8 Release with TestingEnabled=true. No full suite, stress run, benchmark, hosted CI, actual Windows sharing, ARM64 or 32-bit runtime verification was performed. No other reviewers' files or `/tmp/litedb-proto/phases` were read. No production fix was attempted. Build output directories created in this worktree were removed at the end; the review-only test remains untracked for inspection and is copied alongside the report.
