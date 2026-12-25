# PR #3131, focus C (behaviour for library users) - Opus

Base d88022ca3, head 6db558e2b, top bce0a5431, plus #3210 (67b60845d).

## Findings

### 1. On Linux, a Direct connection cannot create a database, checkpoint or rebuild when the process has no usable home directory
- **Severity: high** (a normal deployment of 5.0.21 stops working after the upgrade; no data is lost)
- **Where:** head `LiteDB/Client/Shared/NativeAdmission.cs:155-173` (`EnterPath` / `PathMutex`), called from
  `Client/Direct/DirectProcessHost.cs:58` (create) and `:276` (`Maintain`: `Checkpoint()`, `Rebuild()`), and
  `NativeAdmission.LockReplacement` (rebuild, auto rebuild, upgrade).
  Top `LiteDB/Client/Shared/NativeAdmission.PathFence.cs:45` (`PathMutex` constructor;
  callers `DirectProcessHost.cs:91` and `:365`, `NativeAdmission.Replacement.cs:48`), `SharedMutexFactory.CreateFileFenced`,
  `SharedMutexFactory.cs:61` `new Mutex(false, "Global\\...")`).
- **What happens:** the path fence creates a *named* mutex. On Unix the .NET runtime keeps named mutexes in files. Since
  8.0.32, 9.0.21 and 10.0.13 those files are per user (`docs/release-notes.md` says so), and in the runs below they need that
  user's home directory; before, they were kept under `/tmp`, which must then be writable. When the runtime cannot create them, `new Mutex(...)` throws,
  and the exception leaves the constructor of `LiteDatabase` or the call to `Checkpoint()`. Direct mode in 5.0.21 used no named mutex.
- **Who meets it:** a container with a numeric user that is not in `/etc/passwd` (`docker run --user 1000:1000`, Kubernetes
  `runAsUser: 1000`, the default of OpenShift); a service account whose home it cannot write (`www-data` with `/var/www`, systemd
  `ProtectHome`/`DynamicUser`); a read-only root file system with a data volume, also with a writable `/tmp`.
- **Steps:** `docker run --rm --user 1000:1000 -v data:/data mcr.microsoft.com/dotnet/runtime:8.0` (8.0.34), then
  `new LiteDatabase("/data/x.db")` for a file that does not exist; or open an existing file and call `Checkpoint()` or `Rebuild()`.
- **Wrong result (head and top, the same):**
  `IOException: The system cannot open the device or file specified. : 'Global\LiteDB.Admission.Path.D9DF...31.Mutex'`
  An existing database still opens, reads and writes; `Checkpoint()` and `Rebuild()` on it always fail. So the backup recipe of the
  release notes (checkpoint, then copy) cannot be done there.
- **Expected:** as 5.0.21, which passes all four operations in all five container set-ups of the test.
- **Evidence (reproduced):** `C-opus-container-output.txt`, script `C-opus-container.sh.txt`, program `C-opus-probe-Program.cs.txt`.

  | official image `dotnet/runtime:8.0` | 5.0.21 | head | top bce0a5431 |
  |---|---|---|---|
  | `--user app` (has a home) | ok | ok | ok |
  | `--user 1000:1000` | ok | create fails | create fails |
  | `--user www-data` | ok | create fails | create fails |
  | `--user app --read-only --tmpfs /tmp` | ok | create fails | create fails |
  | existing file, `--user 1000:1000` | ok | checkpoint and rebuild fail | checkpoint and rebuild fail |

  `new Mutex(false, "x")` alone fails the same way there (`C-opus-mutex-Program.cs.txt`), so this is the runtime's rule and not a
  fault of the path. CI does not see it, because its accounts have a home.
- **Confidence:** reproduced.
- **Fix:** at the top the `flock` on `.litedb-admission/path-<sha1>.lock` already excludes other processes on Unix, and the mutex only
  orders threads. So use a lock inside the process there (a recursive `Mutex` without a name, or a monitor, in a dictionary by path)
  and keep the named mutex for Windows. Add a container job, or a test that makes the mutex constructor throw.

### 2. `Checkpoint()` fails with "Database admission is busy; retry opening." after 5 seconds while another thread's `Rebuild()` waits
- **Severity: low**
- **Where:** head `Client/Direct/DirectProcessHost.cs:274-276` (`Maintain` takes the path mutex before it waits for anything) and
  `Client/Shared/NativeAdmission.cs:166` (fixed 5 s); top `DirectProcessHost.cs:365` and `NativeAdmission.PathFence.cs:14,49`.
- **Steps:** one `LiteDatabase`. Thread A: `BeginTrans`, insert, works for 8 s, `Commit`. Thread B: `Rebuild()`; it waits for A and
  holds the path mutex while it waits. Thread C: `Checkpoint()`.
- **Wrong result (head and top):** C throws a plain `IOException` after 5 s, whatever `TIMEOUT` is set to (default 60 s), and the
  message speaks of opening a database that has been open all the time. A and B succeed.
- **Expected:** C waits up to `TIMEOUT` like every other wait inside one database, or fails with `LOCK_TIMEOUT`.
  5.0.21 let C through at once (its `Rebuild` did not wait for A and lost A's work, so 5.0.21 is not the model for B).
  The same limit hits a second `Checkpoint()` next to one that runs longer than 5 s (traced, not run).
- **Evidence:** case `busy` in `C-opus-probe-Program.cs.txt`; output `C-opus-probe-output.txt`. **Confidence:** reproduced.
- **Fix:** let the threads of one host wait for each other on the host with the database's `TIMEOUT` before the path fence is taken,
  and use the 5 s limit for other processes only; name maintenance in the message.

### 3. The migration guide does not say that a database that is mounted as a single file is refused
- **Severity: low** (documentation)
- **Where:** refusal at head `Client/Shared/DatabaseVolumePolicy.cs:97` (`RequireDatabaseMount`), top `:233`, called from
  `NativeAdmission.Open` (`:106`). The only documentation is one sentence in `docs/direct-process-host.md` (head line 162, top line 286).
  `docs/migration-v6.md` and `docs/storage-support.md` at the top do not mention it.
- **Steps:** `docker run -v ./x.db:/srv/x.db ...`, then `new LiteDatabase("/srv/x.db")`.
- **Result:** 5.0.21 opens it. Head and top: `IOException: File-only bind mounts cannot preserve the database/WAL namespace.` The
  message does not say what to do, and from the code the opt-in `Admission=unsafe-shared-storage` does not apply to this refusal.
  The refusal itself is sensible: the log would stay in the container and be lost with it.
- **Evidence:** `C-opus-container-output.txt`, last case of each version. **Confidence:** reproduced.
- **Fix:** one row in the guide's "If your code does one of these" table, and "mount the directory that holds the database" in the message.

## Already gone at the top
- Head: on Windows without `FileIdInfo` (Windows 7 / Server 2008 R2, some FAT and exFAT volumes) every file open was refused, because the
  128-bit ID was read before the volume was qualified (`DatabaseFileIdentity.cs:65`). The top falls back to the 64-bit index. Traced only.
- Head: the process-wide registry gate was held while a host was constructed, so one long recovery or migration blocked every
  other Direct open and close of the process. The top constructs outside the gate.
- Head: the path fence refused to work under Native AOT on Unix (`SharedMutexFactory.Create`). The top uses `CreateFileFenced`.

## For the lead: #3210 is behind this PR
`67b60845d` does not contain `6db558e2b`; it lacks the dev fixes #3194 and #3197 among others. Built on its own it still has the
5.0.21 defect that `DeleteMany("tags[*] ANY != 5")` with an index on `tags[*]` stops the engine with 999 "get only index below highest
index". Head and bce0a5431 are correct. This is not a defect of the change; the branch needs the merge before its tests count.

## Checked and found correct
- Differential run against 5.0.21 (`C-opus-diff-Program.cs.txt`, 28 seeds of 260 random operations): upsert, insert, update, `UpdateMany`,
  `DeleteMany` with primary-key ranges (all id types, literals and parameters) and with index and `ANY` predicates, `Find`, `Count`,
  `Exists`, projections, full scans with a limit, create and drop index (unique, multikey, computed), explicit transactions with commit
  and rollback, reopen, checkpoint, rebuild, passwords, `IgnoreCase`. Up to the point where 5.0.21 itself fails (999 above; its rebuild of
  an encrypted file), head differs only in: `GROUP BY` now joins keys that are equal under the collation, and string ranges on an
  index where 5.0.21 returned a wrong row (`"nE"` for `n <= "nb"`; v6 is right; in seeds 21 and 32 the data differs from there on). Neither comes from this PR.
- Seeds 21-34: head and bce0a5431 give identical output; seeds 21-28 also with durable commits on and off, seeds 21-26 also with the
  `netstandard2.0` build (portable CRC, no group commit).
- 30,000 rows: range delete in an explicit transaction with rollback, two more range deletes, reinsert, index counts: as 5.0.21.
- Three files written by 5.0.21, opened by head and top: same documents, index results, range deletes, updates, `UserVersion`.
- Rebuild with a new password and collation, use of the same `LiteDatabase` afterwards, and reopening with the old and the new password.
- Documented and therefore not reported: unique `EnsureIndex` on a non-unique index (135); read-only next to a writer (D-24); hard links;
  settings of a second connection in one process.

## Read / not read / not checked
- **Read:** the diff of `LiteDB/Client` (Direct, Shared admission, Mapper, Storage), `LiteDB/Document`, `Engine/Engine`, `Engine/Query`,
  `Engine/SystemCollections`, `LiteEngine.cs`, `EngineSettings.cs`, `Utils`, `WalCommitGroup`, `WalFileWrite`, `WalFileAllocation`,
  `WritebackHint`, `Crc32C`, transaction and snapshot changes; the documents of this PR; at the top the decision register, the migration
  guide, the storage guide in part and the Direct host and admission code; the tests for delete ranges, `EnsureIndex`, open cost, and
  part of the full-scan tests.
- **Not read:** header journal, checksummed stream and checkpoint internals in depth (focus A), most of the group commit and process
  tests, the benchmark tools, CI scripts and fuzz changes.
- **Could not check:** Windows, macOS, ARM and .NET Framework at run time (read only). Linux kernels or sandboxes without
  `F_OFD_SETLK` (for example gVisor) or with `statx` blocked by an old seccomp profile: from the code both end in a refused open.
