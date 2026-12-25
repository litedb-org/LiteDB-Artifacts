# A-opus: review of #3174, focus A (data safety)

Reviewed at the top of the stack (`67b60845d`), diff `5f71605a3..39a63f931`. Line numbers are the top's unless "head" is written.

Findings: 0 critical, 0 high, 2 medium, 0 low. No way found to lose or damage committed data.

Both findings are Linux results (kernel 6.8, ext4, .NET 10). macOS follows the same code but was not run.

## 1. Medium: after the last Shared `Dispose`, a restore with `File.Copy(..., overwrite: true)` fails for 1 s on Linux, and the docs say it works

Code: `LiteDB/Client/Shared/SharedMemoryReaderTable.Linger.cs:472`, `LiteDB/Client/Shared/SharedSnapshotCache.cs:39-41`.
Docs: `docs/shared-one-file-linger.md:73`, `:76`, `:100`; `docs/release-notes.md:281-288`; `docs/migration-v6.md:30`, `:438`.

Steps (one process, default settings):

1. Open `a.db` with `Connection=shared`, read something, `Dispose`.
2. `File.Copy("template.db", "a.db", overwrite: true)` (or `File.Create("a.db")`).

Result: `IOException: The process cannot access the file '.../a.db' because it is being used by another process`, until the linger interval ends. Expected: it works, as in 5.0.21. The docs promise it for this system: "Overwrite in place, restore, template reset: the next open sees the new content", and "Linux and macOS do not refuse these operations".

Cause (partly traced): entering idle extends the cached read snapshot from 100 ms to the linger interval, and the snapshot holds open streams on `a.db`. On Unix .NET takes an advisory `flock` for its file streams: a shared one for a sharing open, an exclusive one for `FileShare.None`, which `File.Copy` (destination) and `File.Create` use. I did not check with a tool which descriptor holds the lock. The results fit: a last connection that only wrote does not cause the refusal, one that read does. `File.WriteAllBytes` works. Because it is a `flock`, other .NET processes should be refused too (not run).

Evidence: reproduced, `A-opus-tests/file-work-v6/rep6.log` (program beside it):

| | v6 default | v6 `shared linger=0` | v6 `ReleaseIdle` first | 5.0.21 |
| --- | --- | --- | --- | --- |
| last connection read, `File.Copy` over `a.db` | fails, works after 1005 ms | ok | ok | ok |
| last connection read, `File.Create(a.db)` | fails, works after 1003 ms | ok | ok | ok |
| last connection only wrote, `File.Copy` over `a.db` | ok | ok | ok | ok |

After the retry the content was right in every case. D-02 accepts refused file operations on Windows; it says nothing about Unix.

Confidence: reproduced (the cause: suspected in the detail named above).

Proposed fix: say in all four places that on Linux and macOS a .NET exclusive open (`File.Copy` over the file, `File.Create`, `FileShare.None`) is refused during the interval too, and that `ReleaseIdle` comes first on every system. In code, the alternative is to let an idle participant keep no open stream on the data file on Unix, at the price of a colder first read.

## 2. Medium: after the last Shared `Dispose`, moving the file and opening it under its new name fails for 1 s in the same process, and the docs say only Windows is affected

Code: `LiteDB/Client/Shared/NativeAdmission.cs:199` (the refusal), `LiteDB/Client/Shared/SharedParticipantRegistry.cs:252` and `:277` (release by path only).
Docs: the same places as finding 1.

Steps (one process, default settings), the usual "write a temporary file, then rename it":

1. Open `a.db.tmp` with `Connection=shared`, write, `Dispose`.
2. `File.Move("a.db.tmp", "a.db")`: works.
3. Open `a.db`, Shared or Direct.

Result: `IOException: Database admission refused: this process still has the database open in another mode or under another path (...)` until the interval ends. Expected: the open works, as in 5.0.21; the docs say "On Linux and macOS the operations succeed; the next open sees the new file".

Cause (traced): native admission is keyed by the file's identity and still holds the entry of the idle participant under the old path. The open first releases an idle participant of its own path. The idle participant is registered under the old path, so nothing is released and the entry conflicts. `ReleaseIdle("a.db")` after the move looks up the new path as well, so it cannot help either; only the old name or `ReleaseAllIdle()` does. The message does not name linger or either call.

Evidence: reproduced. `A-opus-tests/file-work-v6/rep6.log`: fails, works after 1024 ms; ok with `shared linger=0`, ok with `ReleaseIdle` on the old name before the move, ok on 5.0.21. `A-opus-tests/file-ops/ops.log`: the same refusal for a Shared and a Direct reopen, durable and non-durable, with and without a password (8 of 8 cases).

Confidence: reproduced.

Proposed fix: when admission meets a local entry with the same file identity under another path, release that entry's participant if it is only idle, and try once more. Otherwise correct the docs as in finding 1 and name `ReleaseAllIdle()` in the message.

## Looked at and not reported as findings

- Two writable connections of one process that are disposed at the same moment can each see the other as still there, so both skip the idle checkpoint. Next to an attached read-only process the WAL then stays until the next writable open. Nothing is lost, and event 2 is meant to report it. By reading only.
- `Rebuild` that finds itself alone at once does not look at native admission. A process that is just leaving can still hold it for a moment, and the replacement is then refused. No damage. By reading only.

## Already gone at the top

Nothing.

## What I ran

All on Linux x64, net10.0, Release, through the shared lock. No test of the repository was run.

- `kill-check`: four processes write, read and checkpoint one file in Shared mode with durable and non-durable commits, some opens in Direct mode, and are killed at random. It checks that every acknowledged transaction is there and that none is partial.
  - with Direct opens and `Rebuild`, 45 s: 67 kills, 578 acknowledged, 0 missing, 0 partial.
  - with a password, Direct opens and `Checkpoint Syncs=2`, 40 s: 57 kills, 297 acknowledged, 0 missing, 0 partial.
  - The exceptions were refusals next to another process (Direct open, `Rebuild`) and one read-only open before the file existed (`m1-errors.txt`, `m2-errors.txt`). Three `Rebuild` calls were refused; how many succeeded was not counted.
  - A killed process keeps the system's file cache. This says nothing about power loss.
- `file-ops`: file work inside the linger interval, 75 cases. 59 pass: delete and recreate (all files, only `.db`, the folder), deleted `-shm`, replacement by rename, copy of `.db` with `-log`, touched time stamps, rebuild with password or collation, changed pragmas. The 16 failures are findings 1 and 2, 8 each.
- `file-work-v6`, `file-work-5.0.21`: the evidence of the findings.

## What I read

- In full: the linger, parking, idle stamp, lease, ticker, log sweep, exclusive request, final close, participant registry, mapped reader table, authority, writer, maintenance and truncate files of `LiteDB/Client/Shared`; `WalGeneration.cs`, `WalChecksum.cs`, `EngineSettings.Fingerprint.cs`, `WalIndexService.Checkpoint.cs`; `docs/checkpoint-modes.md`; `docs/shared-one-file-linger.md`.
- As a diff or in part: the rest of `LiteDB/Client/Shared`, `DiskService*`, `HeaderJournal*`, `LiteDatabase*`, `ConnectionString*`, the Direct host, `docs/v6-decisions.md` (long rows cut), `docs/release-notes.md` and `docs/migration-v6.md` (the parts on linger and file work).
- Tests: `SharedLingerOptedOutLog_Tests.cs` and `SharedLingerNonDurableReuse_Tests.cs` in full.

## What I did not read or could not check

- The other 30 linger test files (names and searches only), the checkpoint mode and power-loss tests, the benchmark and release evidence, the workflows, the rest of the migration guide.
- Windows and macOS: nothing was run there.
- Power loss: the order of writes and syncs, mode 2 and mode 1 included, was checked by reading only.
- Whether the file is untouched after a refused `File.Copy` or `File.Create` was not checked separately; the retry replaced it.
