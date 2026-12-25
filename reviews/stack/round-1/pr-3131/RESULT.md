# PR #3131, round 1: result

Base `d88022ca3`, head `6db558e2b`, top `bce0a5431`, plus #3210 (`67b60845d`). All eight reviewers delivered.

## 1. Verdict

**Highest valid severity: high.** 0 critical, 2 high, 1 medium, 6 low.

| ID | Severity | Finding | In the code of |
|---|---|---|---|
| H1 | high | A writable open that races the last close of a read-only database gets no exclusive lock; two processes can then both write and lose acknowledged commits | phase 5 (`80d79558d`), **not** at the head of #3131 |
| H2 | high | On Linux, Direct cannot create, checkpoint or rebuild a database when the account has no usable home directory | #3131 |
| M1 | medium | Rebuild, auto-rebuild and the v4 upgrade always fail with `Admission=unsafe-shared-storage` | phase 7 (`c02677afc`), **not** at the head of #3131 |
| L1 | low | `Checkpoint()` fails after 5 s as "busy" while another thread's `Rebuild()` waits | #3131 |
| L2 | low | An undisposed database whose custom `LogStream`/`TempStream` refers back to it is never released | #3131 |
| L3 | low | One undisposed `LiteDatabase` starts a 20 ms timer that never stops | #3131 |
| L4 | low | A database in a Unix directory without read permission cannot be written (5.0.21 could) | already in `dev`; #3131 changes only the error on creation |
| L5 | low | The test for `ReadTransform` in a range delete never reaches the range delete | #3131 |
| L6 | low | Documentation: two wrong lock descriptions, and the refusal of single-file mounts is missing from the migration guide | #3131 and later |

No reviewer found a defect in the commit, log, checkpoint or recovery code. Section 4 says how far that statement reaches.

"Reproduced by me" means that I ran it myself at `bce0a5431`. I did not build a merge of #3210. I compared its source: it does not change
the faulty code of any finding, nor the wrong lines of L6.

## 2. Valid findings

### H1 (high): a writable open can run without the exclusive lock; two processes then both write
- **Where:** `LiteDB/Client/Direct/DirectProcessHost.cs:102` (used at `:110`), with `LiteDB/Client/Shared/NativeAdmission.cs:130-149`.
  At the head of #3131 the admission is taken inside the registry gate, so the defect is not there. It is in phases 5, 6, 7 and compat-5021.
- **Steps:** a process closes its last `ReadOnly=true` Direct database while another of its threads opens the same file writable.
  The opener joins the admission entry of the closing database before it takes the registry gate. The join does not compare
  read-only with writable. When it gets the gate, the read-only host is gone, and it builds a writable host on the old *shared* lock.
- **Wrong result:** the writer has no exclusive lock for as long as it stays open. If a second process meets the same race while the
  first writer is open, both write. The races need not be simultaneous.
- **Expected:** D-24, "writable Direct holds admission exclusively".
- **Evidence, reproduced by me** (two real processes, public API only): `lead-two-writers-Program.cs.txt`, `lead-two-writers-output.txt`.
  - Control, close finished before the open: the second process was refused in 50 of 50 opens.
  - With the race, 4 of 4 runs: both processes were writers. 524 inserts were acknowledged to them; after reopening 300 were there, so
    **224 acknowledged commits were lost**. One writer also got `PageChecksumException`.
  - B-opus shows the smaller case: another process reads documents of two different commits in one `FindAll()` (`B-opus-handoff-output.txt`).
- **Severity:** raised from medium. B-opus had not tested two writers. Committed data is lost, but only when both processes switch from
  read-only to writable with overlapping threads. The test program retries the open until it succeeds, which makes the race easy to hit.
- **Fix:** when no host and no opener exists, do not build a writable host on an entry whose file is read-only: give the admission back
  and take a new one inside the gate. I tried this (`lead-B1-trial-fix.diff`): 119014 of 119014 writable opens in 60 s had the exclusive lock
  (`lead-two-writers-with-fix-output.txt`), B-opus's test found 0 weak locks in 781 opens, and it passed with the existing
  `DirectHostSafety` and `DirectHostReadOnlyAdmission` tests (29 passed in all). The diff is a proposal: it was tried on Linux only and does not cover an entry that became
  `Faulted`, or a read-only open that joins a closing writable entry (that one only keeps too strong a lock).
- **Found by:** B-opus.

### H2 (high): on Linux, Direct cannot create, checkpoint or rebuild without a usable home directory
- **Where:** `LiteDB/Client/Shared/NativeAdmission.PathFence.cs:45` (`PathMutex`) and `LiteDB/Client/Shared/SharedMutexFactory.cs:61`; callers
  `DirectProcessHost.cs:91` and `:365`, `NativeAdmission.Replacement.cs:48`. Also at the head of #3131 (`NativeAdmission.cs:155-173`).
- **Steps:** run on a current .NET runtime as an account that has no user entry (`docker run --user`, Kubernetes `runAsUser`), or whose home
  it cannot write (`www-data`, a read-only root file system). Then create a database, or call `Checkpoint()` or `Rebuild()`.
- **Wrong result:** `IOException: The system cannot open the device or file specified. : 'Global\LiteDB.Admission.Path.….Mutex'`.
  Existing databases still open, read and write.
- **Expected:** as 5.0.21, which passes all of this (C-opus's runs). Direct mode there used no named mutex.
- **Evidence, reproduced by me** with the official images: `lead-container-output.txt`.

  | Account | runtime 8.0.34 | runtime 10.0.16 |
  |---|---|---|
  | `app` (has a home) | ok | ok |
  | numeric user without an entry | fails (1000) | fails (4242) |
  | `www-data` | fails | fails |
  | `app`, read-only root, writable `/tmp` | fails | fails |
  | the failing numeric users with `XDG_RUNTIME_DIR` on a directory they own | ok | ok |
  | `app`, read-only root, with a writable `XDG_RUNTIME_DIR` | ok | not run |

  `HOME=/tmp` does not help on 8.0. User 1000 works on the 10.0 image only because that image has an account with this ID.
- **Workaround:** `XDG_RUNTIME_DIR`. `docs/shared-mode-safety.md:203` names it for Shared mode, but no document says that Direct needs it, and the
  message gives no hint.
- **Fix:** on Unix the `flock` on the path lock file already excludes other processes. Use a lock inside the process there to order
  threads, and keep the named mutex on Windows. Where no path lock file can be made, the mutex is today the only cross-process
  part; decide that case explicitly. Add a container test with a numeric user.
- **Found by:** C-opus.

### M1 (medium): rebuild, auto-rebuild and the v4 upgrade always fail with `Admission=unsafe-shared-storage`
- **Where:** `LiteDB/Engine/Services/RebuildService.cs:101-108`. Not a defect at the head of #3131, which has no such option.
- **Steps:** a database on network, virtual or unknown storage, opened with the opt-in; then `Rebuild()`, or an open with `AutoRebuild=true` of a file
  marked invalid, or `Upgrade=true` on a v4 file.
- **Wrong result:** "Database admission refused" for the `-temp` file, with the advice to set the option that is already set. No data is lost.
- **Expected:** D-23, it works as in 5.0.21.
- **Evidence, reproduced by me:** `A-opus-Rebuild_Tests.cs`, 4 of 4 cases fail (simulated network storage). A-opus reports that all 4 pass with the fix.
- **Why the shipped test passes:** `DirectHostSafety_Tests.cs:141` marks only the database path as network storage, not the `-temp` file.
- **Fix:** `Admission = _settings.Admission` in the settings of the candidate (`A-opus-Rebuild_fix.diff`); mark the whole directory in the shipped test.
- **Found by:** A-opus.

### L1 (low): `Checkpoint()` fails after 5 s while another thread's `Rebuild()` waits
- **Where:** `DirectProcessHost.cs:365`, `NativeAdmission.PathFence.cs:14` and `:49`.
- **Steps:** one database; thread A holds a transaction for 8 s, thread B calls `Rebuild()`, thread C calls `Checkpoint()`.
- **Wrong result:** C gets `IOException` "Database admission is busy; retry opening." after 5 s, whatever `TIMEOUT` says. A and B succeed.
- **Expected:** C waits up to `TIMEOUT`, or gets the usual lock timeout.
- **Evidence, reproduced by me:** `lead-container-output.txt`, first block.
- **Fix:** let threads of one host wait for each other with `TIMEOUT` before they take the path fence; name maintenance in the message.
- **Found by:** C-opus.

### L2 (low): a custom `LogStream` or `TempStream` that refers back to its database keeps it open for good
- **Where:** `DirectProcessHost.cs:40` (`Settings` is held strongly by the static registry; only `ReadTransform` is held weakly).
- **Steps:** a file database with a custom stream object that references the engine, dropped without `Dispose()`.
- **Wrong result:** it is never finalized, so the file and its lock stay held until the process ends.
- **Expected:** released by the finalizer, as for `ReadTransform`.
- **Evidence, reproduced by me:** `D-sol-StreamLifetime.cs`: both file cases fail, both controls pass.
- **Severity:** lowered from medium. It needs a stream class that refers back to its own engine and a missing `Dispose()`; `Dispose()` works.
- **Fix:** hold the streams weakly in the host and strongly in each facade, or document that such a database must be disposed.
- **Found by:** D-sol.

### L3 (low): one undisposed `LiteDatabase` leaves a 20 ms timer running
- **Where:** `LiteDB/Client/Direct/DirectFacadeLifetime.cs:13` and `:21-27`.
- **Steps:** drop one `LiteDatabase` without `Dispose()`; its finalizer creates the static timer.
- **Wrong result:** the process wakes 50 times a second until it ends. **Expected:** a timer only while cleanup is pending.
- **Evidence:** traced by me, not measured. Nothing stops or changes the timer.
- **Fix:** a one-shot timer, armed when something is queued.
- **Found by:** B-opus.

### L4 (low): a database in a Unix directory without read permission cannot be written
- **Where:** `LiteDB/Client/Shared/DatabaseFileIdentity.cs:48` (creation) and `LiteDB/Utils/NativeFileSync.cs` `SyncDirectory` (first commit).
- **Steps:** a directory with mode `0300`; create a database, or open an existing one and insert.
- **Wrong result:** `UnauthorizedAccessException` or `FileSyncException` (errno 13). **Expected:** as 5.0.21, which works (C-sol's run).
- **Evidence, reproduced by me:** `lead-directory-permission-output.txt`. `dev` already fails in both cases with errno 13, so #3131 only
  changes the message on creation. C-sol reported creation only.
- **Severity:** lowered from medium: rare, a clear error, solved by read permission on the directory.
- **Fix:** C-sol's proposal (open the directory for metadata only) is not enough, because the directory sync also needs read access. Either treat
  "access denied" there as "cannot sync", or say in the migration guide that the directory must be readable.
- **Found by:** C-sol.

### L5 (low): the test for `ReadTransform` in a range delete never reaches the range delete
- **Where:** `LiteDB.Tests/Engine/PrimaryKeyDeleteRange_Tests.cs:111`; the guard is `LiteDB/Engine/Engine/Delete.cs:76`.
- **Steps:** the test leaves `DurableCommits` at `true`, and that alone selects the old path.
- **Wrong result:** it still passes when the guard is removed. **Expected:** it fails then. The product code is correct.
- **Evidence, reproduced by me:** without the guard all 54 shipped delete tests pass; `D-opus-ReadTransformDelete_Tests.cs` with
  `DurableCommits=false` fails. D-opus also reports that all 54 pass with the range path switched off.
- **Fix:** `DurableCommits = false` in this test, one assertion that the range path ran, and one range delete with a vector index.
- **Found by:** D-opus.

### L6 (low): documentation
All three checked by me against the code at the top.
- `docs/group-commit.md:18-19` says that the capture of a dependency takes the WAL writer monitor. The code reads the ticket without
  it, on purpose (`WalCommitGroup.cs:52-63`). Found by B-opus and D-sol.
- `docs/direct-process-host.md:22` says that a new host is built under the registry gate. At the top it is built outside (`DirectProcessHost.cs:163-168`).
  Found by D-sol.
- A database mounted as a single file (`docker run -v ./x.db:/srv/x.db`) is refused, 5.0.21 opened it. Only `docs/direct-process-host.md:260` says so;
  the migration guide does not, and the message (`DatabaseVolumePolicy.cs:236`) does not tell the user to mount the directory. Found by C-opus.
- **Fix:** correct both sentences, add a row to the migration guide, and extend the message.

## 3. Other reports

**Already gone at the top** (reported by the reviewers; I did not reproduce them)
- `Rebuild` of a writable Shared connection that joined a read-only one in the same process (D-opus).
- The process-wide gate was held while a host was built, so one slow open blocked all others (C-opus, D-opus).
- Every open refused on Windows volumes without `FileIdInfo` (C-opus).
- The path fence refused to work under Native AOT on Unix (C-opus).
- Contradicting statements in `direct-process-host.md` about unsupported file systems (D-opus).

**Known:** none of the findings is on the list of known items.

**Rejected:** none. Severities changed: H1 up, L2 and L4 down.

**For the orchestrator:** `67b60845d` (#3210) does not contain `6db558e2b`; I checked the ancestry. According to C-opus, built on its own it
still has a 5.0.21 defect that the stack has fixed (`DeleteMany` over a multikey index, error 999), so its tests count only after the merge.

## 4. What nobody read or could not check

- **Commit and recovery code:** the reviewers read it, and D-opus removed four single safety steps from group commit, each of which made tests fail. A-sol ran
  103 focused tests at the top, all passed, including real process exits. A-opus ran no fault tests on this code.
- **B-sol's review is thin:** its only test run gave no usable result, so its "no findings" rests on reading. It missed H1 in its own focus area.
- **D was not covered completely:** D-sol states that it did not read all 201 files. Not read by D-opus: parts of the benchmark tools,
  `test_benchmark_gate.py`, the hash changes in `regressions.json`, and parts of the safety registries.
- **Platforms:** everything ran on Linux x64. Windows, macOS, ARM and .NET Framework were only read; C-opus ran the `netstandard2.0` build on Linux.
- **Not tested:** real power loss, a real network mount, `fork`, and H1 on Windows or macOS.
- **Resources:** never below 20 GB of disk or 8 GB of memory, so all batches had four reviewers.

## 5. Left on the machine
- Two Docker images that I pulled: `mcr.microsoft.com/dotnet/runtime:8.0` and `:10.0`. A safety check refused my cleanup command, so I left them.
- `/tmp/litedb-C-sol-3131`, a detached checkout of `67b60845d` that C-sol made. It is clean and has no `bin` or `obj`.
