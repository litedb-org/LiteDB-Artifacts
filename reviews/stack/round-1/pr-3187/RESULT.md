# PR #3187 (phase 7, storage support), round 1: result

Base `b4bd009b5`, head `bb3e305e0`. Line numbers are at the top `15992ab07` (#3210). "Reproduced by me" means a run of mine at `15992ab07`, unless
it says otherwise. Tests are in `tests/`, my logs in `lead-evidence/`.

## 1. Verdict

**Highest valid severity: high. New findings: 0 critical, 1 high, 7 medium, 10 low.** One more medium is known and already fixed on a branch
(#3131 M1), one known limit has an important addition (K2). Two reported claims were rejected in the form they were made.

The PR's own core (native admission on local storage, refusal by default, D-33 on macOS FAT/exFAT) held up. The high finding and four mediums
(H1, M1, M3, M6, and the parser in M4) sit in code from lower layers; they surfaced here.

All eight reviewers delivered:

| Area | Opus 5.6 high | gpt-6.1-sol high |
|---|---|---|
| A data safety | `A-opus.md`: 7 | `A-sol.md`: 2 |
| B concurrency | `B-opus.md`: 5 | `B-sol.md`: 1 |
| C users, platforms | `C-opus.md`: 6 | `C-sol.md`: 4 |
| D whole diff, tests | `D-opus.md`: 4 | `D-sol.md`: 2 |

`A-sol`, `B-sol` and `D-sol` ran no test, because no build slot came free for them. I ran the deciding tests myself.

## 2. Valid findings

### H1 (high): Shared on Linux and macOS: after the file is replaced or deleted, an open connection confirms writes that are lost
- **Where:** `LiteDB/Client/Shared/SharedEngine.cs:144` (`OpenDatabase` reuses the kept writer without looking at the path). Older than this PR.
- **Steps:** default `Connection=Shared`, keep the connection open and idle. Rename a backup over `x.db`, or delete `x.db`. Write 30 documents
  through the open connection.
- **Wrong result:** the write succeeds. After the rename the connection does not even see its own 30 documents. After reopening, 0 of 30 are there.
  This does not end until the connection is closed.
- **Expected:** as 5.0.21 (30 of 30), or an error.
- **Evidence, reproduced by me:** `tests/LeadReplace_Tests.cs` F1, `lead-evidence/lead-run2.log`; with the public API only, against the real
  5.0.21 package: `tests/platform/` (`restore`). `Shared One File=false` keeps all 30. On Windows the rename is refused ("Access to the path is
  denied") and nothing is lost (`hosted-windows.log`). macOS was not run: same code, same rename rules.
- **Severity:** kept at high, and this is the one debatable rating. The migration guide says to replace files "only as a set while no process has the
  database open" (`migration-v6.md:127`). But it does not say that 5.0.21 allowed it, the loss is silent, and it goes on for as long as the service runs.
- **Fix:** before a kept writer is used again, compare the file at the path with the admitted identity (one `stat`); if they differ, stop the
  connection with a clear error. Add a row to the migration guide.
- **Found by:** A-opus.

### M1 (medium): outside macOS FAT/exFAT, a replaced database gets a second owner on the same path and WAL
- **Where:** `NativeAdmission.cs:130` (looks up the file identity only); `RequireOwnPath` checks only macOS FAT/exFAT.
- **Steps, one process on Linux:** Direct connection A is open; a backup is renamed over `x.db`; Direct connection B opens `x.db` and is admitted;
  both write; both close cleanly.
- **Wrong result:** 0 of the 400 documents that B committed are left. 5.0.21 loses them too. A-opus also shows an old *legacy Shared* connection whose
  close removes the live WAL of the new database: 300 commits lost, which 5.0.21 kept.
- **Expected:** B is refused as an alias, as this PR does on macOS FAT/exFAT.
- **Evidence, reproduced by me:** F2 in `LeadReplace_Tests.cs`, `lead-run3.log`. If A does not write after the rename, nothing is lost (`lead-run2.log`).
  The legacy Shared case: `A-opus-evidence/scenarios-top-15992ab07.txt`, not repeated by me.
- **Fix:** refuse when another entry of this process has the same canonical path and another identity. One sentence in `storage-support.md`.
- **Found by:** A-opus.

### M2 (medium): with the opt-in, Direct and Shared in one process are two writers, although the API documentation says they share one engine
- **Where:** `NativeAdmission.Storage.cs:114` (a Shared open returns null and leaves no entry); claim in `AdmissionMode.cs`, `UnsafeSharedStorage`.
- **Steps:** `Admission=unsafe-shared-storage` on network storage; a Direct connection is open; a Shared connection of the same process writes 50
  documents and closes; the Direct one writes 50.
- **Wrong result:** Direct 0 of 50, Shared 50 of 50, no error. 5.0.21 does the same. On local storage v6 refuses the second open.
- **Evidence, reproduced by me** with forced network storage on Linux: F3, `lead-run2.log`. On a real Windows SMB share the share mode refuses the
  Shared open, so nothing is lost there (`hosted-windows.log`).
- **Fix:** register the Shared open as an unlocked entry, so that the existing refusal applies in both orders. Correct the XML text.
- **Found by:** A-opus.

### M3 (medium): Windows: RAM disks such as ImDisk cannot be used at all, also not with the opt-in
- **Where:** `DatabaseFileIdentity.cs:144` (`CanonicalPath` throws when `GetFinalPathNameByHandleW` fails). Older than this PR, but this PR lists RAM
  drives as local storage.
- **Steps:** open or create `R:\x.db` on an ImDisk drive (NTFS).
- **Wrong result:** "Canonical database path failed (native error 1). Database admission requires working OS locks …", in Direct, in Shared and with
  `Admission=unsafe-shared-storage`. No setting helps. 5.0.21 works on the same drive.
- **Evidence, reproduced by me** on a hosted Windows runner with ImDisk: `hosted-windows.log`, block "ImDisk". OSFMount: from user reports only.
- **Fix:** on error 1 keep the full path as the canonical path; the file identity still keys the lock.
- **Found by:** A-opus, C-opus.

### M4 (medium): of two mounts on one mount point LiteDB reads the covered one
- **Where:** `DatabaseVolumePolicy.cs:226` (`Mount`: stable sort, takes the first of equal length).
- **Steps:** an `ntfs-3g` drive mounted by a systemd automount (`x-systemd.automount`), or over any other mount.
- **Wrong result:** a local NTFS drive is refused as virtual storage, against D-30. The other way round, on platforms without the native lock ABI, an
  automounted NFS or SMB share counts as local and opens without the opt-in, against D-27.
- **Evidence, reproduced by me:** a real `ntfs-3g` drive on a hosted runner opens when nothing lies below it and is refused as "virtual storage
  (tmpfs)" when a mount lies below it (`hosted-linux-ntfs3g.log`). `Stacked_mount` in `LeadMore_Tests.cs` shows the wrong line for a real `autofs`
  mount (`lead-run4.log`). The NFS case is traced.
- **Severity:** A-opus said low, C-opus medium. Medium, because it breaks two decisions and one direction accepts what must be refused.
- **Fix:** take the last of the equally long matches.
- **Found by:** A-opus, C-opus.

### M5 (medium): the opt-in warning calls trace listeners inside the process-wide admission lock and can block the process for good
- **Where:** `NativeAdmission.Storage.cs:117`, called under `lock (Gate)` from `NativeAdmission.cs:103`.
- **Steps:** a trace listener stores messages in a LiteDB file that it opens per message. Thread A traces something while thread B opens an
  opted-in database for the first time.
- **Wrong result:** both wait for each other for ever, and so does every later open and close of any file database in the process.
- **Evidence, reproduced by me** with B-opus's test (a hook fixes only the order of events): `lead-run2.log`, "after 15 s: … done=False" three times.
- **Severity:** at the low end of medium: it needs such a listener and an unlucky moment, but it never recovers. `VectorRepairDiagnostics` already
  follows the rule "never invoke them inline".
- **Fix:** report after the lock is released, or queue the report as `VectorRepairDiagnostics` does.
- **Found by:** B-opus.

### M6 (medium): a share that stops answering blocks opens and closes of local databases too
- **Where:** `NativeAdmission.cs:103-129`: the file calls run under the process-wide lock, which `Dispose` (`:324`) needs as well.
- **Steps:** a process uses local databases and one on a hard-mounted share. The server stops answering while a thread opens the file there.
- **Wrong result:** every open and `Dispose` of the *local* databases waits until the server is back.
- **Evidence, reproduced by me** with B-opus's test, which simulates the hanging call: `lead-run3.log`. No real NFS server was used. It needs an open
  shortly after the server went away; with an empty attribute cache the thread waits before the lock and does no harm.
- **Fix:** open and classify the file before the lock is taken, or use one lock per path.
- **Found by:** B-opus.

### M7 (medium, docs): the migration guide sends Azure App Service users to storage that is emptied on restart
- **Where:** `docs/migration-v6.md:205`: "keep the database on the instance's local disk (`/tmp`, `D:\local`)", introduced as "the better fix".
- **Wrong result:** a user who follows it can lose the whole database at the next restart or move to another instance. Microsoft describes both places
  as temporary (`C-sol-evidence/azure-storage-facts.md`). The next row, "instance storage" on AWS, needs the same warning.
- **Fix:** say that these places are only for data that may be lost; for real data name the opt-in with one writer.
- **Found by:** C-sol.

### Low

| # | Finding | Where | Evidence | Found by |
|---|---|---|---|---|
| L1 | `CoordinatedEngine` accepts checkpoint modes 2 and 1 on opted-in storage; the docs and Direct refuse them, and `$database` gives no reason. Lowered from medium: it needs three experimental or unsafe options at once | `NativeAdmission.Storage.cs:159` | reproduced by me, `lead-run4.log` | C-sol |
| L2 | Platforms without the native lock ABI: opening through a file symlink fails with "File is not a valid LiteDB database …". Nothing is damaged. What is left of two rejected claims (section 4) | `DirectProcessHost.cs:76` | reproduced by me, `lead-run1.log` (at `bce0a5431`) | A-sol, D-sol |
| L3 | The netstandard2.0 build does not follow symlinks on those platforms, so a link into a network share opens without the opt-in, with a warning. Lowered from medium: an old or rare platform, an old runtime and such a link together | `NativeAdmission.Unqualified.cs:106` | reproduced by C-sol, code read by me | A-sol, C-sol |
| L4 | A create that is refused because locks are not enforced leaves an empty `test.db`; the docs say nothing is left | `NativeAdmission.cs:128` | reproduced by me, `lead-run2.log` | B-opus |
| L5 | The once-per-file warning filter keeps every path for the life of the process | `AdmissionDiagnostics.cs:15` | traced | B-opus |
| L6 | UBIFS (embedded ARM boards), eCryptfs and AUFS are local but refused as "unknown", against D-23 | `DatabaseVolumePolicy.cs`, `ClassifyLinuxType` | traced | A-opus, C-opus |
| L7 | The step that registers a FAT/exFAT file again after a rebuild has no test: without it all 107 selected tests pass. The product itself worked in my run on real Windows FAT32 and exFAT | `NativeAdmission.Replacement.cs:133` | D-opus's run; `hosted-windows.log` | D-opus |
| L8 | The `storage-admission` job filters out four tests that apply there and pass; the ledger says otherwise | `_reusable-ci.yml:993` | D-opus's run, filter checked by me | D-opus |
| L9 | "Lock calls not supported" and "`fstatfs` denied" have documented results but no test | `DatabaseFileLock.cs:380`, `DatabaseVolumePolicy.cs:50` | D-opus's run | D-opus |
| L10 | Docs: `admission` is missing from the reserved keys; GlusterFS is listed as network, the code reports virtual | `connection-string-parsing.md:14`, `storage-support.md:51` | read by me | C-opus |

## 3. Already gone, known

- **Already gone at the top:** B-sol noted that a Shared writer could join a read-only admission and fail to convert it (EBADF). Not checked by me.
- **K1, known as #3131 M1 (medium):** rebuild, auto-rebuild and the v4 upgrade fail with the opt-in. Six of the eight found it (all but A-opus and A-sol).
  Fixed on `v6/review-fixes-admission`. New here:
  - It also happens on a real Windows SMB share, where 5.0.21 rebuilds (`hosted-windows.log`).
  - The CI job `storage-admission` cannot see it, because `LITEDB_TEST_ADMISSION` gives the opt-in to the temporary database as well.
  - The tests on real mounts never rebuild. Worth adding there.
- **K2, known limit (a read-only FAT/exFAT volume on macOS), with an important addition, medium:** the same refusal hits a database with normal rights
  (0644) on a read-only **APFS or HFS+** volume, for example a database shipped in a `.dmg`; the opt-in does not help. `DatabaseFileLock.cs:87` accepts only
  files without write bits. 5.0.21 opened these. `direct-process-host.md:259` describes the rule, the migration guide does not. Fix: treat a volume mounted
  read-only (`MNT_RDONLY`) like a file without write bits. The refusal was measured on a real Mac for FAT/exFAT; for APFS and HFS+ it is traced. (A-opus)
- **Carry-up:** `5a2287dd4` is in neither `bce0a5431` nor `15992ab07`. Until it is merged up, the top has the older macOS FAT/exFAT code.

## 4. Rejected (2 claims)

- **"Rebuild through a symlink splits one database into two" on platforms without the lock ABI (A-sol, high):** cannot happen on .NET 8 or 10. The open is
  refused first, because `FileInfo.Length` of a link is the length of the link text. Tested by me. The misleading message stays as L2.
- **"A symlink opens a second host with its own WAL" there (D-sol, medium):** the same guard stops it. Tested by me. Rest: L2.

## 5. What nobody read or could not check

- macOS: nothing was run in this round. My two hosted macOS jobs got no runner and were cancelled after 1 h 45 min in the queue. The D-33 code was reviewed by reading only.
- A real NFS server or FUSE network mount, 32-bit ARM, .NET Framework, Native AOT, and power loss.
- L2 on Mono or .NET Framework, where `FileInfo.Length` may follow links.
- The JSON registries were read as patterns, not entry by entry; most of `storage-linux-arm32.sh` was read only by the two D reviewers.
- The hosted check ran on `5a2287dd4` plus a test program, from the throwaway fork branch `tmp/review-3187-platform` (run 51677857356). The branch is deleted.
- None of the `v6/review-fixes-*` branches fixes M1 to M7, as of 2026-12-25 00:10 UTC (`NativeAdmission*.cs`, `DatabaseFileIdentity.cs`, `DatabaseVolumePolicy.cs`
  and the guide compared). For H1 I searched only `shared-open` and found no check of the path.
- M5 and M6 touch the same blocks as `review-fixes-admission` and `review-fixes-interrupts` (the latter replaces `lock (Gate)`), so fix them on top of those two.
