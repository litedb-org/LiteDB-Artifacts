# PR #3132, focus A (data safety), Opus, round 1

Base `6db558e2b`, head `77713876f`, top `bce0a5431`, plus `67b60845d` (#3210).

Findings: critical 0, high 1, medium 1, low 1. No path was found that loses or damages committed data.
All three findings are of the kind "the database can no longer be opened in Shared mode"; the data file stays intact and Direct mode still opens it.

All tests below were small throwaway tests, run on .NET 8, Linux x64, at the top `bce0a5431`. None was run at the head; there the statement is from reading the code. One-file coordination is opt-in at the head and the default at the top.

---

## F1 (high): A Shared database that was moved, renamed or copied together with its `-shm` file can never be opened in Shared mode again

**Where**
- Head: `LiteDB/Client/Shared/SharedMemoryEnvelope.cs:83`, reached from `SharedMemoryAuthority.cs:196`.
- Top: `SharedMemoryEnvelope.cs:177`, reached from `DecodeForReuse` (:154), `SharedMemoryAuthority.cs:325` and `:161`. Unchanged in `67b60845d`.

**Steps**
1. Open `/a/x.db` with `connection=shared`, insert one document, close everything. `x.db-shm` stays on disk, by design. It holds a hash of the full path and the mutex name.
2. Rename folder `a` to `b`, or copy or restore the folder with all its files to another path.
3. Open `/b/x.db` with `connection=shared`.

**Wrong result**: `IOException: Shared coordination database identity/namespace mismatch.` on this open and on every later one, read-only opens included. The message names neither the file nor the remedy.
**Expected**: the database opens, as in 5.0.21, which has no such file. The opener at this point holds the bootstrap mutex and the exclusive DMS lock, so nobody else is attached and the old map has no value. A mismatch of the *file identity* is already handled this way: the map is reset.

`docs/shared-mode-safety.md:192` tells users who move or rename a database to do the same with its `-lock`, `-log` and `-readers` files. It does not mention `-shm`, and moving that one too is what causes the failure.

**Evidence (reproduced)**

Renamed folder:
```
System.IO.IOException : Shared coordination database identity/namespace mismatch.
   at SharedMemoryEnvelope.Decode(...) SharedMemoryEnvelope.cs:177
   at SharedMemoryAuthority.ReadExisting(...) SharedMemoryAuthority.cs:325
   at SharedMemoryAuthority.Open(...) SharedMemoryAuthority.cs:161
```
Copied folder, opens in this order:
```
copied, shared:                     IOException Shared coordination database identity/namespace mismatch.
copied, shared again:               IOException Shared coordination database identity/namespace mismatch.
copied, shared readonly:            IOException Shared coordination database identity/namespace mismatch.
copied, direct:                     count 1
copied, shared after direct:        IOException Shared coordination database identity/namespace mismatch.
copied, shared after deleting -shm: count 1
```
From reading the code only: the same happens when one file is used first under one path and later under another (host path, then container path), and when `EngineSettings.SharedMutexNameStrategy` changes so that the mutex name changes.

**Guard looked for**: `CanReuse` compares the namespace (`MatchesNamespace`) and would reset the map, but it is never reached, because `Decode` throws first. The refusal is intended and tested today: `SharedOneFileBootstrap_Tests.Replay_or_copied_path_cannot_authorize_another_database`. That intent (a foreign map must not authorize anyone) is also met by a reset. I found no entry in `docs/v6-decisions.md` that asks for a permanent refusal; D-01 is about two *live* processes with different `-shm` files.

**Confidence**: reproduced at the top, traced at the head.

**Fix**: when the opener is first (bootstrap mutex and exclusive DMS held), treat a namespace mismatch like an identity mismatch and reset the map. Keep refusing when a peer is attached, and name the `-shm` file in that message. Change the test above accordingly.

---

## F2 (medium): `-shm` is created with the first account's default file mode, so a second Unix account that may write the database is locked out of Shared mode for good

**Where**
- Head and top: `LiteDB/Client/Shared/DatabaseFileIdentity.cs:28` (`open(..., 0666)` cut down by the umask). No code gives `-shm` the mode or owner of the data file afterwards.

**Steps**
1. `x.db` has mode 0666, or a group or ACL that lets accounts A and B write it.
2. Account A opens it in Shared mode first. For example, an administrator runs a tool as root before the service starts. `x.db-shm` is created as 0644 with the usual umask 022, belongs to A, and stays after closing.
3. Account B opens the database in Shared mode for writing.

**Wrong result**: `UnauthorizedAccessException: Database access denied: …/x.db-shm` on every writable Shared open by B, until somebody changes or deletes the file.
**Expected**: whoever may write the database can use it in Shared mode. In 5.0.21 no file of this kind stayed behind.

The documentation covers the rights needed for `-lock` (read is enough) and `.litedb-admission`. I found nothing about B needing *write* access to `-shm`.

**Evidence (reproduced with a stand-in for the second account)**: I had no second account, so the test removed the write bits from `-shm`. The umask here is 002, hence 0664 instead of 0644.
```
x.db     = rw-rw-rw-
x.db-shm = rw-rw-r--        (the data file's mode is not carried over)
-- after chmod 0444 x.db-shm --
shared: System.UnauthorizedAccessException Database access denied: /tmp/rb-…/x.db-shm
direct: opened
```

**Confidence**: the file mode and the refusal are reproduced; the case with two real accounts is traced.

**Fix**: after creating `-shm`, give it the read and write bits of the data file (`fchmod`), and as root also its owner and group (`fchown`). Document that writers need write access to it. The `-log` file is created by the same kind of default and should be checked in the same change.

---

## F3 (low): Two valid but different envelope pages in `-shm` block Shared mode for good, even for a first opener with nobody attached

**Where**
- Head: `SharedMemoryAuthority.cs:199` ("Shared envelopes disagree.") and `:203` ("Shared map length disagrees with envelope.").
- Top: `SharedMemoryAuthority.cs:328` and `:332`.

**Steps**
1. The map is replaced: a reset by a first opener, or `Rekey` after a rebuild (top `SharedMemoryAuthority.cs:346`). Both envelope pages change in the page cache.
2. The power fails after the system has written one of the two pages to disk, but not the other. They are two separate 4 KB pages with no sync between them. The disk now holds one old and one new envelope, both with a valid checksum.
3. Open in Shared mode after the restart.

**Wrong result**: `IOException: Shared envelopes disagree.` on every Shared open until `-shm` is deleted by hand.
**Expected**: the first opener resets the map, as it already does for an interrupted publication.

A process kill cannot cause this. At the top `IsInterruptedPublication` handles every cut between two stores. It does not handle this state, and its comment lists "two different valid copies" as a deliberate refusal (B1-15-01). That reasoning does not consider power loss.

**Evidence**: the state on disk was constructed in a test (envelope page A from an earlier map, the rest from the current one):
```
System.IO.IOException : Shared envelopes disagree.
   at SharedMemoryAuthority.ReadExisting(...) SharedMemoryAuthority.cs:328
```
**Confidence**: refusal reproduced; that a power loss leaves this state is traced, not tested. The length message (`:332`) is traced only.

**Fix**: under the bootstrap mutex and exclusive DMS, reset the map in both cases instead of refusing.

---

## Already gone at the top

- A first opener killed while writing the envelope left a partial copy that every later open refused. Top: `IsInterruptedPublication`.
- A second opener next to a map that was not ready yet failed at once. Top: it waits.
- Leftovers of the earlier coordination format had to be removed by hand. Top: `SharedOfflineUpgrade`.
- The first opener took the WRITE lock without a retry while a killed holder's descriptor was still closing. Top: `abandonedOwner: true`.
- An open refused for a wrong password or collation left the map fenced for recovery. Top: the state is restored.

These five come from comparing the code of head and top; I did not run them at the head.

## Walked through, no defect found

For each step I asked what the next process sees if the current one dies there:
- write lock enter, commit publication, exit; slot reuse; structural begin and end; opted-out fence and its repair;
- WAL write, WAL sync, version publication; group commit;
- checkpoint and truncation next to live readers, salt change before truncation, WAL deletion only when alone;
- final close, linger, log sweep; takeover from a dead owner (mutex, WRITE lock, slot, reader records);
- reader registration against the reader scan; cached snapshots after slot reuse;
- header journal write and recovery;
- rebuild: guard file, each rename, guard removal, `Rekey`, and recovery after death at each of them;
- the differences of #3210 in `Client/Shared`, `Engine/Disk` and the transaction, lease, lock and snapshot services.

## What was read

- Head: the shared memory files (authority, envelope, layout, map, writer, reader table, read admission, readers) and the two one-file documents.
- Top: most of `LiteDB/Client/Shared`, `NativeAdmission`, `DatabaseFileLock` (parts), `WalIndexService` (including checkpoint, drain, opt-out repair), `DiskService` (flush, group commit, WAL write, checkpoint, dispose, header journal), `HeaderJournal`, `LiteEngine` open and close, `RebuildService`, `RebuildRecovery`, `MappedRebuildRecovery`, `docs/v6-decisions.md`, and parts of the migration and Shared safety documents.
- #3210: the diffs named above.

## Not read

- Most existing tests, so no judgement on how well the tests prove the safety claims.
- `SharedIdleStamp`, `SharedIdleTicker`, parking, `SharedWriterRequests`, `SharedExclusiveRequest`, the transaction handle code, most of `SharedMutexOwner`, `SharedMutexPin`, `WalChecksum`, `WalGeneration`, `HeaderJournal.LegacyTail`, `tools/` and scripts.
- #3210: `TransactionMonitor*`, the query and system collection changes.

## Could not be checked

- Real power loss, two real Unix accounts, two containers, Windows and macOS. All statements about them are from the code.
- Full disk on a copy-on-write file system (Btrfs, APFS): a store into the mapped `-shm` might raise SIGBUS although the space was reserved. This needs a separate mount; it is a question, not a finding.

## Checks run

`dotnet test LiteDB.Tests -f net8.0 --filter …ReviewA_Tests` through the shared lock, four tests written for this review. No existing test was run. The test file and all `bin`/`obj` folders were removed afterwards.
