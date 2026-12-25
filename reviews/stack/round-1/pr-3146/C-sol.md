# PR #3146 focus C review

## Summary

- Base 77713876f; PR head d1492819f; final stack bce0a5431.
- Two medium findings and one low diagnostic finding; no critical/high findings confirmed in this focus area.
- Head validation: 79/79 passed. Top validation: 17/17 passed. No skips. Startup refusal reproduced at both revisions.
- Windows finding is traced; no Windows execution was available. Diagnostic attribution reproduced with real native locks and modeled dead-slot state at the top.

## Findings

### C1 — Default Shared constructors time out after five seconds behind a valid transaction

- Severity: medium.
- Where at PR head: `LiteDB/Client/Shared/SharedProtocolDefaults.cs:10`, `LiteDB/Client/Shared/SharedMemoryAuthority.cs:28,231-234`, `LiteDB/Client/Shared/SharedMemoryReaderTable.cs:127-129`.
- Where at stack top: `LiteDB/Client/Shared/SharedMemoryAuthority.cs:28,247-253`; `LiteDB/Client/Shared/SharedMemoryReaderTable.cs:142-144` uses `current.ValidationRemaining` as at the head.
- Steps: Process A opens a qualified local file with ordinary `connection=shared`, starts `BeginTrans`, and does legitimate work for longer than five seconds (within the default 60-second database timeout). During that interval process B constructs its own ordinary Shared connection. No storage fault, dead process or incompatible setting is needed.
- Actual: B throws `IOException("Protected Shared storage validation timed out.")` after five seconds. The constructor newly attaches to ABI-2, claims a slot, starts a hard-coded five-second validation deadline, and must acquire main for validation. A's valid transaction retains main, so B cannot finish validation. Neither the persisted database `TIMEOUT` nor an application timeout can extend this startup budget.
- Expected: a valid 5.0.21 Shared application should be able to start a second participant beside a normal transaction, with contention governed by its database wait policy rather than a new fixed five-second constructor refusal. At least make this new startup limit configurable and document the retry requirement in the migration guide.
- Evidence: traced `SharedEngine` constructor -> `SharedParticipantRegistry.Attach` -> `SharedMemoryReaderTable.Open` -> `SharedMemoryAuthority.Open` (new live participant: `_validationDeadline = now + ValidationLimit`) -> `Requests.Enter(RefuseExpiredValidation)` -> protected validation/main acquisition with remaining deadline. `SharedMutexPin.ShouldEnd` refuses to hand off while `_holds > 0`, which correctly protects the live transaction, but makes this timeout unavoidable. Existing `SharedWriterTenureAttachLimit_Tests` explicitly demonstrates the five-second failure with explicit opt-in; making that protocol the default exposes it to unchanged callers. Default-versus-legacy process repro executed at d1492819f: the default child failed after 5038 ms with the stated IOException; the explicit-legacy child opened after 22 ms under the same held-transaction setup.
- Compatibility control: `git show v5.0.21:LiteDB/Client/Shared/SharedEngine.cs` shows the constructor only creates the named mutex; the first operation waits with `_mutex.WaitOne()` without this five-second deadline. The PR's technical ownership document states the five-second bound, but the default-selection migration notes and top migration guide do not warn that an ordinary valid transaction can now abort a second process's startup. This is a compatibility finding about applying that opt-in protocol limit by default, not a defect in the single-budget accounting.
- Confidence: reproduced at PR head and stack top.
- Proposed fix: retain the single combined deadline but derive it from a supported opening timeout (or defer protected initialization to the first operation), and surface a contention timeout callers can distinguish and retry. Add a default Shared regression in which the first participant commits after six seconds and the second successfully opens and reads the commit.

### C2 — Windows wake-event permissions can refuse otherwise compatible Shared service accounts

- Severity: medium.
- Where at PR head and stack top: `LiteDB/Client/Shared/SharedWakeSignal.cs:23-27` (identical implementation).
- Steps: two Windows x64/.NET 8+ services in session 0 use different service accounts, both with read/write access to the database directory and sidecars. Account A opens the database first with default Shared coordination. Its token's default DACL grants event access to A/SYSTEM/Administrators but not service account B (an ordinary Windows service-account configuration). B then opens the same file with default Shared coordination. The same issue is reachable by running an application under another account in the same interactive session.
- Actual: B is refused with `UnauthorizedAccessException` when it opens A's named wake event, although database admission, data/sidecar permissions, and the world-accessible Shared mutex permit the participant. A read-only default opener's permission fallback cannot help: changing to legacy then conflicts with A's mapped family. The database is unavailable to this valid peer.
- Expected: a best-effort wake hint must not add an incompatible account-access requirement to Shared mode. Preserve the existing cross-account access contract of `SharedMutexFactory` (and 5.0.21 Framework's explicit WorldSid FullControl mutex).
- Evidence: `SharedMemoryAuthority.Open` creates a map for each attaching process with the persisted authority UUID -> `SharedMemoryMap` constructor calls `SharedWakeSignal.Open(authority)` -> Windows constructor unconditionally calls `new EventWaitHandle(false, AutoReset, "LiteDB.Shared.Wake." + UUID)` with no security descriptor. Every service in the same OS session addresses the same event. `SharedMutexFactory.WindowsMutex.Create` deliberately supplies `D:(A;;GA;;;WD)` to its named mutex, but no equivalent event setup exists and no denied-event fallback is caught. [Microsoft's synchronization-object security documentation](https://learn.microsoft.com/en-us/windows/win32/sync/synchronization-object-security-and-access-rights) specifies that a missing explicit descriptor uses the creator token's default DACL; [the EventWaitHandle constructor documentation](https://learn.microsoft.com/en-us/dotnet/api/system.threading.eventwaithandle.-ctor) specifies `UnauthorizedAccessException` when the caller lacks access to the existing event. The [.NET 8 Windows implementation](https://raw.githubusercontent.com/dotnet/runtime/v8.0.0/src/libraries/System.Private.CoreLib/src/System/Threading/EventWaitHandle.Windows.cs) calls `CreateEventEx(IntPtr.Zero, ...)` and requires both `SYNCHRONIZE` and `EVENT_MODIFY_STATE`, confirming that it supplies no cross-account descriptor. The current native wake tests open both handles as the same account.
- Confidence: traced; not executed on Windows (this workstation is Linux).
- Proposed fix: create/open wake events with an explicit cross-account ACL appropriate to the existing Shared participants, or fall back to bounded polling when a wake hint cannot be shared. Qualify an actual two-account session-0 attach, including a read-only peer. A global event name would also restore wake hints across service/interactive sessions; the current local name only affects latency across sessions because waits are bounded.

### C3 — WAL-held warning can identify a dead process instead of the live reader

- Severity: low.
- Where at PR head and stack top: `LiteDB/Client/Shared/SharedWalReport.cs:83-94` (identical implementation).
- Steps: two reader processes hold the same snapshot version in increasing slot order. Kill the lower-slot reader while the other stays open. Keep writing until the WAL reaches the warning threshold, without attaching a new participant to reclaim that dead slot.
- Actual: event 4 `WalHeldByReader.processId` names the dead reader. It can keep doing so on every later warning although the higher-slot live process is what prevents truncation. An operator investigating the reported PID finds no such process (or an unrelated process if the PID was reused).
- Expected: identify a live reader holding that snapshot, or report 0 when attribution cannot be established.
- Evidence: a killed process releases the native liveness byte but leaves its Ready word, PID and generation publication in the map. The safety scan in `SharedMemoryReaderTable.Scan` explicitly skips it via `authority.Locks.IsLive(process)` and never clears those bytes. `SharedWalReport.Holder` separately walks the same blocks but tests only Ready and packed version: it returns the first matching block's PID without testing liveness or authority/incarnation. Thus the live reader supplies the retained version to the safety scan, while the stale dead block supplies the diagnostic PID. The top-stack native-lock/state reproduction confirms that the safety scan retains the live version while Holder returns the dead slot: `dead PID=12345, live PID=54321, reported PID=12345`. It takes both native slots, publishes matching generations, then releases only the lower slot's native locks while preserving its map bytes, modeling the persistent map state after process death.
- Confidence: reproduced in a native-lock/state model at bce0a5431; traced through the real process-death path and unchanged PR-head code.
- Proposed fix: check native slot liveness and the active authority/incarnation when attributing the reader, recheck the record before reporting, and return 0 if attribution is uncertain. Add a warning test with a dead lower slot and a live higher slot on the same version.

## Already gone at the top

- `SharedMutexPin.AcquireTenure` starts its long-lived holder with `holder.Start()` at the PR head (`SharedMutexPin.cs:138`), capturing the initiating caller's ExecutionContext/AsyncLocal graph; stack top uses `SharedBackground.Start(holder)` to suppress that flow.

## Validation

| Revision | Filter | Result |
| --- | --- | --- |
| d1492819f + scratch repro | SharedOneFileDefault, SharedOneFileLegacyConversion, SharedOfflineUpgrade | 79 passed, 0 failed, 0 skipped; 54.0217 s |
| bce0a5431 + scratch repro | SharedOneFileDefaultCReview_Tests, SharedOneFileDefault_Tests, SharedOneFileDefaultAvailability_Tests | 17 passed, 0 failed, 0 skipped; 10.8357 s |
| bce0a5431 + diagnostic repro | Diagnostic_can_report_a_dead_slot | 1 passed, 0 failed, 0 skipped; 2.2688 s |

Linux x64; actual .NET 8.0.30; Release; `TestingEnabled=true`; `tests.runsettings`. Every build/test went through `flock -o /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 dotnet test ... -c Release -f net8.0 -p:TestingEnabled=true --settings tests.runsettings --filter ... --logger 'console;verbosity=detailed'`. Tests assert the observed defects, so a passing repro is not a fixed-after claim.

C1 process output at head: `failed 5038 IOException: Protected Shared storage validation timed out.` versus legacy `opened 22`. At top: `failed 5041 IOException: Protected Shared storage validation timed out.` versus legacy `opened 31` (milliseconds). Focused controls cover indexed default opens, read-only fallback, genuine 5.0.21 leftover-WAL conversion, offline remnant retirement, and retry/preservation cases.

Evidence files alongside this report: `C-sol-tests.log`, `C-sol-top-tests.log`, `C-sol-top-diagnostic-tests.log`, `C-sol-repro.patch` (child harness), `C-sol-repro-test.cs` (head process repro), `C-sol-top-repro-test.cs` (top process and diagnostic repros). Two preliminary builds caught scratch-helper compile errors (`CS0136` local-name collision; `CS0221` constant conversion); both were corrected before successful runs (`C-sol-build-scratch-error.log`, `C-sol-diagnostic-scratch-error.log`).

Main review checkout is restored and generated bin/obj directories are removed. The isolated top checkout was restored and removed after validation. Reproduction sources and logs remain alongside this report.

## Coverage and limitations

Read the reviewer brief, supplied working rules, repository development/workflow/validation/data-safety/compatibility guidance, and the decision register from the stack top (absent at the PR head). Reviewed the production diff and surrounding Shared admission, defaults/settings, reader/transaction, tenure/request/wake, diagnostics, checkpoint/conversion, maintenance/rebuild, and final-close paths; corresponding migration/deployment documents; relevant default, read-only, legacy conversion, offline upgrade, qualification, transaction and diagnostic tests; Windows/ARM qualification scripts/workflows; and historical v5.0.21 Shared constructor/operation code. Checked retained findings against bce0a5431.

Did not exhaustively read every changed test, registry/ledger JSON, fuzz/benchmark implementation, or unrelated test-only adjustment in this 381-file PR. Did not run the full suite, benchmarks, stress campaigns, actual 5.0.21 binaries, Windows/macOS/ARM64/32-bit/.NET Framework processes, or hosted CI. Local passing tests establish only the named Linux/.NET 8 paths; they do not establish platform or device-power-loss qualification. No external writes, pushes, PR/issue edits, CI dispatches or subagents.
