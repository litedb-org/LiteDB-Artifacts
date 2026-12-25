# PR #3146, focus C (behaviour for library users), reviewer C-opus

Head `d1492819f`, base `77713876f`, top `bce0a5431`. All runs: Linux x64, ext4, .NET 10, Release builds.
Method: one program with `connection=shared`, compiled against NuGet 5.0.21 ("old"), the head, the top, and the top's
netstandard2.0 build ("ns", legacy protocol). Program: `C-opus-probe.cs.txt`; outputs: `C-opus-old.out`,
`C-opus-head.out`, `C-opus-new.out`, `C-opus-ext.out`, `C-opus-ext2.out` (top). Finding 1 was run by hand with the probe's `child-nodispose` and `child-try` commands.

Counts: critical 0, high 2, medium 5, low 4.

## High

### 1. A database whose folder was moved, copied, restored or mounted at another path can no longer be opened in Shared mode

- **Where:** head `LiteDB/Client/Shared/SharedMemoryEnvelope.cs:176-177` (`NamespaceHash(path, …)` check in `Decode`), called from
  `ReadExisting` in `SharedMemoryAuthority.cs` through `DecodeForReuse`. Top: same lines in the envelope, call at
  `SharedMemoryAuthority.cs:325`.
- **Steps:**
  1. Open `tenant/t.db` with `Connection=shared`, insert, close, end the process.
  2. `mv tenant moved` (or `cp -r tenant copied`). `t.db-shm` goes along, because LiteDB leaves it there after closing.
  3. In a new process, open `moved/t.db` with `Connection=shared`.
- **Wrong result:** `IOException: Shared coordination database identity/namespace mismatch.` on this and every later open, also
  with `ReadOnly=true`. Nobody has the file open, and the data is intact.
- **Expected:** it opens, as with 5.0.21 and with the legacy protocol. The first opener holds bootstrap and exclusive DMS, so it knows
  that no participant exists and may reset the map.
- **Why this is ordinary use:** renamed tenant folder, restored folder backup, copied deployment, a volume mounted at another path
  in a container or on the host. On Windows another drive letter has the same effect (traced: the canonical path contains it).
- **Evidence (reproduced at head and top, new process for each open, so linger plays no part):**

  | | 5.0.21 | ns (legacy) | head | top |
  |---|---|---|---|---|
  | folder moved | count 21 | count 21 | IOException | IOException |
  | opened again | ok | ok | IOException | IOException |
  | folder copied | count 21 | count 21 | IOException | IOException |
  | read-only open after the move | count 21 | count 21 | IOException | IOException |
  | only the `.db` renamed, `-shm` left behind | ok | ok | ok | ok |
  | after a Direct open of the moved file | ok | not run | IOException | IOException |
  | `Shared One File=false` | ok | not run | ok | ok |
  | after deleting `-shm` | ok | not run | ok | ok |

  `CanReuse` already lists `!MatchesNamespace` as a reason to reset, but `Decode` throws before it is reached. The refusal is pinned by
  `SharedOneFileReuse_Tests.Untrusted_namespace_unknown_layout_and_wrong_physical_size_refuse_without_reset` (byte 112 changed),
  which does not consider a moved folder.
- **Documentation:** the only text is one sentence in `shared-coordination-prototype.md` ("a copied pair at a different path … is
  rejected"). `shared-mode-safety.md` tells users to move the `-lock`, `-log` and `-readers` files with the database.
  The migration table says the `-shm` stays, not that it must be deleted before moving. The message names neither the file nor the remedy.
- **Confidence:** reproduced.
- **Fix:** when `first` is true and the envelope is valid except for its namespace hash, treat it like `IsOtherBuild`: retire the old
  wake name and reset. Keep the refusal for live maps. Add a test that moves and copies a folder with its `-shm`.

### 2. Windows: the wake event is private to its creator's account, so a second program under another account cannot open the database

- **Where:** `LiteDB/Client/Shared/SharedWakeSignal.cs:26` (head and top), called from the map constructor
  `SharedMemoryMap.cs:28` and from `Rekey` (`:76`).
- **Steps:** two processes in the same Windows session under different security contexts: two services or two IIS application pools in
  session 0, or a program "run as administrator" next to a normal one. The first opens `Connection=shared`, then the second.
- **Trace:** the named mutex gets the world ACL `D:(A;;GA;;;WD)` (`SharedMutexFactory.cs:55` head, `:96` top), as in 5.0.21. The event
  is created with `new EventWaitHandle(false, …, "LiteDB.Shared.Wake." + guid)`: default DACL of the creator's token, no `Global\`.
  The second process's constructor requests `SYNCHRONIZE | EVENT_MODIFY_STATE` on the existing object. The default DACL grants this only
  to the creator's account, SYSTEM and, if elevated, Administrators. The result is `UnauthorizedAccessException` out of
  the `LiteDatabase` constructor; I found no catch on the way.
- **Expected:** opens, as in 5.0.21, whose mutex ACL exists for exactly this case.
- **Second effect:** a service and a desktop program are in different sessions. Without `Global\` they get two different events, so
  wakes are lost and only the 20 ms poll remains.
- **Confidence:** traced; I had no Windows machine. No test covers a second account.
- **Fix:** create the event as `Global\…` with the mutex's security descriptor. If it cannot be opened, continue without a wake
  signal, since polling already covers lost wakes.

## Medium

### 3. Opening fails after 5 seconds while another process is busy, including the first start after the upgrade

- **Where:** `SharedMemoryAuthority.cs:28` (`ValidationLimit`), `:103`/`:105` head, `:119`/`:121` top (bootstrap wait and message);
  `SharedMemoryReaderTable.cs:129` head, `:144` top.
- **Steps and results:**

  | Situation | 5.0.21 | ns | head | top |
  |---|---|---|---|---|
  | another process in an 8 s `InsertBulk`; open | opens at once, insert ok at 7991 ms | not recorded | `IOException` at 5005 ms | same at 5003 ms |
  | another process holds an 8 s `BeginTrans`; open | insert ok at 8029 ms | ok at 8044 ms | `IOException` at 5002 ms | same at 5002 ms |
  | three processes start together on a 245 MB / 400k-document 5.0.21 file | not run | not run | not run; same wait in the code | one opens after 19812 ms with correct data, two fail at about 5080 ms |

  Messages: `Protected Shared storage validation timed out.` and `Shared bootstrap is busy.`
- **Expected:** wait as an ordinary call does (up to `Timeout`, default 60 s). In 5.0.21 the constructor did not touch the lock.
- **Effect:** a web farm or service group that starts together on its first v6 start loses all but one process if the index migration
  takes longer than 5 s. No data is lost and a retry works.
- **Documentation:** the limit appears only in `shared-one-file-ownership.md`, not in the migration guide, release notes or
  troubleshooting.
- **Confidence:** reproduced (long write and long transaction at head and top; first start at top).
- **Fix:** use the configured `Timeout` for the bootstrap wait and the validation. At least name the cause in both messages and
  document the retry.

### 4. An idle process that is suspended blocks every other process

- **Where:** `SharedWriterTenure.cs:72` (head and top): `ShouldEnd` returns false without pressure, so an idle connection keeps the main
  mutex and the WRITE lock after its last write. It gives them up only when its own thread runs.
- **Steps:** process A writes once and stays open and idle. Suspend it (breakpoint, `docker pause`, SIGSTOP, suspended app). Process B opens
  or writes.
- **Wrong result:** B's open fails after 5 s with `Protected Shared storage validation timed out.` If B was already attached,
  its insert had not finished after 8 s.
- **Expected:** 5.0.21 opens in 0 ms and inserts in 6-9 ms; ns also works. A had no operation running.
- **Evidence:** `peer-paused-idle`, `peer-paused-attached`; reproduced at head and top. Not documented.
- **Confidence:** reproduced.
- **Fix:** end an idle tenure after a short time without a request, as the legacy pin does after 100 ms.

### 5. Unix: another account is locked out by the leftover `-shm`, and a read-only account cannot read next to a live writer

- **Where:** `SharedMemoryAuthority.cs:109` head, `:125` top (opened writable); family refusal `NativeAdmission.cs:178` head, `:218` top;
  fallback `SharedEngine.OneFile.cs:43` head, `:60` top.
- **Steps:** account 1 opens and closes the database. `-shm` stays with its umask, normally `0644`. Account 2, with write access to the
  `.db` through its group, opens it.
- **Wrong result:** `UnauthorizedAccessException: Database access denied: …/t.db-shm`, although nobody has the file open. If account 2 only
  reads and account 1 is live: `IOException: … Incompatible Shared coordination ABI family; stop all participants before switching.`
- **Expected:** both work in 5.0.21 ("count 1 inserted"; "readonly next to live writer: count 1").
- **Documentation:** `shared-mode-safety.md` says other accounts need only read access to `-lock` and does not mention `-shm`.
- **Evidence:** `shm-other-account`, `ro-other-account-live`; reproduced at head and top by `chmod 0444` on `-shm`, not with a real
  second account. On macOS the wake semaphore has the same problem (`SharedWakeSignal.cs:50`, mode `0666` reduced by the umask); traced only.
- **Confidence:** reproduced as described.
- **Fix:** give `-shm` the mode and group of the data file when creating it, and document the required rights. The read-only refusal should
  name the missing write access to `-shm`.

### 6. A .NET 8+ process and a .NET Framework, netstandard2.0 or 32-bit process cannot share a file, and the message does not say what to do

- **Where:** `NativeAdmission.cs:178` head, `:218` top.
- **Steps:** an x64 .NET 8+ program and a program using the netstandard2.0 build open the same file with `connection=shared` and default
  settings. This worked in 5.0.21.
- **Result:** the second gets `IOException: Database admission refused: … Incompatible Shared coordination ABI family; stop all participants
  before switching.` Reproduced at top in both directions, using the netstandard2.0 build in a .NET 10 process.
- **What is wrong:** the refusal itself is settled policy. The message does not name the remedy, `Shared One File=false` in the modern
  process. The migration guide names that option (line 257) and says all participants must use one family, but never says that a .NET
  Framework and a .NET 8+ program differ by default and need it. The table for most apps and the troubleshooting table do not list the case.
  The "mixed runtimes" text covers Direct opens and suggests `shared linger=0`, which does not help here.
- **Confidence:** reproduced at top; same code at head.
- **Fix:** name `Shared One File=false` in the message and add a row to the migration table.

### 7. Top only, from a later phase (linger): on Linux, moving a database right after `Dispose` and opening it in the same process fails

- **Where:** `NativeAdmission.cs:138` top. Not caused by this PR.
- **Steps:** `using (new LiteDatabase(a)) {…}`, `File.Move(a, b)`, open `b` with `connection=shared` within a second. Also replacing the live
  file by a freshly written one.
- **Wrong result:** `IOException: Database admission refused: this process still has the database open in another mode or under another path`.
  After 1.5 s the file move works. 5.0.21 and ns work at once. At head `move-over` works.
- **Documentation says the opposite:** `shared-one-file-linger.md`, about line 99: "Linux and macOS do not refuse these operations; the next
  open validates the files and sees the new state." The migration table limits the effect to Windows.
- **Confidence:** reproduced at top (`move`, `move-dir`, `move-over`; `move-wait` passes).
- **Fix:** if the only local holder is an idle lingering participant, release it and retry; correct both texts.

## Low

### 8. Top only, from a later phase: ordinary Shared writes now give up after `Timeout`; 5.0.21 waited without limit

- **Where:** `SharedEngine.Calls.cs:73` top; not present at head.
- `Timeout=2` seconds and another thread holding a 5 s `BeginTrans`: insert and `BeginTrans` throw `LiteException` 120 at about 2000 ms. 5.0.21
  and head succeed after about 5 s. The migration guide does not mention it.
- **Confidence:** reproduced. **Fix:** one row in the migration table.

### 9. Every open Shared connection polls 50 times per second on its own thread

- **Where:** `SharedWriterTenure.cs:18` (`IdleWaitMilliseconds = 20`), head and top.
- 10 s idle: 1 database used 17 ms CPU at top and 21 ms at head, against about 0.25 ms in 5.0.21. 50 databases at top used 685-765 ms with
  63-65 threads, against 9-10 threads in 5.0.21. It matters for battery and for programs with many tenant files.
- **Confidence:** reproduced. **Fix:** ending an idle tenure (finding 4) would also allow the poll to stop.

### 10. Two connections in one process with different settings are refused without naming the setting

- `Upgrade=true`, `Initial Size=10MB` or `Auto-Rebuild=true` on the second open throws `InvalidOperationException: Incompatible Shared engine
  settings …`. 5.0.21 and ns accept it. The refusal is documented, but the message does not name the setting, and its inner text speaks of
  "Direct" settings.
- **Confidence:** reproduced at head and top. **Fix:** name the differing setting.

### 11. An unusable path now fails in the constructor

- A missing directory throws `DirectoryNotFoundException` from `new LiteDatabase(…)`. In 5.0.21 it came from the first call. A program that
  catches around the first call no longer catches it. I found no mention in the migration guide.
- **Confidence:** reproduced at top. **Fix:** one row in the migration table.

## Already gone at the top

None.

## Checked without a finding

- Changing, deleting and inserting while iterating; a second instance inside the loop; transactions, also with an open reader; rollback of an
  uncommitted transaction on `Dispose`; `Dispose` with an open reader.
- Exit without `Dispose` (20 documents kept); delete and recreate; restore of a copy at the same path (durable).
- Encrypted files with a wrong or missing password; pragmas; file storage; read-only peer sees fresh data.
- Relative path, symlinked folder and unnormalised path reach the same database at head and top.
- 24 processes × 10 open/insert/close: 240 documents, no error. 6 threads with transactional increments: 180, correct.

## Read, not read, could not check

- **Read:** the diffs of connection string, engine settings and state, `LiteEngine`, `LiteException`, `SharedEngine*`, `NativeAdmission*`,
  offline upgrade and the user documentation; at the top also the authority, envelope, map, reader table, tenure, pin, turnstile, wake signal,
  lock files, file identity, coordination policy and mutex factory, plus `migration-v6.md`, `v6-decisions.md` and `storage-support.md`.
- **Not or only partly read:** `WalIndexService` checkpoint and drain, `RebuildService`, `MappedRebuildRecovery`, final close, truncation,
  platform allocation, most tests, scripts, tools and CI texts.
- **Could not check:** Windows, macOS, ARM64, 32-bit, a real .NET Framework process, real second accounts, a real container mount.
- Three-process first start (finding 3) and the mixed protocols (finding 6) were run only at the top.
