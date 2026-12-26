# Review round 6 of PR 3232, shared mode and concurrency

Reviewed: the six commits `aab53fe11...7d9441da3`. .NET 10, Linux x64.
Verdict: **0 high, 1 medium, 10 low.** The three medium findings of round 5 are fixed. No case of lost or damaged data was found.

## Reruns
108 of the 115 selected tests of rounds 2 to 5 pass. The other seven are explained:
- `E_vector_delete_ahead(True)`: the documented `TopKNear` limit.
- `A_captured_group...(captured: False)`: this control holds the device call, which the checkpoint now waits for.
- `B_input_waits_for_reader`, Shared, 2 cases: as in round 5.
- `D_come_and_go`, 2 cases: a read behind a Rebuild gets ENGINE_DISPOSED, as `Issue2965_Tests` expects.
- `A_idle_owner(shared, handle)`: a race in the test, not a regression: it failed 4 of 14 times here and 3 of 14 on aab53fe11. The Rebuild sometimes runs to its end beside the Dispose; the data is right.

The random power loss model of round 5 ran 7,500 times (reviewer): nothing lost, no hang. The wait of the checkpoint costs nothing measurable (reviewer, short runs on a shared machine).

## Medium
**M1. Two accounts that create their first databases in a new directory at the same moment: one is refused.** New with 46871be96. `AdmissionDirectory.cs:107, 134`
- `mayRetry` now looks at the directory after the refused attempt. If the other account has given it its rights and created its lock file by then, it is no longer empty, and there is no second attempt.
- Two real accounts: 29 of 1200 creations refused, 0 of 1200 with the fix. Opening again works.
- Fix: when an entry is seen after a refusal, make one more attempt.

## Low, fixed by the trial patch
1. Two-file Shared, callback of a retained read after a stopped core: the next query, `BeginTrans` or `Pragma` waits the whole TIMEOUT (60 s measured), because `OpenDatabase` does not call `RefuseBesideStoppedRead`. It needs a disk error, the old mode and this nesting. One reviewer rated it medium because the call seemed to hang for good; it does not.
2. One-file: a nested write in a callback after a Dispose now throws `LiteException` "already disposed", not `ObjectDisposedException` as `release-notes.md:208-211` says. New with 7d9441da3.
3. `DirectProcessHost.cs:334`: a late Dispose of a facade that was already released refuses the Rebuild of another facade. New with 701ea53d8.
4. `BeginTrans` in such a callback waits the whole TIMEOUT when another connection waits in `BeginTrans` (reviewer). The patch covers it after a stop, not on a healthy connection, which is older.

`trial-fixes/all-four.patch` (8 lines added, 2 removed) holds M1 and lows 1 to 4. With it 222 of 222 tests of the area pass, and the account race has no refusal.

## Low, open
5. The advised `chmod 660 'x.db'*` also hits the directory `x.db-readers` of the two-file mode, and then opens are refused (reviewer). Use `chmod ug+rwX`. Also in `docs/shared-mode-safety.md:253`.
6. If a `path-*.lock` file itself is closed, the advice names the directory, whose rights are already right (reviewer; `SharedLockFile.cs:270`).
7. `AesStream.Read`: a close can also give `EndOfStreamException`, which reads like a cut file (reviewer, on the bare stream only; 0 of 800 engine runs). Also check `_disposed` when fewer bytes came back.
8. A refused Rebuild inside a callback ends a healthy one-file connection's tenure, and the next nested write is refused (reproduced; older cause, `SharedEngine.Maintenance.cs:40`).
9. Nested calls that still wait on a healthy connection, over 12 s: `BeginHandle` inside a callback of the connection's own ForUpdate result, and a nested call when another thread than the opener reads the result (reviewer; older).
10. Untested (mutations by the reviewers): the refusal at `WalIndexService.Checkpoint.cs:233`; the order in `LiteEngine.Dispose` (`RevD_Tests.Disposing_the_engine_refuses_its_rebuild` covers it); the `InRetainedRead`/`CanWaitFor` checks in Handles, Readers and Transactions.

## Not checked
Windows, macOS, ARM64, .NET 8, .NET Framework, Native AOT, a real failing disk, network drives, full suites.

# Short check of the fixes, head 0e4b26ac9 (three commits)
**Nothing found. No open finding above low in this area.** Checked by the lead alone, .NET 10, Linux x64; no reviewers.
- M1: 0 of 1200 creations by two real accounts refused (29 of 1200 before).
- 485 of 487 tests of the area pass, the round 6 repros among them. The other two are `ReviewC6_Tests.After_a_stop(Two and TwoPinned, "begin", stop: False)`: that test begins a transaction in a callback and never ends it, so the next call reports the lost transaction. The TwoPinned one failed the same way in round 6.
- Refused Rebuild (`SharedEngine.Maintenance.cs`): every failure before `Close()` leaves the core as it was; `RunClose` sets `Disposed` before anything is torn down, and a failed reopen closes its new state too, so `IsOpen` is false in all later failures. A failure after the core came back still ends the tenure (`rebuilt`). New test `ReopenFails_Tests`: after a Rebuild that fails behind the close, a peer and the same connection go on with all documents.
- `BeginHandle` inside a retained read is refused only where it waited before.
- Open and known, for #3226: the two waits on a healthy connection from low 9 and low 4.
Not checked: Windows, macOS, .NET Framework (hosted CI), and the advice text on macOS.
