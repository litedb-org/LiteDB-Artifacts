# PR #3146, focus B (concurrency and lifetime), Opus reviewer

Head `d1492819f`, top `bce0a5431`. Three findings: 1 high, 1 medium, 1 low.
"Reproduced" means a small console program on Linux x64 (net8+), built against head, top and,
where noted, the real 5.0.21 package. The machine was shared and the processes ran under `nice`,
so times show order of magnitude only.

---

## 1. Opening a Shared database fails with `IOException` after 5 seconds when another process is busy; 5.0.21 waited

**Severity: high.** Ordinary use stops with an error that 5.0.21 did not give. No data is lost and a
retry works, so "medium" is defensible if you weigh the retry more.

**Places**

| | head | top |
|---|---|---|
| 5 s limit for validation when attaching | `SharedMemoryAuthority.cs:28`, `:231-234` | `SharedMemoryAuthority.cs:28`, `:247-250` |
| throws "validation timed out" (request turn) | `SharedMemoryAuthority.cs:45` | same |
| throws "validation timed out" (turnstile/main) | `SharedMemoryReaderTable.cs:127-129` | `SharedMemoryReaderTable.cs:142-144` |
| 5 s limit for the bootstrap mutex | `SharedMemoryAuthority.cs:103-105` | `SharedMemoryAuthority.cs:119-121` |

Both limits are hit inside `new LiteDatabase(...)`. They are fixed: `Timeout`/`TIMEOUT` does not
change them. An operation on an already open connection waits 60 s for the same holder.

**Case a: the other process holds the writer for more than 5 s**

1. Process A: `BeginTrans`, insert, 8 s of work, `Commit`.
2. Process B, 2 s later: `new LiteDatabase("filename=...;connection=shared")`.

| Build | Process B |
|---|---|
| 5.0.21 | opened at 34 ms; its `Count` returned at 6198 ms, after A committed |
| head | `IOException: Protected Shared storage validation timed out.` at 5088 ms |
| top | the same at 5120 ms |

A committed normally at about 8.2 s in all runs. By trace, any single operation longer than 5 s does
the same (a bulk insert, `EnsureIndex` on a large collection), because the tenure can only end
between operations. Programs that open the database per request or per job meet this most.

**Case b: the first opener is still migrating or recovering**

The first opener keeps the bootstrap mutex during `validateStorage`, which includes converting a
5.x file and WAL recovery. Two processes opened the same 5.0.21 file (200,000 documents, 6 indexes,
199 MB) 1 s apart:

| Build | Second process | First process |
|---|---|---|
| head | `IOException: Shared bootstrap is busy.` at 5087 ms | opened at 26.6 s |
| top | the same at 5064 ms | opened at 30.8 s |

This is the first start after the upgrade for anyone with two processes on one file.
By trace (not run), a final close that checkpoints a large WAL also keeps the bootstrap mutex and has
the same effect on an opener (`SharedMemoryFinalClose.cs:25` at head, `:62` at top).

**Expected:** the open waits as 5.0.21 did, or at least as long as any other operation (60 s /
`TIMEOUT`), and then fails with `LOCK_TIMEOUT`.

**Is it a settled decision?** `docs/shared-one-file-ownership.md` (top, line 357) records the 5 s attach
limit as internal behaviour, and `SharedWriterTenureAttachLimit_Tests` asserts it. I found nothing
about it in `docs/v6-decisions.md`, `docs/migration-v6.md` or `docs/release-notes.md`, so a user
moving from 5.0.21 is not told.

**Confidence:** reproduced at head and top, both cases; compared with 5.0.21 for case a.

**Proposed fix:** use the normal operation timeout for both waits. If the limit is to stay, put it in
the migration guide and report it as `LOCK_TIMEOUT` with the holder's reason.

---

## 2. On Windows, a second account in the same session cannot open the database: the wake event has no access rule

**Severity: medium.**

**Place:** `SharedWakeSignal.cs:26-27` (head and top; the file is the same).

`new EventWaitHandle(false, AutoReset, "LiteDB.Shared.Wake." + authority)` uses the default security
descriptor and a session-local name. The mutexes of the same protocol deliberately allow everyone
(`SharedMutexFactory.cs:55` at head, `:96` at top: `D:(A;;GA;;;WD)`).

**Steps**

1. Service A (account 1) has the database open in Shared mode; the event exists.
2. Service B (account 2, also session 0, with file permissions on the database) opens it. The same
   applies to two IIS application pools, or an elevated and a normal process of one desktop session.
3. The constructor asks for modify access on an existing event whose default DACL names only
   account 1, SYSTEM and administrators. Windows refuses.

**Result:** `UnauthorizedAccessException` from the `SharedMemoryMap` constructor, so the open fails.
A read-only open tries the legacy fallback, which is refused beside a live one-file participant.

**Expected:** the open succeeds, as the world-accessible mutexes intend. In different sessions it does
succeed: the names do not meet, and the 20 ms poll covers the lost wake.

**Related, suspected only:** on macOS `sem_open` with mode 0666 is reduced by the umask, so another
account may get `EACCES` and the same failed open.

**Confidence:** traced; not run, no Windows machine here. The access check in step 3 is Windows
behaviour I know, not something I observed in this review.

**Proposed fix:** create the event with the same descriptor as the mutexes, or treat a refused event
as "no native wake" and rely on the poll.

---

## 3. Disposing a retained result after its connection throws `ObjectDisposedException`

**Severity: low.** The result is already released and no data is affected, but `Dispose` throws, which
can hide the original exception in a `using` block.

**Steps**

```csharp
var reader = db.GetCollection("c").Query().ForUpdate().ExecuteReader();
reader.Read();
db.Dispose();
reader.Dispose();   // ObjectDisposedException: 'SharedMemoryMap'
```

| | `shared linger=0` | default linger (1000 ms) |
|---|---|---|
| head | throws | throws (head has no linger) |
| top | throws | does not throw when disposed at once; by trace it throws once the interval has passed (not run) |

**Path:** `SharedDataReader.Dispose` → `CloseDatabase(use, hold: true)` → `SharedMutexPin.Exit`
(head `:197`, top `:271`) → `SharedWriterTenure.ShouldEnd` (`:67`) → `SharedWriterRequests.HasPressure`
(head `:156`, top `:162`) → reads the map that `db.Dispose()` has already unmapped. `Exit` guards only
the wake with `_accepting`, not `ShouldEnd`.

**Expected:** `Dispose` after the connection does nothing.

Passed on both builds: a plain streaming reader, and a reader inside an explicit transaction.

**Traced, not reproduced:** if `reader.Dispose()` runs on another thread exactly while the last
`db.Dispose()` unmaps, the read can pass the disposed check and then touch unmapped memory, which
ends the process. The window is very small; the severity above does not count it.

**Confidence:** reproduced at head and top (the exception).

**Proposed fix:** in `Exit`, evaluate `ShouldEnd` only while `_accepting`.

---

## Already gone at the top

Nothing.

## Tested and not confirmed

A writer killed (SIGKILL) while it held main, its abandonment noticed first by a cold reader, then a
new writer. I suspected "main mutex / WRITE ownership mismatch". Three real processes, 1500 MB resident
in the victim, 6 runs each on head and top: the reader and the writer succeeded every time, within
about 340 ms of the kill.

## Considered and dropped

Guarded in code, documented, or negligible: requests that expire while their thread is starved;
different `TickCount64` clocks between processes; request records left from before a reboot;
lost wakes (20 ms bound); ARM64 ordering (every mapped word goes through a full-fence `Interlocked`
operation); 32-bit and .NET Framework processes (they use the legacy family, and mixing is refused);
lock order between the holder thread, the turnstile, main and WRITE (no cycle found); 5.0.21 processes
beside v6 (documented as unsupported).

## What I read

- `LiteDB/Client/Shared/` at head and/or top: the writer requests, tenure, wake, pin, turnstile, main
  mutex, map, authority, envelope, reader table (and linger), final close, maintenance, truncate, lock
  file, range locks, participant registry, snapshot cache, transaction ownership, `SharedDataReader`,
  and the `SharedEngine` parts.
- `NativeAdmission` diff, `SharedCoordinationFilesOfflineUpgrade`, `SharedPlatformAllocation`,
  `SharedWalReport`, `MappedRebuildRecovery` at head: read once, for locking only.
- `WalIndexService` drain and checkpoint, `CheckpointBackoff`.
- Most of `docs/shared-one-file-ownership.md`, parts of `docs/shared-mode-safety.md` and
  `docs/shared-mapped-operations.md`; searches only in the release notes, migration guide and v6 decisions.
- 5.0.21 `SharedEngine`, first part.

## What I did not read

Most of the rest of the `LiteDB/Engine` diff, almost all of the 25,000-line test diff (only the attach
limit and platform wake tests), `tools/`, `scripts/`, and the CI documents.

## What I could not check

- Anything at runtime on Windows, macOS, ARM64 or in a 32-bit process. Those parts are read only.
- The repository's own test suite was not run (rule of the brief).
- Long-running fairness between many writers (no stress runs allowed); read only.

The probe program (modes `long`, `open`, `late2`, `victim`, `peer`) is in `B-opus-probe.cs.txt` beside this file.
