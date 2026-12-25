# v6/review-fixes-interrupts

Base `origin/v6/fix-3208-lease-once` at `15992ab07`. Scope: findings 3 to 9 of pr-3210 and issue #3218. The rule and the decisions are the orchestrator's
and the implementing agent's (D-39), not the owner's. Every wait of `LiteDB/Engine` and `LiteDB/Client` with its decision:
`/tmp/litedb-proto/phases/fix-interrupts.md`.

"Before" is `15992ab07` with the new tests and only the test hook `UninterruptedLock.EntryInterrupted` added (net8.0). "After": all pass.

## What was changed
- One helper, `UninterruptedLock`: monitor and reader-writer lock, `WaitUntil` for `Monitor.Wait`, `Wait`/`Set`/`Release` for events and semaphores, `Finish` for the rest,
  `HandBack` for handlers that end every exception. The thread always gets its interrupt back. No allocation and no added atomic on the page paths: a free monitor is taken with `Monitor.TryEnter`.
- It replaces four hand-written loops of the same kind (`DirectProcessHost`, `DisposeElection`, `StreamPool`, `TransactionHandles`).

| Finding | Cause and change | Test | Before |
| --- | --- | --- | --- |
| 3 | A release of the Shared call threw at `_useLock` before it closed the engine or gave the mutex back. The releases finish. | `A_commit_closes_the_engine_of_the_call`, `A_call_gives_the_mutex_back` | an acknowledged write of the other connection is lost; the other connection waits (20 s bound) |
| 4 | The publication of a loaded page threw. Both ways out of a load finish. | `A_page_that_was_read_does_not_stay_in_state_loading` (2) | 1 loading page |
| 5 | Each step of a release takes its lock uninterrupted. | `A_reader_returns_its_lease_and_its_pin` (2), `A_handle_call_ends_so_that_Dispose_returns` | 1 lease, 1 pin, 1 call left |
| 6 | The end of an open threw at the process lock. | `A_failed_open_lets_the_next_open_of_the_file_go_on`, `An_open_publishes_its_engine_so_that_somebody_closes_it` | the next open waits (20 s bound); the file stays open |
| 7 | A snapshot that failed before its pin released pin 0, which hid the interrupt and kept the lock. It releases only a pin that it has. | `A_statement_that_fails_before_its_pin_leaves_no_collection_locked` | lock timeout |
| 8 | The waits of a close finish. | `Dispose_waits_for_the_teardown_on_another_thread` | `Dispose` returns at once |
| 9 | A commit, rollback or checkpoint that has begun finishes. | `A_commit_finishes`, `A_rollback_finishes` (3), `A_checkpoint_opens_the_transaction_gate_again` | the engine is closed for everybody |
| commit with a checkpoint that waits (orchestrator, D-38c) | `LockService.TryEnterExclusive` answers "not now" to an interrupt and hands it back. | `A_commit_succeeds_when_its_checkpoint_waits_for_a_reader` | the engine is closed for everybody |
| #3218 | The holder thread went on waiting for a caller that gave up. The caller withdraws the request (`SharedMutexOwner.Withdraw`, `SharedMutexPin._givenUp`); a mutex taken meanwhile goes back. | `A_waiter_that_gives_up_does_not_take_the_mutex` (6 rows) | 4 of 6 rows wait for ever; two-file `insert` and one-file `transaction` pass there too |
| found by the hosted Windows run | `FileStream` waits for overlapped I/O of the log (net8.0+, durable) like for a lock; an interrupt ended a header journal, a cleared slot or an encrypted block halfway. `WalFileStream` waits in the system. | `An_interrupt_does_not_break_a_write_to_a_file` (2) | hosted Windows net8.0, encrypted row: the engine is closed for everybody, stack in `RandomAccess.WriteSyncUsingAsyncHandle`. The plain row passes without the fix too; there `InterruptStress_Tests.Direct` failed once each on net8.0 and net10.0, and passed once |
| found by the hosted net481 run | .NET Framework: an interrupt ended the first load of `System.Numerics.Vectors` in a checkpoint. `FileLoadException` is an `IOException`, so the engine stopped. The open loads these assemblies (`SpanAssemblies`). | `InterruptStress_Tests.Direct` on net481 | failed 1 of 4 runs; not reproduced on demand |
| all | | `InterruptStress_Tests`: Direct, one-file and two-file Shared, 4 s each | Direct: `KeyNotFoundException`; both Shared: a thread waits for ever |

Two old tests asserted that an interrupted release or eviction is retried; they are replaced (coverage ledger). `GroupCommitDependencyInterrupt_Tests` now expects the statement's own
error, because the wait for the predecessor's sync goes on.

## Trial merges (local only)
Two of them: first `v6/review-fixes-handles` (eb4ce0ddd) with `v6/review-fixes-close` (779c696ec), then the joined branch `v6/review-fixes` (1cb5b9044) with
`v6/review-fixes-admission` (093a53f7b) and this branch. All resolved hunks: `/tmp/litedb-proto/phases/fix-interrupts-evidence/trial-merge-1-handles-close.diff` and
`trial-merge-2-joined-admission.diff` in the same folder. The second one replaces the first.

Admission into `v6/review-fixes`: only `.github/safety/contracts.json` and `docs/AOT.md` conflict. I took the joined side to go on; that text is the integrator's matter.

This branch into the result:
- `DirectProcessHost.Attach`: take admission's version, and `using (UninterruptedLock.Enter(Gate))` in place of its `lock (Gate)`. **This matters more than before**: the admission is now taken
  before the gate, so an interrupted `lock (Gate)` would leave the admission behind for good. The waits for another host (`Monitor.Wait(Gate)`, `lock (waiting._lifecycle)`,
  `Thread.Sleep(1)` after `stale`) stay interruptible: at that point the admission is either given back or in the `finally`.
- `NativeAdmission.PathFence.cs`: take admission's version (`PathGate`); my `PathLocks` lines go away with that dictionary. Its `lock (Gates)` in `Enter` may stay, nothing has changed there yet, and so may
  `Monitor.TryEnter`, whose `finally` gives the count back; `Leave` uses `UninterruptedLock`. Keep `!(error is ThreadInterruptedException)` in the last catch filter of `EnterPathLock`,
  or an interrupt on unqualified storage reads as "no lock file possible".
- `SharedMutexOwner.cs`: `v6/review-fixes` added a check in `Send` (dev's #3216): a `ReleaseExitedOwner` whose owner has changed is not sent. It belongs into `Publish`, under the same lock, which then returns
  whether it published. The hook `BeforeTakeCommand` goes to `Run`, which is in `SharedMutexOwner.Holder.cs` here.
- `TransactionGate.cs`: the handles side (`Lease`), with `UninterruptedLock.Enter(_sync)`, also in the new `IsHeldByExecutingHandle`. `TryEnterReadLock` and `TryEnterWriteLock` keep `lock`.
- `LiteTransaction.cs`: the handles side, with its `lock (_gate)` converted, also the one in `Rollback()`. **No conflict marks `HandleReaders.cs`**: its three `lock (_gate)` need the same.
- `TransactionHandleNestedCalls_Tests.Checkpoint_whose_wait_for_transactions_is_interrupted_does_not_stop_the_engine`: an explicit `Checkpoint()` no longer throws the interrupt.
  `Assert.IsType<ThreadInterruptedException>(error)` becomes `Assert.Null(error)`. **No conflict marks this either.**
- `Issue3208Interrupt_Tests.cs`: `Stack<Stream>` from this branch, `var interrupted = false;` from the close branch.
- `WalIndexService.Checkpoint.cs` and `EngineSettings.Fingerprint.cs` merge by themselves now, with the result of the first trial.
- `coverage-ledger.json`, `known-aot-differences.tsv`, `migration-v6.md`, history of `v6-decisions.md`: both sides. In `migration-v6.md` the row "Use after `Dispose`" is the joined one.

Tests on the second result, net8.0, local, all passed: `~Interrupt`, `~Issue3208`, `~SharedLingerTicker`, `~StreamDatabaseLog` 371; `~DirectHost`, `~DirectProcessHost`, `~DirectWithoutNamedMutex`, `~PathFence`,
`~NativeAdmission`, `~UnsafeSharedStorage` 156; `~SharedMutex`, `~SharedLinger` 434; `~TransactionHandle` 310 + 39; and with the last two commits (log file on Windows) `~Checkpoint`, `~Issue2814`,
`~Issue3094` 551; `~Interrupt`, `~.Wal`, `~GroupCommit`, `~TransactionWaitBudget`, `~DirectHostAdmissionStrength` 433. The last commit `b28eb527e` merges without a conflict; `~Interrupt` ran again on that result and passed.

## Test runs of the branch
- Local, net8.0 build on the .NET 10 runtime, complete partitioned suite on `f72187386` (before the last three commits): 0 failed except the guard that asks for the .NET 8 runtime (my runtime directory held both).
- Local, net8.0 runtime: the interrupt groups, 237 passed.
- Hosted, complete suites. The head is `b28eb527e`; it differs from `38f15fa87` in product code only for netstandard2.0, and in one test for .NET Framework.
  - Run 51719986918 on `b28eb527e`: `RESULT net481 windows-latest: 7218 cases of 2945 methods, 7209 passed, 0 failed, 9 skipped`
  - Run 51703457780 on `38f15fa87`, listed methods without a result: 0 in all four:
    - `RESULT net8.0 ubuntu-latest: 9466 cases of 3950 methods, 9442 passed, 0 failed, 24 skipped`
    - `RESULT net8.0 windows-latest: 9458 cases of 3950 methods, 9418 passed, 0 failed, 40 skipped`
    - `RESULT net10.0 ubuntu-latest: 9466 cases of 3950 methods, 9442 passed, 0 failed, 24 skipped`
    - `RESULT net10.0 windows-latest: 9458 cases of 3950 methods, 9418 passed, 0 failed, 40 skipped`
    - Its net481 part is red: 13 cases on HTTP 503 of a fixture download, and `Dispose_waits_for_the_teardown_on_another_thread`, corrected in `b28eb527e` (green in the run above).
  - Run 51703463319 on `38f15fa87`, Windows, interrupt, WAL and group-commit groups: net8.0 and net10.0, 250 of 250 each.
  - Run 51702304985, Windows, `71bc527a0` with the new tests, so without the fix for the log file: net8.0 1 failed, `An_interrupt_does_not_break_a_write_to_a_file` (encrypted).
  - Run 51676770201 on `71bc527a0`, macOS, interrupt groups: `RESULT net8.0 macos-latest: 240 cases of 127 methods, 240 passed, 0 failed`. The net10.0 job was cancelled without a result.

## Not changed, and why
- Waits for another writer, a mutex, another process, an open of the same file: they stay interruptible and clean up.
- `lock (_header)` inside a statement: the statement fails and rolls back.
- Pure caches (mapper, reflection, SQL query cache, random numbers).
- `Snapshot.Dispose` and the catch filter in `DiskService.Dispose`: what could throw an interrupt there no longer does.

## Not verified
- macOS after `71bc527a0`, and net10.0 on macOS at all. The log-file change does not touch macOS code paths except the shared type check `IsPlainFile`.
- .NET Framework: whether another assembly can be loaded late inside a commit. That .NET Framework holds an interrupt back in a finally block is from knowledge of the runtime and fits what the test showed.
- net462: compiled, not run. No benchmark was run for the log file on Windows; plain frames use the same native write as before.
- Two interrupts within one long spin of `ReaderWriterLockSlim` (runtime internal).
- The release of the managed named mutex of .NET 10 under an interrupt; 
- Native AOT was not run. The new tests are listed for Windows; every one calls `Thread.Interrupt` in a way that fails the test there.
