# PR #3146, round 1: result

Base `77713876f`, head `d1492819f`, top of the stack `bce0a5431`. All eight reviewers delivered
(A, B, C, D, each Opus 5.6 and gpt-6.1-sol). Every line number below is at `bce0a5431`.

## 1. Verdict

**Highest valid severity: high.** 0 critical, 3 high, 4 medium, 10 low; no finding was rejected as a whole.
Nobody found a way to lose or damage committed data. The three high findings are about a database that can no longer be *opened*.
Findings 8, 9 and part of 12 come from later PRs (#3147, #3174) and are listed here because they exist at the top.

| # | Severity | Finding | My check |
|---|---|---|---|
| 1 | high | A moved or copied folder cannot be opened in Shared mode any more, because of the leftover `-shm` | reproduced, failing test |
| 2 | high | Opening fails after 5 s while another process is busy, also at the first start after the upgrade | reproduced (transaction); first start reproduced by two reviewers |
| 3 | high | Windows: a second account in the same session cannot open the database (wake event has no access list) | traced only, no Windows machine |
| 4 | medium | An idle process that is suspended blocks every other process | reproduced |
| 5 | medium | Unix: another account is locked out by the leftover `-shm`; a read-only account cannot read beside a live writer | reproduced with `chmod`, no real second account |
| 6 | medium | Two containers that open while a third closes wait for each other for 60 s, then one open fails | traced; reproduced by one reviewer with widened timing |
| 7 | medium (low end) | An interrupted rekey (rebuild) leaves a `-shm` that Shared refuses for ever | traced; test by one reviewer with constructed files |
| 8 | low | Moving a database right after `Dispose` and opening it in the same process fails for up to 1 s; one doc says the opposite (#3174) | reproduced |
| 9 | low | A .NET 8+ and a netstandard2.0 / .NET Framework process refuse each other without naming the remedy | reproduced |
| 10 | low | Disposing a retained result after its connection throws `ObjectDisposedException` | reproduced, failing test |
| 11 | low | The "WAL held by reader" warning can name a dead process | traced; test by one reviewer |
| 12 | low | Two behaviour changes are missing in the migration guide | reproduced |
| 13 | low | A refusal for different settings does not name the setting | reproduced |
| 14 | low | Every open Shared connection polls 50 times per second on its own thread | reproduced |
| 15 | low | The macOS and Linux ARM64 qualification runs can no longer pass | traced; reproduced by one reviewer on Linux |
| 16 | low | Five "legacy Shared" tests open the one-file protocol | confirmed in the code |
| 17 | low | The safety registry still calls the one-file protocol an unqualified opt-in | confirmed in the code |

My evidence: `Review3146Lead_Tests.cs` + `lead-tests.log` (3 of 3 fail at the top, as they should until fixed), `lead-verify-output.txt`,
`lead-probe-output.txt`, `lead-probe.cs.txt`, `lead-verify.sh.txt`. All on Linux x64, ext4.

## 2. Valid findings

### 1. High: a moved or copied folder cannot be opened in Shared mode any more

`LiteDB/Client/Shared/SharedMemoryEnvelope.cs`, `Decode` (`NamespaceHash(path, …)` check), called at `SharedMemoryAuthority.cs:325`.

- **Steps:** open `a/t.db` with `connection=shared`, insert, close, end the process. Move or copy the folder. Open `b/t.db` with `connection=shared`.
- **Wrong:** `IOException: Shared coordination database identity/namespace mismatch.` at every open, also with `ReadOnly=true`, although nobody has
  the file open. **Expected:** it opens; the data is intact.
- **Files that must be present:** exactly two: `t.db` and the `t.db-shm` that belonged to the old path. v6 leaves `t.db-shm` after closing
  (also `t.db-lock` and the folder `.litedb-admission`; those two do not matter).

  | What was moved or copied (top) | Shared open |
  |---|---|
  | whole folder moved | fails, every time |
  | whole folder copied | fails |
  | only `t.db` and `t.db-shm` | fails |
  | only `t.db` | works |
  | `t.db` renamed inside its folder, `-shm` left behind | works |
  | folder moved back to the old path | works |

- **5.0.21:** does not happen; it leaves only `t.db` after closing, and every row above works. The netstandard2.0 build of v6 (legacy protocol) works too.
  A folder that only 5.0.21 has used so far can be moved freely, also before its first v6 open. It starts after the first Shared open by v6 on
  .NET 8+ on a qualified platform.
- **What a user can do:** close every process that uses the database, then delete only `t.db-shm`. **Keep the log** (`t-log.db`), if there is one: it can hold committed
  data. I checked both cases: after deleting only `-shm` the database opens and keeps its data, also when an ended process had left a log. Without
  deleting anything, `Shared One File=false` or Direct opens the file; so does moving it back. A Direct open does not repair it for later Shared opens (C-opus).
- **Same cause, not run:** another mount path in a container; another drive letter on Windows; probably a changed `SharedMutexNameStrategy`, which is part of the same hash.
- **Not a settled decision:** `docs/v6-decisions.md` does not cover it. `CanReuse` already names a different namespace as a reason to reset, but `Decode`
  throws first. The message names neither the file nor the remedy.
- **Fix:** if the opener is `first` (bootstrap and exclusive DMS held, so nobody is attached) and the envelope is valid except for the namespace hash, retire its wake
  name and reset the map, as for `IsOtherBuild`. Keep the refusal for a live map. `SharedOneFileReuse_Tests.Untrusted_namespace_…` pins the refusal
  and needs a new expectation for its namespace row.
- **Found by:** C-opus. Test: `Review3146Lead_Tests.Closed_database_opens_in_shared_mode_after_its_folder_was_moved_or_copied`.

### 2. High: opening fails after 5 seconds while another process is busy

`SharedMemoryAuthority.cs:28` and `:247-250` (`ValidationLimit`), `:119-121` (bootstrap wait), `SharedMemoryReaderTable.cs:142-144`.

- **Steps:** process A holds a transaction, or one long write, for 8 s. Process B calls `new LiteDatabase("…;connection=shared")`.
- **Result:** 5.0.21: B opened at 43 ms and read at 6234 ms, after A's commit. Top: `IOException: Protected Shared storage validation timed out.` at 5071 ms.
- **Second case:** the first opener keeps the bootstrap mutex while it converts a 5.x file or recovers a log. All others get `IOException: Shared bootstrap is busy.`
  after 5 s. B-opus (2 processes, 199 MB) and C-opus (3 processes, 245 MB) both reproduced it: a web farm that starts together after the upgrade keeps one process.
- `Timeout`/`TIMEOUT` does not change either limit. It is described only in `docs/shared-one-file-ownership.md`, not in the decisions, the migration guide or the release notes.
- **Severity:** two reviewers said medium because a retry works. I keep high: it is ordinary use, 5.0.21 never failed here, and it hits the first start after the upgrade.
- **Fix:** give both waits the normal operation timeout (60 s or the configured one) and report `LOCK_TIMEOUT` with the reason. `SharedWriterTenureAttachLimit_Tests` pins the 5 s.
- **Found by:** B-opus, C-opus, C-sol. Evidence: `lead-probe-output.txt`, `C-sol-repro-test.cs`, `C-opus-*.out`.

### 3. High: Windows: a second account in the same session cannot open the database

`LiteDB/Client/Shared/SharedWakeSignal.cs:26-27`, called from the `SharedMemoryMap` constructor and from `RekeyWake`.

- **Steps:** two services or IIS application pools under different accounts (both in session 0), or an elevated and a normal program on one desktop. The first opens
  Shared, then the second.
- **Wrong:** the second constructor throws `UnauthorizedAccessException` as long as the first has the database open. `new EventWaitHandle(…)` creates the event with
  the creator's default access list, and .NET asks for `EVENT_MODIFY_STATE` when it opens the existing one. Nothing catches it; the read-only fallback is refused
  beside a live one-file participant. **Expected:** it opens. The mutexes get `D:(A;;GA;;;WD)` for this case, as in 5.0.21.
- **Side effect:** the name has no `Global\`, so a service and a desktop program never wake each other and rely on the 20 ms poll.
- **Severity:** two reviewers said high, two medium. High, because in such an installation it fails every time. **Not run**; it needs a test with two Windows accounts.
- **macOS, suspected only:** `sem_open` with mode 0666 is reduced by the umask, so another account may be refused in the same way.
- **Fix:** create the event as `Global\…` with the mutex's security descriptor; if it cannot be opened, continue without it, because the poll covers a lost wake.
- **Found by:** A-opus, B-opus, C-opus, C-sol.

### 4. Medium: an idle process that is suspended blocks every other process

`SharedWriterTenure.cs:67-73` (`ShouldEnd` returns false without pressure).

- **Steps:** process A inserts once and stays open without work. Suspend it (debugger, `docker pause`, SIGSTOP). Process B opens the database.
- **Wrong:** B fails after 5 s (5069 ms) with finding 2's message; an already attached B waits in its write. 5.0.21 and the legacy protocol: works at once. A keeps the
  writer after its last write and gives it up only when its own thread runs. Not documented.
- **Fix:** give the writer back after a short idle time, as the legacy pin does. This also removes most of finding 14.
- **Found by:** C-opus.

### 5. Medium: Unix: the leftover `-shm` locks out another account

`SharedMemoryAuthority.cs:125` (opened for writing), `NativeAdmission.cs:218`, `SharedEngine.OneFile.cs:60`.

- **Steps and results:** (a) account 1 opens and closes; `-shm` keeps its umask mode, normally 0644. Account 2 may write the `.db` through its group and opens it:
  `UnauthorizedAccessException: Database access denied: …-shm`, with nobody attached. (b) Account 2 may only read, and account 1 is live:
  `IOException: … Incompatible Shared coordination ABI family; stop all participants before switching.` 5.0.21 does both.
- `docs/shared-mode-safety.md` says other accounts need read access to `-lock` and does not mention `-shm`.
- **Limit:** simulated with `chmod 0444 …-shm`.
- **Fix:** create `-shm` with the mode and group of the data file, document the rights, and let the read-only refusal name the missing write access to `-shm`.
- **Found by:** C-opus.

### 6. Medium: containers that open while another one closes wait for each other for 60 s

`SharedMemoryAuthority.cs:138-149` and `WaitSole` at `:260`.

- **Steps:** three processes that do not share the named-mutex store (containers with a private `/tmp`, or two accounts on recent .NET patch levels; `shared-mode-safety.md` supports this).
  X is in its final close; Y and Z open and both wait for the DMS lock. X leaves; Y and Z get it shared, both see a map that is not Ready, and both ask for the exclusive lock while they
  keep the shared one.
- **Wrong:** both hang for the whole 60 s budget; then one throws `Live Shared authority is not Ready …`. **Expected:** one becomes the first participant.
- **Evidence:** I followed the path: `ShareDms` keeps the lock, `WaitSole` never releases it, and the bootstrap mutex has no lock-file half. A-opus reproduced it at head and top with hooks
  that widen the window, and did not hit it in 1,662 normal open/close cycles.
- **Fix:** release the shared lock between the tries in `WaitSole` and start again from `TryExclusiveDms`, or give the bootstrap mutex a lock file like the main mutex.
- **Found by:** A-opus.

### 7. Medium, at the low end: an interrupted rekey leaves a `-shm` that Shared refuses for ever

`SharedMemoryAuthority.cs`, `Rekey` (`Map.Zero`, then two envelope writes, no flush) and `ReadExisting:325-328`; `SharedMemoryEnvelope.IsInterruptedPublication`.

- **Steps:** `Rebuild` in one-file Shared mode, then (a) power loss after only one of the two envelope pages reached the disk, or (b) a process exit in the middle of clearing 8 KB.
- **Wrong:** every Shared open fails with `Shared envelopes disagree.` or `Unknown Shared coordination magic.` The database and its log are intact. **Expected:** the first opener resets the map.
- **Evidence:** A-sol's test builds both files by hand and fails at the top (`A-sol-repro.cs`, `A-sol-test-final.log`). The interruption itself was not produced; case (b) needs an exit inside
  microseconds. Workaround as in finding 1.
- **Fix:** together with finding 1: let a first opener reset any map of this database that an interrupted rekey can leave.
- **Found by:** A-sol.

### 8. Low (from #3174): moving a database right after `Dispose` fails in the same process

`NativeAdmission.cs:138`. `Dispose`, `File.Move(a, b)`, Shared open of `b` within the linger second: `IOException: Database admission refused: this process still has the database open …`.
After 1.7 s it works; 5.0.21 works at once. The migration guide tells users to call `ReleaseIdle` before moving, so I lowered it from medium. But `docs/shared-one-file-linger.md` says "Linux and macOS
do not refuse these operations". Fix: release a participant that only lingers and retry, or correct the text. Found by C-opus.

### 9. Low: mixed .NET 8+ and netstandard2.0 / .NET Framework processes

`NativeAdmission.cs:218`. With default settings the second process gets `Incompatible Shared coordination ABI family; stop all participants before switching.` The refusal is settled policy and the guide describes the
two families, so I lowered it from medium. What is missing is the remedy, `Shared One File=false` in the .NET 8+ process (I checked that it works), in the message and in the migration table. Found by C-opus.

### 10. Low: disposing a retained result after its connection throws

`SharedMutexPin.cs:271` → `SharedWriterRequests.HasPressure` → unmapped map. `ForUpdate().ExecuteReader()`, `Read()`, `db.Dispose()`, `reader.Dispose()` with `shared linger=0`: `ObjectDisposedException: 'SharedMemoryMap'`.
Still there in #3210 (`15992ab07`). No data is affected. Fix: evaluate `ShouldEnd` in `Exit` only while `_accepting`. Found by B-opus.
Test: `Review3146Lead_Tests.Result_disposed_after_its_connection_does_not_throw`.

### 11. Low: the "WAL held by reader" warning can name a dead process

`SharedWalReport.cs:83-94`. `Holder` takes the first slot with the version and does not ask whether its process lives; the safety scan does (`SharedMemoryReaderTable.cs:429`). If a dead reader's slot comes first,
the event names its PID. Fix: check `IsLive`, else report 0. Found by C-sol, with a test (`C-sol-top-repro-test.cs`).

### 12. Low: missing in the migration guide

(a) From #3147: ordinary Shared writes give up after `TIMEOUT` with `LiteException` 120; 5.0.21 waited without limit (`SharedEngine.Calls.cs:73`; 2.5 s against 5.1 s in my run).
(b) A missing directory throws from the constructor; in 5.0.21 it came from the first call, with the same exception type. Fix: two rows. Found by C-opus.

### 13. Low: refusal without the name of the setting

`SharedParticipantRegistry.cs:338`. A second connection in the process with `upgrade=true`, `initial size=10MB` or `auto-rebuild=true` gets `Incompatible Shared engine settings …`; 5.0.21 accepts it. The refusal is documented;
the message should name the setting. Found by C-opus.

### 14. Low: idle connections poll

`SharedWriterTenure.cs:18` (20 ms). Idle for 10 s: 1 database 30 ms CPU; 50 databases 620 ms CPU and 61 threads. 5.0.21: 0 ms and 7 threads. One short run on a shared machine, not a benchmark. Fix: with finding 4. Found by C-opus.

### 15. Low: the macOS and Linux ARM64 qualification runs can no longer pass

`scripts/qualify-macos.ps1:66`, `.github/scripts/run_linuxarm_qualification.py` (`verify`), `SharedOneFileSplitCoordination_Tests.cs:193`. Both runners count every skipped test as a failure. Since `715d68b36` (2026-12-18) one selected
class has a `WindowsOnlyFact`. The last ARM64 qualification run listed on GitHub is of 2026-11-08. Lowered from medium: it fails loudly, is started by hand only, and the ordinary full CI has macOS and ARM64 test jobs
(last full run of this branch line green: `d178ff7d2`, 2026-12-24). Fix: exclude tests for other platforms from the inventory, then run both again. Found by D-sol.

### 16. Low: five "legacy Shared" tests open the one-file protocol

`SameThreadMaintenance_Tests.cs:16-17,72`, `SameThreadTransactionCrosscheck_Tests.cs:21,42,75,122`, `SameThreadTransaction_Tests.cs:34-37`; cited in `.github/safety/contracts.json:1387,1389`. They never set `SharedOneFile = false`, so on
qualified platforms they repeat the "mapped" rows. The legacy protocol itself behaves correctly (D-opus's probe). Fix: set it, and assert that no `-shm` appears. Found by D-opus.

### 17. Low: the safety registry is out of date

`.github/safety/contracts.json:2244` ("ABI-2 remains opt-in … Windows, Linux ARM64 … remain unqualified"), the gaps in `fault-points.json`, the reasons in `markers.json` ("Dormant Linux x64 ABI-2 opt-in"), and `LiteDB.Fuzz/README.md` (peers are held back
although truncation beside peers is on). `safety-machinery` also cites a rebuild test that does not support it. Fix: rewrite the texts and check again which advisory gates can be enforced. Found by D-opus.

## 3. Already gone, known, rejected

**Already gone at the top**
- Final close opened the database by path without checking its identity (A-opus).
- Converting a 5.x file ignored open readers of the same process (A-sol, D-sol); the top asks `LocalReaders()`.
- The writer's holder thread kept the caller's `ExecutionContext` alive (A-sol, C-sol, D-sol).

**Known:** none of the findings repeats a known item.

**Rejected:** no whole finding. Parts I did not accept: the severity medium for 8, 9 and 15 (reasons above). Suspicion dropped by its own reviewer: "the next writer fails after a writer process ended" (B-opus, 6 of 6 runs passed on both commits).

**The two files changed by the merge of `dev`:** `SharedMutexOwnerLostCommand_Tests` still forces both orders and passed at the head (D-opus, D-sol). `Issue_3213_SharedLostRelease` still opens everything with `shared one file=false` and fails
if the race was not exercised; it was read, not run (120 s).

## 4. Not read or not checked

- Nothing ran on Windows, macOS, ARM64, 32-bit or .NET Framework. Finding 3 needs a Windows run with two accounts before and after its fix.
- No real second Unix account (5), no real power loss (7), no container with another mount path (1).
- D-opus read the whole diff; it read some very long registry texts only in part. D-sol did not finish the whole diff. B-sol found nothing and ran no tests, because the build locks were busy.
- A-sol was stopped once by its provider's filter and finished in a second session; its extra test run never got a lock.
- I checked the findings, not the diff as a whole. I did not repeat the first-start case of finding 2 or the timing of finding 6 myself.
- Three processes, 153 forced exits, 1,673 acknowledged documents, none lost (A-opus, at the head, 45 s runs).
