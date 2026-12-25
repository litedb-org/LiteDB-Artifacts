# Result: PR #3132 (phase 2, one-file Shared coordination), round 1

Base `6db558e2b`, head `77713876f`. All eight reviewers delivered; I checked every finding myself.

- All `file:line` are at the top `bce0a5431`. #3210 (`67b60845d`) does not change the code lines named below.
- Probes: Release, net8.0, Linux x64, ext4, next to NuGet 5.0.21 with the same program. My reruns and logs are in `lead-probe/`.
- Failing tests: `Review3132_Tests.cs` (nine cases, all fail at the top; log `lead-probe/Review3132_Tests.log`). The numbers in the test names are those below.

## 1. Verdict

**Highest severity: high. Critical 0, high 3, medium 7, low 6.**

No reviewer found a path that loses or damages committed data. The findings are about databases that cannot be opened or used in
Shared mode although nothing is wrong with the data file. The one-file protocol is opt-in at the head and the default at the top, so
these findings reach every `connection=shared` user of the stack.

| # | Severity | Finding | Proof | Found by |
|---|---|---|---|---|
| 1 | high | A database that was moved, copied, renamed or mounted at another path never opens in Shared mode again | test | A-opus, C-opus, C-sol, D-opus |
| 2 | high | Unix: `-shm` and `-log` belong to the account that created them; other accounts are locked out | two real accounts | A-opus, C-opus, lead (`-log`) |
| 3 | high | Windows: a second account cannot open the database while the first has it open (wake event without access list) | traced | C-opus, lead (macOS) |
| 4 | medium | A Shared open fails after 5 s while another process writes, recovers or converts | probe | B-opus, C-opus |
| 5 | medium | Unix: a read-only account and a writer exclude each other | two real accounts | lead |
| 6 | medium | A paused process that wrote last blocks all others, although it is idle | probe | B-opus |
| 7 | medium | After one write, point reads of the same connection sleep for a writer that does not exist | probe | B-opus |
| 8 | medium | Two connections in one process with different options are refused; a wrong password is reported as an option conflict | test | C-opus |
| 9 | medium | Docs: copying the `.db` next to an open, idle Shared connection silently gives an old or empty backup | probe | C-opus |
| 10 | medium | Docs: the setting named for mixed .NET Framework and .NET 8+ does not help | probe | C-opus |
| 11 | low | Two valid but different envelopes block Shared mode for good | test | A-opus, D-opus |
| 12 | low | Linux: a file renamed after `Dispose` is refused under its new name for up to 1 s | test | C-opus |
| 13 | low | Shared read-only open of a missing file does not throw the documented error 101 | test | C-opus |
| 14 | low | A damaged live `-shm` header ends the process with a stack overflow | probe | B-opus |
| 15 | low | Two openers with separate mutex stores can block each other for 60 s | traced | B-opus |
| 16 | low | No test covers the recovery sync of an attaching process | mutation | D-opus |

Belonging to later phases, but on the default path at the top: 3, 6, 7, 12 (phases 3 and 5). Fix 1 and 11 together, and 2 and 5 together.

## 2. Findings

### 1. A database that was moved, copied, renamed or mounted at another path never opens in Shared mode again (high)
- **Where:** `SharedMemoryEnvelope.cs:176-177` (`Decode`), reached from `SharedMemoryAuthority.cs:325` (`ReadExisting`). Head: `SharedMemoryEnvelope.cs:82-83`.
- **Steps:** open `a/x.db` with `connection=shared`, insert, close. `x.db-shm` stays, by design. Rename or copy folder `a`, restore it
  elsewhere, or mount the volume at another path (host path, then container path). Open with `connection=shared`.
- **Wrong:** every open throws `IOException: Shared coordination database identity/namespace mismatch.`, read-only too. **Expected:** it opens, as in 5.0.21.
- **Evidence:** test `F1` (move, copy); `lead-probe/README.md`; container case in `C-opus-evidence/dk4.log`. A symlinked folder and relative paths are fine.
- **Trace:** the envelope holds a hash of the absolute path. A first opener (bootstrap and exclusive DMS held) may reset a map of another
  identity, size or checksum. `CanReuse` would also answer "reset" for another path, but `Decode` throws before it is reached.
- **Why high:** folder moves, restores and changed mount paths are ordinary use. The only way out is to delete `-shm`. The message does not
  say so, and `migration-v6.md:298` tells users never to delete sidecars. `shared-mode-safety.md:192` tells them to move the sidecars along.
  Rated medium by C-sol, high by the other three.
- **Not a settled decision:** D-01 concerns live processes with different `-shm` files. Two tests assert the refusal and must change:
  `SharedOneFileBootstrap_Tests.Replay_or_copied_path_cannot_authorize_another_database`, `SharedOneFileReuse_Tests.Untrusted_namespace_...`.
- **Fix:** for a first opener, treat another namespace like another identity: reset the map and validate the storage. Keep the refusal while a
  participant is attached, and name the `-shm` file in that message.

### 2. Unix: `-shm` and `-log` belong to the account that created them; other accounts are locked out (high)
- **Where:** `DatabaseFileIdentity.cs:28` (`open(…, 0666)` less the umask), created through `SharedRangeLocks.cs:30` and opened at `SharedMemoryAuthority.cs:125`; `-log` in `FileStreamFactory.cs:109`.
- **Steps (a):** folder and `x.db` are writable for accounts A and B, umask 022. A opens once in Shared mode and exits. B opens for writing.
  **Wrong:** `UnauthorizedAccessException: Database access denied: …/x.db-shm`, for good. Typical: root or a `sudo` tool opens it once, then the service cannot.
- **Steps (b), found by me:** `-shm` made writable by hand. B stays attached and idle, A opens, writes and exits. **Wrong:** `x-log` stays,
  mode 0644, owned by A. B's next write and every later open by B fail with `Access to the path '…/x-log' is denied`. A fix of `-shm` alone is not enough.
- **Expected:** whoever may write the data file may use it. 5.0.21 passes both cases.
- **Evidence:** `lead-probe/two-accounts.log`, `two-accounts-log.log` (uids 1001 and 1002, with the 5.0.21 control); `C-opus-evidence/dk4.log` (root, then 1654); test `F2`.
- **Severity:** A-opus said medium, C-opus high. High: the file stays unusable for the account after everybody has closed it.
- **Fix:** create `-shm` and `-log` with the data file's read and write bits (`fchmod` past the umask) and, as root, its owner and
  group. `.litedb-admission` already does this for folders (`direct-process-host.md:158`).

### 3. Windows: a second account cannot open the database while the first has it open (high, traced)
- **Where:** `SharedWakeSignal.cs:26-27`, opened by every attach (`SharedMemoryMap.cs:28`). Not at the head; it came with phase 3 (`c9220137e`).
- **Steps:** two services or IIS pools under different accounts (both in session 0), or a program started as administrator first and normally
  second. Both open the same database with `connection=shared`.
- **Wrong (by the code):** `new EventWaitHandle(name)` creates the event with the creator's default access list. The second account gets
  "access denied", .NET throws `UnauthorizedAccessException`, and nothing on the path catches it for a writable open. **Expected:** works, as in
  5.0.21, whose mutex has an access list for everyone. `SharedMutexFactory` still does this for every mutex (`D:(A;;GA;;;WD)`).
- **macOS has the same shape** (`SharedWakeSignal.cs:44-56`): `sem_open(…, 0666)` is cut by the umask to 0644, and opening an existing
  semaphore needs write access to it. The name is only unlinked when the map is reset, so a second account stays refused after the first has closed.
- **Not run:** I have no Windows or macOS here. A Windows test needs two local accounts.
- **Fix:** Windows: create the event with the same security descriptor and `Global\` prefix as the mutexes. macOS: open the semaphore with
  mode 0666 regardless of the umask. In both: a wake is only a hint, so treat "access denied" as "no signal" and rely on the bounded waits.

### 4. A Shared open fails after 5 s while another process writes, recovers or converts (medium)
- **Where:** `SharedMemoryAuthority.cs:28` and `:119-121`, `SharedMemoryReaderTable.cs:142-144`.
- **(a)** Process A holds an 8 s transaction; B runs `new LiteDatabase(…shared)`. **Wrong:** after 5.07 s
  `IOException: Protected Shared storage validation timed out.` 5.0.21: opens after 34 ms and writes as soon as A has committed.
- **(b)** First v6 open of a 5.0.21 file of 200 MB: the first process converts for 37 s under the bootstrap mutex. A second process fails
  after 5.08 s with `IOException: Shared bootstrap is busy.` The migration guide does ask for one open first; recovery of a large log takes the same path (traced).
- **Expected:** wait as an operation does (60 s `TIMEOUT`), then `LiteException` 120 with the cause.
- **Evidence:** `lead-probe/B-rerun.log`, `lead-probe/bootstrap-upgrade.log`, `C-opus-evidence/mig.log`.
- **Note:** the 5 s limit is described in `shared-one-file-ownership.md`, but is neither a decision in the register nor in the migration guide.
- **Fix:** use the default `TIMEOUT` for both waits, as the DMS wait beside them does, and throw `LOCK_TIMEOUT` with a clear text.

### 5. Unix: a read-only account and a writer exclude each other (medium, found by the lead)
- **Where:** `SharedEngine.cs:106-115` (`CanFallBackToLegacyReadOnly`) and `NativeAdmission.cs:218` (`ClaimFamily`).
- **Steps:** the service account owns `x.db` (0644). A reporting tool under another account opens it with `readonly=true;connection=shared`.
- **Wrong:** the tool may not write `-shm`, so it falls back to the legacy family, which the one-file family excludes. While the service has the
  file open, the tool is refused. While the tool has it open, **the service cannot open its own database**: `Incompatible Shared
  coordination ABI family; stop all participants before switching.` **Expected:** both work, as in 5.0.21.
- **Evidence:** `lead-probe/two-accounts-readonly.log`, `two-accounts-reader-blocks-writer.log` (uids 1001 and 1002, with the 5.0.21 control).
- **Why not high:** the refusal is safe and ends when the other side closes. It is close to high, because a reader without any write access stops the writer.
- **Fix:** a reader needs write access to `-shm` to publish its snapshot. Finding 2's fix does not cover it, because the data file itself is
  0644. Either give `-shm` write access for every account that may read the data file, or keep the fallback and document the limit, with a
  message that names the missing right on `-shm`. This choice belongs in the decision register.

### 6. A paused process that wrote last blocks all others, although it is idle (medium)
- **Where:** `SharedWriterTenure.cs:59-81` (`ShouldEnd` is false without a request), `SharedMutexPin.cs:418-477` (only the holder thread releases). Phase 3; not at the head.
- **Steps:** A writes one document and stays open, idle. A is paused: a debugger break, `docker pause`, `SIGSTOP`. B reads or writes.
- **Wrong:** B's `Count()` waits until A continues (8.4 s in my run, no limit found). A new process fails after 5.2 s (finding 4). **Expected:** 5.0.21
  answers at once, because an idle connection holds nothing.
- **Evidence:** `lead-probe/B2-rerun.log`, with the 5.0.21 control.
- **Fix:** end an idle tenure after a short bounded time (some 100 ms) without a request.

### 7. After one write, point reads of the same connection sleep for a writer that does not exist (medium)
- **Where:** `SharedMemoryReadAdmission.cs:64`, used at `SharedEngine.CoordinatedReads.cs:144`. The condition is at the head too; the idle tenure that triggers it is phase 3.
- **Steps:** one process, one connection: 2000 × `FindById(1)`, one insert, then 2000 × `FindById(1)` repeatedly.
- **Wrong:** `ShouldYieldToWriter` is true whenever `WriterOwner != 0`, and the process's own idle tenure keeps it set. My run: 44 ms before,
  then 474, 380, 141 and 143 ms, with 30 to 40 ms of CPU in the last two. Single reads take up to 9 ms. B-opus measured 25 to 42 ms after the write with that line switched off.
- **In proportion:** not slower on average than 5.0.21 (197 to 393 ms for the same reads); the longest single read is (4 to 9 ms against 1 ms).
- **Fix:** ignore an owner that is this process's own idle tenure, or rely on the writer requests alone. Then check that writers still get their turn under constant reads.

### 8. Two connections in one process with different options are refused; a wrong password is reported as an option conflict (medium)
- **Where:** `SharedParticipantRegistry.cs:308-336`, `DirectHostSettings.cs:10-22`.
- **Steps:** hold `…;connection=shared;upgrade=true` open and open `…;connection=shared` in the same process. The same with `initial size=1MB`,
  or with a wrong password.
- **Wrong:** `InvalidOperationException: Incompatible Shared engine settings for an already-open physical database.` The message does not name the
  option. The wrong password gives the same error instead of `LiteException` 217. **Expected:** 5.0.21 opens the first two and throws 217 for the third.
- **Evidence:** tests `F8`; `lead-probe/C-rerun.log`.
- **Fix:** do not compare options that only matter when a file is created or converted (`Upgrade`, `InitialSize`, `IndexMigrationLimitSize`).
  Throw 217 for a different password. Name the first differing option.

### 9. Docs: copying the `.db` next to an open, idle Shared connection silently gives an old or empty backup (medium)
- **Where:** `docs/migration-v6.md:23-46` (the checklist) and `:438`.
- **Steps:** insert 20 documents one by one through a Shared connection, leave it open, copy `x.db` alone, open the copy.
- **Result:** v6: no error and 0 of 20 documents. 5.0.21: 20 of 20, because every Shared call ended with a checkpoint.
- **Why a finding:** keeping commits in the log is by design, and a row far down (`:463`) mentions the check. The checklist that promises "most code
  needs a recompile" does not, and its copy advice is about the time after `Dispose`. Such a backup script fails unnoticed.
- **Evidence:** `lead-probe/C-rerun.log`, case 6; `C-opus-evidence/run.log`.
- **Fix:** a checklist row: call `Checkpoint()` and check that `-log` is empty, or copy both files as one snapshot.

### 10. Docs: the setting named for mixed .NET Framework and .NET 8+ does not help (medium)
- **Where:** `docs/migration-v6.md:438`, `docs/release-notes.md:302-306`, `docs/shared-one-file-linger.md:104-111`.
- **Steps:** a netstandard2.0 process and a .NET 8 process open one database with `connection=shared` at the same time. The same applies to x86 next to x64.
- **Wrong:** refused by default (`Incompatible Shared coordination ABI family`), and also with the documented `shared linger=0`. Only
  `shared one file=false` in the .NET 8+ process works. 5.0.21 handled this mix.
- **Evidence:** `C-opus-evidence/b5.log`, with real processes of both builds. I checked it against the family rule in the code and did not rerun it.
- **Fix:** name `Shared One File=false` for mixed runtimes in these three places, in the checklist and in the refusal text.

### 11. Two valid but different envelopes block Shared mode for good (low)
- **Where:** `SharedMemoryAuthority.cs:328`, and `:332` for a length that does not match.
- **Steps:** a map is reset or rekeyed, then the power fails after only one of the two header pages has reached the disk. **Wrong:** every Shared
  open throws `Shared envelopes disagree.` **Expected:** the first opener resets the map.
- **Evidence:** test `F11` with constructed files. That a power loss leaves this state is traced only; a process exit alone cannot.
- **Fix:** with finding 1: a first opener resets every map of this ABI that it cannot reuse.

### 12. Linux: a file renamed after `Dispose` is refused under its new name for up to 1 s (low)
- **Where:** `NativeAdmission.cs`, local conflict with the lingering participant. The docs say it works: `release-notes.md:286-287`; `migration-v6.md:30` names only Windows.
- **Evidence:** test `F12`; `lead-probe/C-rerun.log`. `ReleaseIdle` before the move avoids it.
- **Fix:** release an idle participant of the same file under another path and go on, or correct both documents.

### 13. Shared read-only open of a missing file does not throw the documented error 101 (low)
- **Where:** `docs/release-notes.md:845-846`. Direct throws `LiteException` 101, Shared still throws `FileNotFoundException`.
- **Evidence:** test `F13`. **Fix:** throw 101 in Shared too.

### 14. A damaged live `-shm` header ends the process with a stack overflow (low)
- **Where:** `SharedEngine.Query.cs:258-271`; same pattern at `:106-114`.
- **Steps:** something overwrites the header of a `-shm` in use; the next read. **Wrong:** `QuerySnapshot` and `QueryCore` call each other until the
  process aborts. **Expected:** the `IOException` "Shared mapped authority changed or is damaged."
- **Evidence:** `lead-probe/B-rerun.log`, B4. **Fix:** in one-file mode let the exception of `Register` through instead of retrying.

### 15. Two openers with separate mutex stores can block each other for 60 s (low, traced)
- **Where:** `SharedMemoryAuthority.cs:133-155`, `WaitSole` at `:260-269`; `SharedRangeLocks.cs:42-64`.
- **Steps:** two containers with a private `/tmp` and the same database path open it in the moment a last participant is closing. Both get shared DMS, both find
  the map not Ready, and each waits for exclusive DMS while it keeps its shared one.
- **Checked:** bootstrap is a named mutex only; the main mutex has a `flock` beside it, bootstrap has none. The window is a few milliseconds.
- **Fix:** a `flock` for bootstrap too, or let go of shared DMS between two attempts.

### 16. No test covers the recovery sync of an attaching process (low)
- **Where:** `SharedMemoryReaderTable.cs:186`. The product code is right.
- **Evidence:** I removed that call at the top: 175 tests of the recovery, publication, ownership, bootstrap and opt-out classes still pass
  (`lead-probe/mutation-attach-sync.log`). The same sync on the ordinary open is covered (D-sol, D-opus).
- **Fix:** the test that D-opus describes: end a child at `wal-before-durable-flush`, attach, count log syncs before `open-end`.

## 3. Already gone at the top
- A first opener that ended inside the envelope write left a map that every later open refused.
- A second opener next to a map that was not Ready failed at once; now it waits.
- The first opener took WRITE without waiting for the lock of an owner that had just ended.
- Attach validation did not queue at the turnstile; the local transaction wait had no `TIMEOUT` and no order.
- An open refused for a wrong password left the map fenced.
- Rebuild and upgrade were refused in one-file mode; leftovers of the earlier format had to be removed by hand.
- Test gaps that only existed at the head: one-file tests skipped off Linux x64, and a constructor-wait test that ran on the legacy path.

## 4. Known
None of the findings repeats an item on the known list.

## 5. Rejected or not counted
- "A dropped *abandoned* result of the main mutex can make the next writer fail once" (B-opus, its own "suspected"): nobody could show that the lock is still held then.
- "SIGBUS on a full copy-on-write volume" (A-opus): a question, no steps.
- Five test names in `.github/safety` that no longer exist (D-opus): ledger entries for removed tests, no wrong claim.
- One failure of `SharedOneFileTruncateLeases_Tests.Reader_attaching_at_the_close_threshold_…(atThreshold: True)` under a temporary product change
  (D-opus): passed 5 of 5 afterwards, 2 of them on the unchanged top. Not explained. Phase 5 should look at it if it appears again.

## 6. Not read, not checked
- **Not run:** Windows, macOS, ARM64, x86, .NET Framework, real power loss. Finding 3 rests on the code alone.
- **#3210:** nothing in my own runs includes it, because it does not merge cleanly into the top. C-opus ran its probes on its own merge of the two.
- **Thinly covered here** (phases 3 and 5): `SharedExclusiveRequest*`, `SharedIdleTicker`, `SharedIdleStamp`, parking. No reviewer of this PR read them closely.
- **Reviewer depth:** three of the four sol reviewers reported nothing and finished after about 6 to 10 minutes; B-sol ran no test because the build lock was stuck. Their
  empty lists are weak evidence. The two D reviewers read the diff of all 185 files.
- The workflows and Python scripts of the PR were read, not executed.
