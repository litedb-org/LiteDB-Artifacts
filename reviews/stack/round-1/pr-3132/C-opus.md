# PR #3132 review, area C (library users and platforms), Opus 5.6

Head `77713876f`, base `6db558e2b`. "Top" below is `bce0a5431` merged with `67b60845d` (conflicts resolved in favour
of `67b60845d`; the conflicting files are not in the paths named here). All reproductions ran the Release build of the top
(net8.0) next to the NuGet package 5.0.21, on ext4, Linux x64. Probe source, scripts and raw logs: `C-opus-evidence/`.

| # | Severity | Title | Confidence |
|---|---|---|---|
| 1 | high | A database folder that was moved, copied, restored or mounted at another path can no longer be opened in Shared mode | reproduced |
| 2 | high | The account that opens a database first locks other accounts out of writing: `-shm` ignores the permissions of the database (Unix) | reproduced |
| 3 | high | Windows: two accounts in one session cannot have the database open together, because the wake event has no access list | traced |
| 4 | medium | A Shared open fails after 5 seconds while another process writes or converts; 5.0.21 waited | reproduced |
| 5 | medium | The migration guide's advice for .NET Framework next to .NET 8+ does not work: the peer stays refused | reproduced |
| 6 | medium | Copying `app.db` while an idle Shared connection is open gives an old or empty backup, and the upgrade checklist does not say so | reproduced |
| 7 | medium | Two connections of one process with different options are refused, also for options that only matter at creation, and the error does not name the option | reproduced |
| 8 | low | Linux: rename the file after `Dispose` and open it under the new name: refused for up to 1 second, the docs say it works | reproduced |
| 9 | low | Shared read-only open of a missing file throws `FileNotFoundException`; the docs tell users to change the `catch` to `LiteException` 101 | reproduced |

## 1. A moved, copied or restored database folder can no longer be opened in Shared mode (high)

Where: head `LiteDB/Client/Shared/SharedMemoryEnvelope.cs:83` (called from `SharedMemoryAuthority.ReadExisting`);
top `LiteDB/Client/Shared/SharedMemoryEnvelope.cs:176-177`, `SharedMemoryAuthority.cs:260-335`. At the head the protocol is opt-in, at
the top it is the default.

Steps: open and close `/x/a/app.db` with `connection=shared`. `app.db-shm` stays on disk after closing. Then `cp -a /x/a /x/b`
or `mv /x/a /x/c`, with no process running, and open the copy with `connection=shared`.

Result, every time and without end, writable or read-only:
`IOException: Shared coordination database identity/namespace mismatch.`
Expected: it opens, as in 5.0.21. `-shm` holds no data, and nobody is attached.

Why: the envelope stores a hash of the full path. A first opener (bootstrap mutex and exclusive DMS held, so nobody is
attached) is allowed to reset a map with another database identity, another size or a bad checksum, but `Decode` throws for another
path before `CanReuse`, which also checks the namespace and would answer "do not reuse, reset", is ever reached.

Who meets it: restoring a folder backup to another place, a new install or release directory that takes over the data folder, a renamed parent
folder, a changed volume mount path in Docker or Kubernetes, the same volume used one after the other by the host and by a container.
On Windows the hashed path keeps its letter case, so by the code a case-only rename of a folder is enough (not run).
Evidence: `run.log`, "move 6" (5.0.21 under "move 5" succeeds in all cases); container case with `/data` and then `/app/db`: `dk4.log`, "v6 other mount path".

The only way out is to delete `app.db-shm` (verified: it then opens with all rows). The message does not say this, and the migration guide
says the opposite: "never force-delete sidecars to bypass admission" (`docs/migration-v6.md:298`). `docs/shared-mode-safety.md:192`
tells users to move the side files along with the database.

Fix: for a first opener treat another namespace like another identity: reset the map (and retire its wake name). Keep the refusal for a live
map. Add a test that copies and one that renames the directory with all side files.

## 2. The first account locks other accounts out of writing: `-shm` ignores the database's permissions (high, Unix)

Where: head `SharedMemoryAuthority.cs:69` and top `SharedMemoryAuthority.cs:125` open `-shm` read-write; the file is created with
`0666 & ~umask` in `DatabaseFileIdentity.Open` (top `DatabaseFileIdentity.cs:29`), and is never deleted.

Steps: folder `0777`, `app.db` `0666`, umask 022. Root opens the database once in Shared mode (a cron job, a `sudo` tool, a
container that ran as root once). Then the service account writes in Shared mode.

Result: `UnauthorizedAccessException: Database access denied: /data/a.db-shm`, also when root's process ended long ago.
Expected: works, as with 5.0.21, which leaves no file behind. Evidence: `dk4.log`, uid 0 then uid 1654, v5 and v6 side by side.
Reads with `readonly=true` still work (legacy fallback).

`.litedb-admission` was given the directory's permissions for exactly this case (`docs/direct-process-host.md`, "so in a group-shared
directory every account that may create a database there may also create lock files"), but `-shm` was not. No document says that every writing account needs
write access to `-shm`; `shared-mode-safety.md` only speaks of read access to `-lock`.

Fix: create `-shm` with the read/write bits (and owner group/ACL where possible) of the database file, not the umask; if it still cannot be opened, name
the remedy in the message. Alternatively, when nobody is attached, replace a map that this account cannot write.

## 3. Windows: two accounts in one session cannot share a database, because the wake event has no access list (high)

Where: top `LiteDB/Client/Shared/SharedWakeSignal.cs:26-27`: `new EventWaitHandle(false, AutoReset, "LiteDB.Shared.Wake." + authority)`.
Not in the head of #3132; it came with a later phase and is on the default path at the top.

Trace: every attach maps the file with `new SharedMemoryMap(file, size, authority)`, which calls `SharedWakeSignal.Open`. .NET creates the
event with default security: only the creator, SYSTEM and (partly) administrators have access. When the first process still has the
database open (or lingers), a process of another account asks for modify rights on the same name, Windows answers "access denied", and .NET
throws `UnauthorizedAccessException` out of the `LiteDatabase` constructor. There is no fallback for a writable open
(`CanFallBackToLegacyReadOnly` needs `ReadOnly`). All mutexes of the same protocol avoid this on purpose: `SharedMutexFactory`
creates them with `D:(A;;GA;;;WD)`, as 5.0.21 did.

Who meets it: two IIS application pools or two Windows services with their own accounts (all run in session 0); a program started "as administrator" first and
normally afterwards in the same desktop session. Expected: works as in 5.0.21 when both accounts may write the folder.

Related, smaller: the name has no `Global\` prefix, so a service and a desktop program get two different events. Waits are bounded
(20 ms), so there this only costs time.

Fix: create the event through `CreateEventEx` with the security descriptor and `Global\` prefix that `SharedMutexFactory` uses, or treat
"access denied" as "no event" and poll, because a wake is only a hint. Confidence: traced; I have no Windows here. A test needs two local accounts.

## 4. A Shared open fails after 5 seconds while another process writes or converts (medium)

Where: head `SharedMemoryAuthority.cs:63-65`, `SharedMemoryReaderTable.cs:80-81`; top `SharedMemoryAuthority.cs:28` and `:119-121`,
`SharedMemoryReaderTable.cs:142-144`.

(a) Process A holds a 9 s transaction. After 1.5 s process B runs `new LiteDatabase("...;connection=shared")`:
`IOException: Protected Shared storage validation timed out.` after 5.1 s, for a read, a read-only read and an insert. 5.0.21: all three wait
7.7 s and succeed. Evidence: `run.log`, "holdtx 5" and "holdtx 6".

(b) First v6 start on a 150 MB file from 5.0.21 (600,000 documents, two indexes). The first process converts for 21 s. A second and a third process
fail after 5 s with `IOException: Shared bootstrap is busy.` Evidence: `mig.log`. This is the normal upgrade of an application with several
processes. The larger the file, the longer they fail.

Expected: wait as 5.0.21, or at least as long as the database's `TIMEOUT` (60 s), and then `LiteException` 120 (`LOCK_TIMEOUT`).
Connections that are already attached do wait, so only new openers are hit: tools, cron jobs, and web processes that open for each request with more than 1 s
between requests. Neither the limit nor the two messages appear in the migration guide or the release notes.

Fix: use the default `TIMEOUT` for both waits (the DMS wait next to them already uses 60 s) and throw `LOCK_TIMEOUT` with text that says another process
is writing or converting the database.

## 5. The guide's advice for .NET Framework next to .NET 8+ does not work (medium)

Where: top `docs/migration-v6.md:438`, `docs/release-notes.md:302-306`, `docs/shared-one-file-linger.md:104-111`.

A .NET Framework (or x86) process uses legacy coordination, a .NET 8+ x64 process one-file coordination. They refuse each other whenever both have the
file open. The guide's advice for "mixed .NET Framework/netstandard2.0 deployments" is `shared linger=0` on the .NET 8+ side.

Run with the netstandard2.0 build in one process and the net8.0 build in the other, both `connection=shared`, one connection idle:
- default: `Incompatible Shared coordination ABI family; stop all participants before switching.`
- `shared linger=0` on the .NET 8 side, as the guide says: the same refusal
- `shared one file=false` on the .NET 8 side: works, in both opening orders

Evidence: `b5.log`. A desktop program on .NET Framework next to a .NET 8 service is a typical reason to use `connection=shared`, and 5.0.21
handles it. The refusal is safe, but the user is given a setting that does not help, the table "If your code does one of these" has no row for this case, and
the exception names no setting.

Fix: in these three places name `Shared One File=false` for every .NET 8+ process as the setting for mixed runtimes and x86/x64 mixes, add a row to the first
table, and add the setting to the refusal text.

## 6. Copying `app.db` next to an idle Shared connection gives an old or empty backup (medium, documentation)

Where: top `docs/migration-v6.md:23-52` (the table "If your code does one of these") and `:438-439`.

Steps: a process opens with `connection=shared`, inserts 20 documents one by one and stays open, idle. A script copies `app.db`.
5.0.21: the copy has 20 documents, because each call ended with a checkpoint. v6: `app.db` is still 8 KB, the copy opens without any error and
has 0 documents. Evidence: `run.log`, "idle backup 5" and "idle backup 6".

Leaving commits in the log until 50 pages is by design, and the release notes explain how to back up. But the checklist that
promises "most code needs a recompile and nothing else" does not list it, and the two rows that mention copying are about the
time after `Dispose`; the second one even limits the problem to `DurableCommits=false`. A nightly copy script keeps running and nobody notices until the
restore.

Fix: a row in the first table: "Copies the `.db` file while a Shared connection is open: the newest commits are in `-log`; run
`Checkpoint()` and check that `-log` is empty, or copy both files as one snapshot".

## 7. Two connections of one process with different options are refused (medium)

Where: top `LiteDB/Client/Shared/SharedParticipantRegistry.cs` (`RequireCompatible`) and `LiteDB/Client/Direct/DirectHostSettings.cs:10-22`.

Steps: in one process open `filename=a.db;connection=shared;upgrade=true` and, while it is open, `filename=a.db;connection=shared`. The same with
`initial size=1MB` on one of them. Result: `InvalidOperationException: Incompatible Shared engine settings for an already-open physical database.
Close all facades and results before changing settings.` 5.0.21 opens both, and so does v6 itself on tmpfs or in a container's own file system, where legacy
coordination is used. Evidence: `run.log`, "inproc 5", "inproc 6", "inproc 6 tmpfs".

The reference section lists the options that must match, so the rule is documented, but it breaks an application whose parts (own code, a job library, a log
sink) each have their own connection string, and it is not in the checklist. `Upgrade`, `InitialSize` and `IndexMigrationLimitSize`
have no effect once the database is open. The message does not say which option differs, and the inner message talks about "Direct engine settings".
A wrong password also gives this error instead of `LiteException` 217 while the file is open elsewhere in the process, so a password prompt that catches 217 fails.

Fix: do not compare options that only matter when the file is created or converted; name the first differing option in the message (without values);
throw 217 for a different password; add a row to the checklist.

## 8. Linux: rename after `Dispose`, then open under the new name, is refused for up to 1 second (low)

Where: top `NativeAdmission.cs` (local conflict on `entry.Path`); docs `docs/release-notes.md:286-287` ("On Linux and macOS the operations succeed; the next open sees
the new file"), `docs/migration-v6.md:30` (names only Windows).

Steps: open, write and dispose `m.db` in Shared mode, `File.Move("m.db", "m2.db")`, open `m2.db` in the same process. Result: `IOException: Database
admission refused: this process still has the database open in another mode or under another path ...`. 5.0.21 works. Log rotation does this. It
goes away after the linger interval or with `ReleaseIdle("m.db")` before the move. Evidence: `run.log`, "move db after dispose".

Fix: when the local conflict is only an idle participant of the same file under another path, release it and go on; otherwise correct the two documents.

## 9. Missing file, read-only, Shared: the documented exception is wrong (low)

`docs/release-notes.md:845-846` and the exception row in `docs/migration-v6.md` say a missing file opened read-only now throws `LiteException` 101 and advise to change
the `catch`. That is true for Direct. With `connection=shared` it is still `FileNotFoundException` ("Database does not exist.", without the name in the text).
Evidence: `b6.log`. Fix: throw 101 in Shared too, or limit the sentence to Direct.

## Checked and fine
- Connection strings: 25 strings compared with 5.0.21, including quotes, `;` in names, Windows paths, unknown v4 keys, `cache size=5000`.
  All that worked still work the same; `password=` now works, where 5.0.21 threw.
- After `Dispose`: delete and recreate, delete the whole folder (it does not come back), copy and restore over the file.
- In one process: read-only next to writable, write while iterating, long reader next to a writer, file storage, 200 tasks, 50 databases, relative paths, collation, encryption.
- Read-only file and folder: same results as 5.0.21, except the documented need for `-lock` in a folder without write rights.
- .NET 8 and netstandard2.0 builds one after the other on the same file; a container's own file system and tmpfs (legacy coordination); 5.0.21 file to v6.

## Already gone at the top
Nothing in my area that I first saw at the head.

## Read, not read, not checked
- Read: the connection string, settings, admission, authority, envelope, participant registry, lease, lock file, range lock, wake and offline upgrade code at the
  top, the head diff of the structures folder, the documents named above and the decision register.
- Only skimmed or not read: writer tenure, reader table and publication internals, linger drain, the engine changes, most of the 100 test files (areas A, B, D).
- Not run: Windows, macOS, .NET Framework, ARM, x86. Finding 3 and the Windows remark in finding 1 are from the code. No repository tests were run or written; the evidence
  is from small programs. I did not test two accounts with the legacy protocol.
