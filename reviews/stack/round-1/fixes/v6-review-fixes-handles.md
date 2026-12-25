# v6/review-fixes-handles

Base `origin/v6/fix-3208-lease-once` at `15992ab07`. Scope after the owner's reduction: H1, M1 to M5 of pr-3147, plus the L5 text corrections.
Dropped, not in the branch: L1, L2, L3, L4, L6, L7, L9. The work that existed for L1 to L4 and L6 (uncommitted, never compiled) is kept as
`v6-review-fixes-handles-dropped-lows.patch` next to this file. It is one patch with the first drafts of H1 and M1 to M4, so it is for reading, not for applying.

"Before" below is `15992ab07` with only the new tests added (net10.0): 27 of 38 failed. The 11 that passed there are guards for
behaviour that must not change. "After": all pass.

## H1 – fixed
- Cause: an ordinary commit inside a handle's call starts the automatic checkpoint. `LockService.TryEnterExclusive` saw no transaction
  lease of this *thread* and waited in the gate, which refused with `TransactionWaitRefusedException`. `TryCheckpoint` treated every exception as a
  failed checkpoint and stopped the engine.
- Change, barrier 1: `TryEnterExclusive` answers false while a handle that holds a lease executes a call on this thread.
- Change, barrier 2: `WalIndexService.TryCheckpoint` does not stop the engine for an exception out of the wait for exclusive access. Nothing is locked or written by
  then. That covers the refusal, `ThreadInterruptedException`, `ObjectDisposedException` of a close and `LockRecursionException`.
- Other ways into `StopAfterCheckpointFailure` that I read and left: a recorded write failure (`RequireNoWriteFailure`), the repair of an opted-out fence (a real sync failure),
  the structural fence, and everything after the locks.
- Tests: `TransactionHandleNestedCalls_Tests`: `Automatic_checkpoint_...` (ordinary and nested handle, with reopen), `Explicit_checkpoint_...`, `Checkpoint_whose_wait_for_transactions_is_interrupted_...`.
- Not changed: an interrupted wait still reaches the caller of a commit whose data is already saved. That belongs to the interrupts branch.

## M1 – fixed
- Cause: a nested call is a new reader and queued behind a waiting writer, which waits for the handle around that call.
- Change: `TransactionGate` lets it pass a *waiting* (never an active) writer while a handle on this thread holds a lease older than that wait.
- Why the writer cannot be kept out for good: only a handle whose own lease was taken before the wait began lets others pass. That set is fixed and only shrinks. A handle begun
  during the wait lets nobody pass, so handles cannot hand the privilege on; once the old handles' calls have returned, nothing passes.
- Tests: `Nested_call_passes_a_writer_...` (read, write), `Handle_begun_while_a_writer_waits_lets_no_other_call_pass`.

## M2 – fixed
- Cause: one `TransactionWaitBudget` per thread; a nested call joined the outer one whatever its database.
- Change: a budget names its database (the lock service in Direct, the mutex name in Shared) and a wait uses the innermost budget of its own database.
- Tests: `TransactionWaitBudgetDatabase_Tests`: outer Shared call, Shared handle, Direct handle, with a nested call on another database; the same database still joins
  (Direct through a second connection, Shared through the same one, because Shared refuses a nested call on a second connection). No fixed waits: the outer budget is spent with the test hook.

## M3 – fixed
- `Rollback()` returns quietly for `Failed` and `RolledBack`, throws for `Committed` and `Indeterminate`.
- Tests: `TransactionHandleRepeatedRollback_Tests`; `Indeterminate` in `TransactionHandleGroupCommit_Tests`.

## M4 – fixed
- Change: a step of a query of the handle runs inside the handle's executing call, on that thread, while the call is in client code: before or after the engine, or between two input documents.
  The engine asks for input only between complete documents (read in Insert, Update, Upsert, Delete).
- No case found where a nested read sees half-written state. Engine callbacks in the middle of an operation (caller stream, `ReadTransform`) stay refused.
- A nested query over the collection that the statement writes sees the documents written so far, exactly like `BeginTrans` (test compares both, with index check).
  An insert that reads its own growing collection can therefore run without end, also as with `BeginTrans`. Documented, with `ToList()`.
- Still refused inside a call: another thread, `INTO`, `FOR UPDATE`, writes, `Commit`, `Dispose`, and also `FindById`, `Count` and `ExecuteReader()` of the handle. `BeginTrans` allows the last three. The message names `ToList()`.
- A nested read that fails ends the handle, also when the caller's sequence swallows the error; otherwise `InsertBulk` could leave its first batches in a usable handle.
- Tests: `TransactionHandleOwnQueryInput_Tests`.

## M5 – documented
- Row in `docs/migration-v6.md`, section in `docs/release-notes.md`. The limit is unchanged.
- L5 along with it: calls behind a Shared handle and the forgotten `db` read, readers must be disposed before commit, the handle API is no longer future work, `NotSupportedException` instead of the internal type.

Decision O-05 in `docs/v6-decisions.md` (M3 and M4) is marked as an orchestrator decision. No earlier decision is contradicted.

## Test runs
- net10.0 full suite, Linux: 9454 passed, 0 failed, 24 skipped. Run before the last two edits: an XML doc comment and the overlap test below.
- Hosted, `TransactionHandle*`, `TransactionWaitBudget*`, `Issue2814*` (outside .NET Framework also `*Checkpoint_Tests`, `SharedMutexHandoff`), throwaway branch deleted:
  Windows net8.0 503 passed (first push); Windows net481 297 passed and macOS net10.0 503 passed (final code).
- Native AOT net8.0, `TransactionHandle*` and `TransactionWaitBudget*`: win-x64 3 failures, all `Thread.Interrupt` and listed, one of them new in this branch;
  linux-x64 every failure is the refusal of Shared connections.
- The first net481 job was green without running a test (`dotnet test` finds none there); the second used the xunit console and found one failure, in the new test
  `Another_thread_cannot_read_on_...`: `Task.Run(...).Result` may run inline. It uses a thread now. macOS got no runner twice.
- Guards: check_contracts, check_coverage_regression, check_fault_points, check_reachability, check-csharp-size, check-handle-inventory pass.

## Merge notes
- `v6/review-fixes-close`: conflicts in `WalIndexService.Checkpoint.cs` (both add a parameter to `TryCheckpointCore`; keep both, and the call through `TryEnterExclusive(readerWait, ...)`) and at the end of the interrupt block of `known-aot-differences.tsv` (keep both lines).
- `origin/v6/perf-sourcegen`: two new conflicts, `LiteTransaction.Query` (keep `_calls.BeforeQuery(query)` and `_readers.Add` returning the reader, with its `fields` argument) and `TransactionGate.Wait` (keep `HasExecutingReader`, with its timestamp arithmetic).
- `v6/review-fixes-interrupts` had no commits when this was checked; it changes the locks of `TransactionGate` and `LockService` too.

- net8.0 full suite, hosted Linux, final code (`eb4ce0ddd`): 9454 passed, 0 failed, 24 skipped, in three jobs that together cover all 9478 tests. Hosted because the local run waited two hours for a build lock and never started. These three jobs used one long session each (7000 s instead of the 300 s of `tests.runsettings`; the limit per test was unchanged).
- net10.0 full suite, hosted Linux, final code, normal CI limits (300 s per session): 9476 cases, 9451 passed, 24 skipped, 1 failed
  (`Review2_hnswc_asymmetric_fixture_endpoint_delete_...`: HTTP 503 while downloading its fixture; it passed in the two earlier full runs).
