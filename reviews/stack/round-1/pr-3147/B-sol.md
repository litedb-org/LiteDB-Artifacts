# Review B: concurrency and lifetime

## Findings

### Undisposed `LiteDatabase` finalizers never release owned engines on the supported unqualified Direct path

- **Severity:** high
- **Where:** PR head [`LiteDB/Client/Database/LiteDatabase.cs:402-410`](~/.t3/worktrees/LiteDB/t3-32d1fab4-8beb89a922124880/LiteDB/Client/Database/LiteDatabase.cs:402); top of stack [`LiteDB/Client/Database/LiteDatabase.cs:456-464`](https://github.com/litedb-org/LiteDB/blob/bce0a54311c34aaa993d814577a725a2c11b23b6/LiteDB/Client/Database/LiteDatabase.cs#L456-L464)
- **Steps and wrong result:** Open a filename-backed Direct `LiteDatabase` on a platform/volume where `NativeAdmission.PlatformFailure` selects the documented unqualified fallback, and drop it without calling `Dispose` (for example, a request-scoped object is abandoned). GC runs its `~LiteDatabase`, which calls `Dispose(false)`. The implementation immediately returns when `disposing == false`, so it never calls `_transactionHandles.Close` and never releases `_engine`. In this fallback `_host == null`, so the built-in `LiteEngine` has no `DirectFacadeLifetime`/host finalizer to compensate. The data/log streams and active handle transaction remain owned by the unreachable engine; a later open can be refused by the still-open file or encounter the stale active transaction. The expected behavior, documented in `docs/transaction-handles/lifetime.md` and `docs/transaction-handles.md`, is queued host/holder cleanup after the complete graph becomes unreachable.
- **Evidence:** Traced from `~LiteDatabase` to `Dispose(false)` at the cited lines. The phase-4 `Dispose(bool)` now has no finalizer path at all: `Dispose(false)` returns before handle settlement or engine release. There is no queue or alternate cleanup in `LiteDatabase`; it relies on the separately-owned engine/facade finalizers. That is insufficient for a valid custom `ILiteEngine` whose resources are released only by its `Dispose` method, and it leaves phase-4 handle cleanup dependent on an implementation detail outside the database ownership contract. `DirectFacadeLifetime` only exists when a qualified Direct host was attached; the documented unqualified fallback has neither that object nor an alternate `LiteDatabase` finalizer path. No focused test was run because GC/finalizer timing is nondeterministic; the resource-retention path is deterministic once the finalizer executes.
- **Confidence:** traced
- **Proposed fix:** Have the finalizer enqueue a nonblocking cleanup that settles/rolls back handles and releases the engine/host, following `DirectFacadeLifetime`/`SharedEngine` finalizer patterns. Do not run the bounded synchronous `TransactionHandles.Close` directly on the finalizer thread; preserve the caller-owned stream exception if the database was constructed over external streams.

## Already gone at the top

None for this finding; the same early return is present at the top commit and on related #3210 (`67b60845d4116bdd08e2194ad10d7855cb9fad34`).

## Review scope and limits

Read `REVIEWER.md`, `AGENT-RULES-sol.md`, `docs/rules/development.md`, `docs/rules/workflow.md`, `docs/rules/data-safety.md`, `docs/rules/storage-ownership.md`, `docs/transaction-handles.md`, `docs/transaction-handles/lifetime.md`, the PR diff inventory and the relevant code diff `d1492819fb35e01df38422fbe9a15b3159decb63..5f71605a3b3be6efafde14a59b419d86af685556`, and the relevant handle, shared ownership, transaction monitor, wait-budget, and disposal code at PR head and top. I also checked the related #3210 revision for the disposal path. I did not run the full suite, stress/fuzz campaigns, benchmarks, or a GC timing reproduction; the focused test command was not run because the shared build slots were occupied.
