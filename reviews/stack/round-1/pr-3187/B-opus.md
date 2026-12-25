# PR #3187, round 1, area B (concurrency and lifetime), reviewer opus

Head bb3e305e0. Tops checked: bce0a5431 (#3189) and 15992ab07 (#3210). Linux x64, net8.0 Release.
Tests: `B-opus-evidence/ZzReviewB_Tests.cs`. Each test asserts the expected behaviour, so a failure is the finding.
All five findings exist at the top. 1-4 were run at 15992ab07 (`run7`, `run8`). At bce0a5431 the lines of all five were compared: unchanged.

| # | Severity | Title | Confidence |
|---|---|---|---|
| 1 | medium | Rebuild, Auto-Rebuild and Upgrade always fail on opted-in storage | reproduced |
| 2 | medium | The opt-in warning calls trace/event listeners inside the process-wide admission gate: deadlock of all opens and closes | reproduced |
| 3 | medium | One share that stops answering stops every open and dispose of the process, also of local databases | reproduced (block simulated in the storage call) |
| 4 | low | A refused create leaves a 0-byte database where locks are not enforced, against the documentation | reproduced |
| 5 | low | The once-per-file warning filter grows for the life of the process | traced |

## 1. Rebuild, Auto-Rebuild and Upgrade always fail on opted-in storage
- **Severity:** medium. No data is lost, but in the opt-in's documented use (App Service `/home`, EFS, Docker Desktop
  bind mounts) three features never work. The lead may call it high: a v4 file, or a file marked invalid, cannot be opened.
- **Where:** `LiteDB/Engine/Services/RebuildService.cs:103-110` at the head and both tops (same lines).
- **Steps:** a database on network, virtual or unknown storage, opened with `Admission=unsafe-shared-storage`. Then
  (a) `db.Rebuild()`, Direct or Shared; or (b) open with `Auto-Rebuild=true` a file that is marked invalid; or
  (c) open a v4 file with `Upgrade=true`.
- **Trace:** `BuildReplacement` opens its temporary engine with new `EngineSettings` that do not carry `Admission`. The file
  `<name>-temp.db` is in the same directory, so on the same storage. `DirectProcessHost.Attach` ->
  `NativeAdmission.QualifyCreation` refuses it. `LiteEngine.Rebuild` closed the engine before and does not reopen it.
- **Wrong result:** `Database admission refused: The database '.../test-temp.db' is on network storage (nfs4)...` in all
  cases. After (a) in Direct mode the connection is dead ("This engine instance already disposed"). The message tells the
  user to set the option that is already set.
- **Expected:** it works, as in 5.0.21 (release notes: the opt-in "opens such storage as 5.0.21 did").
- **Evidence:** `run2` (Rebuild Direct and Shared, Upgrade), `run5` (Auto-Rebuild, a 5.x file), `run7` (all, at the top).
  Control `run4`/`run6`: the same tests pass when the temporary engine gets the opt-in through `LITEDB_TEST_ADMISSION`.
  In `run2`/`run4` the Auto-Rebuild case failed on a page checksum, a mistake in my first test; use `run5`/`run6`.
- **Why the PR's tests do not see it (also a gap in proof):**
  - `DirectHostSafety_Tests.Network_storage_opens_creates_and_rebuilds_with_the_unsafe_shared_storage_opt_in` claims this
    case, but forces the class of `test.db` only. `test-temp.db` is then local storage.
  - The CI job "Direct host suites on opted-in storage" sets `LITEDB_TEST_ADMISSION`, which makes the opt-in the default of
    every `EngineSettings`, so also of the temporary engine.
  - The real NFS, SMB and bindfs sessions never rebuild.
- **Fix:** copy `Admission = _settings.Admission` into the temporary settings. Use `VolumeUnder(directory, ...)` in the test and
  add a rebuild to `Network_and_virtual_storage_is_refused_unless_opted_in`.

## 2. The opt-in warning calls listeners inside the process-wide admission gate: deadlock
- **Severity:** medium (needs a particular listener; the effect is the whole process, for good).
- **Where:** `NativeAdmission.Storage.cs:117` (`OpenUnqualified`), called from `NativeAdmission.cs:179` under the static
  `lock (Gate)` of line 103; `AdmissionDiagnostics.cs:41-46` writes the event and calls `Trace.TraceWarning`. Same at the top.
- **Steps:** an application has a `TraceListener` that stores messages in a LiteDB file and opens it per message (a local file).
  1. Thread A writes any trace message. `Trace` holds its global lock (`Trace.UseGlobalLock` is true by default) while the
     listener opens the log database, which needs `NativeAdmission.Gate`.
  2. Thread B opens an opted-in database for the first time. It holds `Gate` and calls `Trace.TraceWarning`, which needs the
     Trace lock.
- **Wrong result:** A and B wait for each other for ever. Every later open and dispose of any file database waits for `Gate`,
  and every trace call waits too. An `EventListener`, or another listener with its own lock, can do the same. A slow listener
  delays all opens.
- **Evidence:** `run3` (head), `run8` (top): "after 15 s: trace call done=False, opted-in open done=False, open of an unrelated
  local database done=False". The test hook `Reports` only fixes the interleaving; it holds no lock.
- **Note:** the repository already has the rule. `VectorRepairDiagnostics.Queue` says "Trace listeners are application callbacks:
  never invoke them inline" and queues them to the thread pool.
- **Fix:** return the warning data from the locked part and report after `Gate` (and the path fence) is released, or queue it
  as `VectorRepairDiagnostics` does.

## 3. One share that stops answering stops every open and dispose of the process
- **Severity:** medium. The stop ends when the server answers again.
- **Where:** `NativeAdmission.cs:103-129`: `open`, `fstat`, `fstatfs` and the lock calls for one file run under the static
  `Gate`; `Dispose` (318), `Retain` (295) and the finalizer (311) take the same gate. Same at the top. The structure is older
  than this PR, but the PR makes such storage a documented mode (the opt-in) and adds the classification and trial-lock calls
  under the gate.
- **Steps:** a process has local databases and one on a hard-mounted NFS share (the mount default). The server stops
  answering while a thread opens the NFS file. The call blocks inside `Gate`. The refused default open does the same.
- **Wrong result:** every open and dispose of *local* databases in the process waits until the server is back.
- **Expected:** as in 5.0.21, only users of the share wait.
- **Evidence:** `run2`, `run7`: "while the share hangs: open of a local database done=False, dispose of an open local database
  done=False; after it answers: open=True, dispose=True". The block is simulated in the classification hook, which runs where
  `fstatfs` runs. I did not use a real NFS server.
- **Platform fact it depends on:** Linux NFS can answer the `realpath` and `stat` calls before the gate from its attribute
  cache (3 to 60 s by default), while `open` goes to the server. If nothing is cached, the thread blocks before the gate and
  does no harm. So it needs an open shortly after the server went away.
- **Fix:** open and classify the file before `Gate` is taken, and keep only the registry lookup, the lock calls and the entry
  under it; or use a gate per canonical path.

## 4. A refused create leaves a 0-byte database where locks are not enforced
- **Severity:** low.
- **Where:** `NativeAdmission.cs:128` creates the file; `RequireEnforced` (169) or `Admit` (153-157) refuses it afterwards and
  nothing removes it. Same at the top.
- **Steps:** create a database, without the opt-in, on storage that is classified local but does not enforce the locks (a
  `fuseblk` driver that ignores them, D-30) or has none (ENOLCK, ENOSYS, EOPNOTSUPP).
- **Wrong result:** refused, but `test.db` (0 bytes) and `.litedb-admission/path-*.lock` stay. `docs/storage-support.md`
  ("Storage classes") says in the paragraph after this case: "A refused create leaves the directory unchanged: no database
  file and no `.litedb-admission` directory". A program that asks `File.Exists` takes the database for created.
- **Evidence:** `run2`, `run7`: "Left: .litedb-admission/, test.db(0), path-...lock(0)".
- **Fix:** limit the sentence in the documentation to storage that is refused by its class. Do not delete the file: another
  process may have opened it.

## 5. The once-per-file warning filter grows for the life of the process
- **Severity:** low.
- **Where:** `AdmissionDiagnostics.cs:15,36`: `Reported` keeps every path that was opened without native admission and never
  removes one. Same at the top.
- **Steps:** a long-running service that opens many different files under the opt-in, or on a platform without the lock ABI
  (x86 Linux, FreeBSD; there without an opt-in), for example one database per job with a new name.
- **Wrong result:** one path string and one dictionary node stay per file, for ever: a few hundred bytes each, so about
  100 MB after some hundred thousand files. Traced only, sizes estimated.
- **Fix:** a limit (for example 1,000 paths, then one message that further files are not reported).

## Already gone at the top
Nothing. The reverse is true: **the last two commits of this PR are not in the top.** 5a2287dd4 (macOS FAT/exFAT: do not trust
a folder or database replaced while open) and its merge bb3e305e0 are ancestors of neither bce0a5431 nor 15992ab07, and
`SameLockFile`/`SameDatabase` do not exist there. So the top still joins the old folder lock after a folder or its lock file
was replaced on macOS FAT/exFAT. This is a matter of carrying the commits up, not a defect of this PR.

## Checked and found in order
- No classic POSIX locks: admission uses OFD locks, the path fence uses flock on its own descriptor. Closing another
  descriptor of the file does not release admission.
- All descriptors have O_CLOEXEC; Windows handles are not inheritable. `Dispose` unlocks before it closes, so a child
  between fork and exec keeps no lock.
- The trial lock when two processes open at once: the probe byte is taken without waiting, and a busy byte counts as enforced.
- `Attach`: the first admission before the registry gate, waiting for a closing host, reference counts, failed host
  construction. Entries without a lock are removed at the last dispose.
- The D-33 folder lock: join, conversion to exclusive, downgrade when the last writer leaves, the rebuild candidate, `AdoptData`,
  first database closed before the others. By reading only.
- `Pending` and marker order on Windows (unchanged by this PR). By reading only.

## Read
`NativeAdmission*.cs`, `DatabaseFileLock`, `DatabaseLockFile`, `DatabaseFileIdentity`, `DatabaseUnixNative`, `DatabaseVolumePolicy`,
`StorageVolume`, `AdmissionDiagnostics`, `AdmissionDirectory`, `SharedLockFile`, `DirectProcessHost`, `DirectFacadeLifetime`,
the PR's engine and settings changes, `RebuildService`, `SharedParticipantRegistry`, `SharedExclusiveRequest`, the start of
`SharedEngine`, `docs/storage-support.md`, the storage CI jobs, the matrix scripts, and the storage tests named above.

## Not read, or only in part
`DirectHostHarness.cs`, `MacFatAdmission_Tests.cs` (only the `Replaced` part), the ledger JSON files, most of
`storage-linux-arm32.sh`, `DatabaseUnixBindings.cs` entry by entry.

## Could not check
- macOS: that `F_GETPATH` and the file ID of two descriptors of one FAT file always agree at one moment, and that an OFD
  conversion that is refused keeps the read lock (finding nothing wrong in D-33 depends on both).
- Windows: if a FAT rename changes the file index, a rebuild whose installation fails and is rolled back leaves the entry under
  the old ID, and a second connection of the same process would be refused until the first closes. Not reported as a finding.
- A real NFS, SMB or FUSE mount; storage classes were forced with the PR's own test hooks.
