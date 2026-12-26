# Review r3-2: 0fcac9cf..614a4fe4 (#2821, remaining part)

## Findings caused by the range
None (critical 0, high 0, medium 0, low 0).

## Already in the base: cause of the `InterruptStress_Tests.Shared_one_file` hang (reproduced, cause proven)
**An interrupt while the writer request is retired leaks the main mutex (Shared one-file).** Would be high for programs that
use Thread.Interrupt; not introduced or changed by this range.

- Where: `LiteDB/Client/Shared/SharedWriterRequests.cs:200` (`Retire`: `_renewal?.Dispose()`), called from the `using` in
  `LiteDB/Client/Shared/SharedEngine.OneFile.cs` `AcquirePin`; by reading, the `using (this.RequestMappedTurn())` in
  `SharedEngine.Waiters.cs` `EnterOwner` has the same hole (not seen in the instrumented run).
- Steps: (1) a write in Shared one-file mode publishes its request, which has a 25 ms renewal Timer. (2) `AcquireTenure`
  returns a pin whose holder thread owns the main mutex, with one operation counted. (3) Leaving the `using` calls
  `Timer.Dispose()`, which takes the runtime's timer-queue lock. When that lock is contended (loaded machine) and the thread is
  interrupted, it throws ThreadInterruptedException. (4) The exception replaces `return pin`: nobody published the pin and nobody
  calls `Exit`/`RequestRelease`. `WaitForEnd` sees `_operations == 1` and a live owner, so the mutex stays held as long as the
  interrupted thread lives.
- Wrong result: every other call on the file waits for the mutex until its TIMEOUT (60 s), longer than the test's 20 s bound.
  Expected: the call ends with the interrupt and holds nothing.
- `Retire` also skips clearing the ticket, so the renewal timer keeps running.
- Evidence (net10.0, five copies of the test at once, 5 s of interrupts each, loaded 4-core machine):
  - range head: 3 hangs in 39 runs; head with logging at the leak: 4 hangs in 34 runs and 4 leaks, the same 4 database files,
    all with the stack Timer.Dispose < Retire < Exit < Lease.Dispose < AcquirePin.
  - base 0fcac9cf: 1 hang in 117 runs. No logging there, so the same cause is inferred from the same code and the stack dump.
  - The counts are too small, and the load too uneven, to compare the rates of base and head.
- Can the range cause it? No path found. The commit's success with the interrupt handed back happens after the pin was acquired
  and published; the release path from there uses uninterruptible waits, and a stopped core is found by `StorageUncertain`
  (SharedEngine.cs:268), not by the exception. The file with the defect is not in the diff.
- Fix: `UninterruptedLock.Finish(() => _renewal?.Dispose())` in `Retire`. As a second defence, `AcquirePin` and `EnterOwner`
  should give back what they acquired when leaving the `using` throws.
- With only that line in `Retire` changed (head plus my logging): 260 runs, 0 hangs, 0 leaks. The machine was less loaded for at least
  part of that run (more runs in less time), so this supports the fix but is not a like-for-like comparison.
- It breaks the rule in docs/rules/storage-ownership.md that an interrupt leaves no lock, pin or mutex behind (D-39). The
  existing stress test meets it only rarely; a deterministic test is still missing.

## Checked and found guarded
- Group commit: checkpoint sync versus own failed sync, in both orders; the outstanding-journal branch of BeginHeaderJournal, which
  skips the name sync, needs a log without checksums, where there is no commit group.
- Stopped core after a successful Commit in Shared mode; index migration at open; rebuild (its explicit Checkpoint still throws).
- Dispose during a failing checkpoint: WriteFailure recorded, so the close does not retry on the failed handle.

## Read
The LiteDB part of the diff, the release notes, migration and group-commit changes, the new tests, the checkpoint, WAL write, commit
group, close and state code, Shared pin, owner, turnstile, lock file, writer request and mapped writer.
## Not read or checked
The repro project and the .github/safety files; validation.md and safety-evidence.md; v6-decisions.md only by search, data-safety.md and
storage-ownership.md in part; Windows and macOS; real devices; net8.0 (all runs were net10.0).
Tests run: the range's Issue2821*, GroupCommitFailedCheckpoint and SharedOneFileGroupDowngrade tests passed (106, net10.0), on the head
plus my logging and the one-line fix above, not on the untouched head.
