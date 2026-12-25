# PR #3174, focus B (concurrency and lifetime), Opus 5.6

Base `5f71605a3`, head `39a63f931`. "Top" = `bce0a5431` merged locally with `67b60845d` (#3210).
All runs were on Linux at the top. At head I compared the code by reading; the relevant lines are the same there.
Result: 0 critical, 0 high, 2 medium, 1 low.

## B1. Two writable connections of one process that are disposed at the same time both skip the idle checkpoint; next to a read-only process the data file stays incomplete

- Severity: **medium** (no commit is lost, the WAL stays authoritative; `.db` alone is stale without a time limit)
- Head `LiteDB/Client/Shared/SharedEngine.Linger.cs:60`, `SharedMemoryReaderTable.Linger.cs:138`; top `SharedEngine.Linger.cs:65`, `SharedMemoryReaderTable.Linger.cs:138`
- Confidence: **reproduced** (the cause is from reading the code)

Steps (defaults, one-file Shared):
1. Process R has the database open with `connection=shared;readonly=true` and does nothing.
2. Process W has two (or four) `LiteDatabase` objects on the file, each on its own thread. Each inserts one document.
3. The threads call `Dispose` at the same time. After all have returned, copy `.db` alone.

Wrong result: the copy lacks the commits, and `-log` keeps them. It stays so after the linger interval, as long as R stays open and nobody opens and closes the file for writing.

| Dispose | Connections | Rounds (two runs) | Incomplete `.db` after the last `Dispose` |
|---|---|---|---|
| one after another | 2 | 100 | 0 |
| one after another | 4 | 100 | 0 |
| at the same time | 2 | 200 / 100 | 199 / 99 |
| at the same time | 4 | 200 / 100 | 197 / 100 |

In the first incomplete round of each row, `.db` was still incomplete 2.5 s later. Without process R, 0 of 200 rounds were incomplete.

Expected: `docs/shared-one-file-linger.md:308-335` says a copy of the data file alone, taken after the last writable leaver's `Dispose` returned, holds every commit ("for example for a reporting tool next to a service that has just written and exited"). The listed exceptions do not include this case.

Cause: `IdleCheckpoint` runs before the connection leaves the participant, and it returns when `LastWritableFacade` (`_writableFacades == 1`) is false. Two leavers both read 2, both skip, then both leave. The doc solves this race between processes (leaving word, lines 389-391) but not between connections of one process. The participant's later close is not alone (R is attached), so it does not complete the file either.

Evidence: `B-opus-tests/concurrent-dispose/` (`Program.cs`, `run3-first.out`, `run3.out`).

Fix: under the participant's `_gate`, let each writable leaver mark itself as leaving before the check, and let the last one to mark itself run the step. A test needs two threads and a read-only peer process.

## B2. Linux and macOS: after `Dispose`, a renamed or moved database cannot be opened under its new name for the linger interval

- Severity: **medium** (ordinary code that worked in 5.0.21 throws; ends by itself after 1 s by default, or after the configured linger)
- Head `LiteDB/Client/Shared/NativeAdmission.cs:142-144`; top `NativeAdmission.cs:136-138`; docs at both: `docs/shared-one-file-linger.md:100`, `docs/migration-v6.md:30`
- Confidence: **reproduced** on Linux; macOS traced only

Steps, default settings:
1. `using (var db = new LiteDatabase("filename=a.db;connection=shared")) { insert }`
2. `File.Move("a.db", "b.db")` (or `Directory.Move` of the folder)
3. Open `b.db`, Shared or Direct, in the same process.

Wrong result: `IOException: Database admission refused: this process still has the database open in another mode or under another path (...). Incompatible local Direct/Shared access or database alias.` It works after 1.2 s, and at once with `shared linger=0`.

A lingering process has the same effect on another process that moves and opens the file. Shared: "The physical database is already open through a different canonical path" at 1, 402 and 806 ms, OK at 1219 ms. Direct: "another process holds incompatible Direct/Shared access" at 1, 402 and 802 ms, OK at 1203 ms. The new name has no `-shm`, so the opener cannot ask the idle peer to leave, and `ReleaseIdle` in the moving process cannot help.

Expected: the open succeeds. The linger doc says "Linux and macOS do not refuse these operations; the next open validates the files and sees the new state". `migration-v6.md:30` names the effect of a move for Windows only. `migration-v6.md:438` does say to call `ReleaseIdle` before moving, but as "required on Windows".

Cause: `NativeAdmission.Entries` is keyed by file identity and an entry remembers its path; the idle participant keeps its entry. `ReleaseIdleForOpen(new name)` looks in a registry keyed by path, finds nothing, and the path comparison refuses. After a directory move, `ReleaseIdle(old name)` throws `DirectoryNotFoundException`, so only `ReleaseAllIdle` helps.

Evidence: `B-opus-tests/ReviewLingerMove_Tests.cs` (the 3 linger cases fail, the 2 `linger=0` cases pass; `xunit.out`), `B-opus-tests/move/run1.out`, last lines of `concurrent-dispose/run3-first.out`.

Fix: when the entry found by identity has another path and only an idle participant holds it, release that participant (outside the admission gate) and retry once. For another process, document that a rename needs `ReleaseIdle` in every lingering process, on all platforms.

## B3. A Direct open that meets the end of a peer's own drain gets one retry and no release tail

- Severity: **low** (a refusal in a very short window; opening again works)
- Head `LiteDB/Client/Shared/SharedExclusiveRequest.cs:101-103`; top `:110-112`; the peer's order: `SharedMemoryReaderTable.cs:260-261` (top `:261-262`)
- Confidence: **reproduced with a forced schedule only**. 1236 natural attempts around the expiry on Linux all succeeded.

Steps: a peer process's linger interval ends. It retires the map, releases slot, DMS and bootstrap mutex, and is then delayed before `_admission.Dispose()`. A Direct open in another process is refused by the native lock, finds no Ready map, takes the "no-authority" path, tries once more at once, and throws "another process holds incompatible Direct/Shared access". The test holds the peer for 50 ms at `admission-release`.

Expected: the open succeeds, as `docs/shared-one-file-linger.md:77` says ("succeeds after at most one tick and a short drain"). The path for a peer that was asked to leave waits `ReleaseTail` (250 ms, 1000 ms on Windows) for exactly this trailing release. Whether Windows meets the window more often was not checked.

Evidence: `B-opus-tests/ReviewLingerExpiry_Tests.cs`, `xunit.out` (outcome `no-authority`); harness of the natural runs in `B-opus-tests/natural-expiry/` (its output was not kept).

Fix: when the coordination file exists and its map is retired, retry within `ReleaseTail` in the no-authority path too.

## Already gone at the top

None.

## Seen, not introduced by this PR

- While another process runs a normal `Rebuild`, an open can fail with "Rebuild recovery is incomplete ... restore a complete database before removing this marker" (5 times in a 40 s stress run in which no process was killed). `RebuildRecovery.cs` and `MappedRebuildRecovery.cs` are unchanged between base and head, so this belongs to an earlier phase. Not examined further.

## Checked without a finding

- Multi-process stress, 2 databases, insert/read/read-only/transaction/rebuild/Direct/`ReleaseIdle`: 40 s with 3 processes and equal settings, 40 s with 4 processes, mixed settings and 52 kills. No acknowledged document missing, no hang, longest operation 824 ms (`B-opus-tests/stress/run2.out`). It also had many refusals ("in another mode", "another process holds", "incompatible settings", "only participant"). The harness makes such conflicts on purpose; I did not check each one for being justified.
- Process exit while lingering with `shared linger=60000`: 11-16 ms, `-log` gone.
- `File.Replace`, delete and re-create of the directory: OK.
- By reading: lock order (participant gate, then ticker lock or admission gate, never the reverse), ticker start/stop and lanes, the cap of 8, drain against adoption, leaving word against in-use check between processes, late lease release and finalizer path, exclusive request deadlines.

## What was read

`LiteDB/Client/Shared/`: SharedConnectionLease, SharedEngine (Linger, Parking, main file, Disposal, OneFile, PinRelease, CoordinatedReads, Waiters; Handles, Calls, Readers and Transactions in part), SharedIdleTicker, SharedIdleStamp, SharedLogSweep, SharedMemoryFinalClose, SharedMemoryReaderTable (all parts), SharedMemoryReaders, SharedParticipantRegistry, SharedExclusiveRequest and its view, SharedProtectedSnapshot, SharedSnapshotCache, SharedMemoryAuthority, SharedMemoryMaintenance, SharedMemoryReadAdmission, SharedMutexPin, SharedMutexTurnstile, SharedNamedMutexWait, SharedMainMutex, SharedWriterTenure, SharedWriterRequests, NativeAdmission (Folder in part, Storage not), DirectProcessHost in part. Diffs base to head of LiteDatabase, DiskService, WalIndexService checkpoint, TransactionWaitBudget, DatabaseFileLock. `docs/shared-one-file-linger.md` lines 1-760; `migration-v6.md` and `v6-decisions.md` by search.

## What was not read

Release evidence, CI, benchmarks, SharedDiagnostics, the linger document after line 760, most of the PR's own tests.

## What could not be checked

- Windows and macOS behaviour (locks that trail a close, delete sharing), .NET Framework peers, Native AOT.
- The tests and harnesses ran at the top only, not at head.
- During this review my first build let a compiler server inherit `build-1.lock`, which blocked that lock for about 5 minutes. I shut down that server (my own process); later runs used `flock -o` without a compiler server.
