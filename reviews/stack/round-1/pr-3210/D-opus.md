# PR 3210, area D (whole diff in file order; do the tests prove what they claim) - opus

Head = top = 15992ab07 (one set of line numbers). Result: 0 critical, 0 high, 0 medium, 2 low.

## 1. low - The new rule about interrupted locks is not followed where a transaction lease is returned and where a handle call ends: the lease stays taken, and Dispose waits for ever

`LiteDB/Engine/Services/TransactionGate.cs:78` (`ExitReadLock`, called by `ReturnLease`,
`LiteDB/Engine/Services/TransactionMonitor.Calls.cs:127`) and
`LiteDB/Engine/Structures/HandleCallLifetime.cs:45` (`HandleOperationRegistry.Exit`).

`docs/rules/storage-ownership.md:50`, new in this PR, says that a lock in a `finally` must be taken with
`UninterruptedLock` if somebody waits for what it protects. f4606634d did that for the pool, the collection lock, the
commit group and the Shared use lock. These two places release something others wait for, and still use an ordinary `lock`.

- Lease. Steps: a thread with a pending `Thread.Interrupt()` closes a reader while another thread is inside the gate's
  lock. Wrong: `reader.Dispose()` throws `ThreadInterruptedException` and the lease is never given back
  (`TransactionsCount` stays 1). `TryReturn` has already marked it as returned, so nothing can return it later.
  An exclusive operation (Rebuild, a checkpoint that resets the log) cannot get in until the host closes (traced).
  Expected: 0 leases, interrupt raised again.
- Handle call. Steps: the same interrupt while a call of a transaction handle ends and another thread is inside the
  registry's lock. Wrong: the call stays registered, and `engine.Dispose()` does not return (`Drain` has no time limit).
  Expected: Dispose returns.

Evidence: `/tmp/litedb-proto/reviews/stack/round-1/pr-3210/D-opus-repro.cs`, copied to `LiteDB.Tests/Issues`, net8.0:
P2 fails with "Expected 0, Actual 1", P3 with "engine.Dispose does not return" after 15 s. Both tests hold the lock for
300 ms by reflection. In a real program the lock is held only for microseconds and the interrupt has to meet exactly
that, hence low. Both locks were interruptible before this PR too; new are the rule and the claim that these ends are safe.

Confidence: reproduced (with the lock held by the test).
Fix: take both locks with `UninterruptedLock` (also the inner one in `HandleCallLifetime.Exit`), and add the two cases
to `Issue3208Interrupt_Tests`. `CollectionLock.Exit` and `WalIndexService.UnpinSnapshot` have the same form (read only, not run).

## 2. low - The fault-point registry names a test that does not do what the entry says

`.github/safety/fault-points.json:2967` (`BeforeOpen`) says that `Issue3208LateOpen_Tests` "interrupts the opening
thread". No test in that class does. The one that does is
`Issue3208Interrupt_Tests.An_interrupted_open_does_not_keep_Dispose_waiting` (`LiteDB.Tests/Issues/Issue3208Interrupt_Tests.cs:29`).
Wrong result: whoever looks for the proof of that case does not find it in the class named.
Confidence: traced. Fix: name `Issue3208Interrupt_Tests` for that part.

## Already gone at the top

Nothing (head and top are the same commit).

## Do the tests fail when the behaviour breaks?

net8.0, Debug, Linux. Unchanged code: all 132 `Issue3208*` tests pass, and the 3 `close_threshold` cases. The one run
with all `Issue3212` tests hit my 110 s limit after 170 passes and no failure, so not every `Issue3212` test ran unchanged.

I put 34 single product changes behind a switch and ran the test meant to catch each one. 30 were caught by it, among them:
no `IsLogEmpty` under the writer lock, no wait for a running sync or open, six uses of `UninterruptedLock` replaced by an
ordinary lock, no `AbandonReader`, transactions ended one by one, no cut-off check before the commit, lease returned
before the rollback, `Commit` not refused after a Dispose, no stop after a failed rollback, no `EnterAcquiring`, turn
taken before the mutex, ordinary transactions not ended before the wait for handle calls.
The file-free check of `Closing_the_last_database_ends_its_running_query_and_releases_the_file` works on Linux too.

The other 4 were not caught by the test I had matched to them; why I do not report them:
- `ReturnLease` ignores `TryReturn`: `A_registration_that_a_dispose_overtakes...` passes, because a running call is
  only cut off and returns its lease once anyway. `A_transaction_inside_an_exclusive_operation_returns_no_lease` catches it.
- `TransactionMonitor.Dispose` ends the transactions one by one, and a rollback on a closed engine: a second check
  refuses the commit or the write in both cases, so the promised result still holds.
- The disposed-facade answer (137): `Every_use_of_a_disposed_database...` passes without it, but 26 other tests fail.

The random model test (`Issue3208Model_Tests`) caught none of five narrow changes in its 3 seconds. The named tests catch them.

I also checked what each member of a disposed Direct `LiteDatabase` answers, with and without another open database of the
file: 137 for all twelve (pragma properties, `Pragma`, `Execute`, `Commit`, `Rollback`, `Rebuild`, names, ...), as D-38(a) says.

## Read

The full diff except the content of `Issue3206_Tests.cs` (#3207): workflows and scripts, fuzz, repro 2586, tests, tools,
registries, docs, product code. Around it: transaction monitor, service, lease, gate and registry, lock service, commit group,
disk service, stream pool, WAL checkpoint, engine state, open/close, Direct host, transaction handles, Shared engine.

## Not read / not checked

- `Issue3206_Tests.cs` (out of scope); only run together with one of the changes above.
- Windows, macOS, .NET Framework, net10.0 and AOT were not run. I read the platform conditions only.
- The product changes were not tried on the tests changed in `Engine/TransactionHandleClose*` or on the fuzz target and repro.
- Not reproduced, not reported: `EnsureWriteAllowed` in `Checkpoint`, `Rebuild` and `Pragma(set)` reads a thread slot that the
  close disposes. An `ObjectDisposedException` instead of 137 looks possible if the whole close falls between two statements.
