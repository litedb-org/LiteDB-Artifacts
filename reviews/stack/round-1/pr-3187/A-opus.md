# PR #3187, focus A (data safety), reviewer opus

Head bb3e305e0. Top checked: bce0a5431 and 15992ab07 (code read at both, scenarios run at head and 15992ab07).
Evidence folder: `A-opus-evidence/` (`Program.cs`, `evi.csproj`: a console program, built against LiteDB Release of the
head, of 15992ab07, and against the 5.0.21 package; outputs `scenarios.txt`, `restore.txt`, `optin-mixed.txt`,
`scenarios-top-15992ab07.txt`). All runs: Linux x64, ext4, net8.0.

Count: 1 high, 4 medium, 2 low. None critical. Findings 1, 2 and 5 come from lower layers of the stack; they are here
because the focus asks for replacement and deletion while open. 3, 4, 6 and 7 concern code or claims of this PR.

---

## 1. HIGH: default Shared: after the database file is replaced or deleted while a connection is open, every later write is acknowledged and lost

- Where: `LiteDB/Client/Shared/SharedEngine.cs:144-160` (`OpenDatabase` returns the retained pin and writer core without
  looking at the path); reads open by path (`SharedEngine.Query.cs:146`). Same code at the top (`SharedEngine.cs:144`).
- Steps (one process, no other opener, Linux):
  1. `Connection=Shared` (default, one-file); write 20 documents; keep the connection open, idle.
  2. Restore a backup by rename (`File.Move(backup, x.db, true)`, `mv`), or delete `x.db`.
  3. Write 30 documents through the open connection. The call succeeds.
- Wrong result:
  - after the rename, the connection sees `backup:100`: its reads come from the new file, its writes go to the unlinked
    old one. It does not see its own acknowledged write, and neither does any other process, then or after a clean
    `Dispose`. 30 documents are gone, without an error. It does not heal: still so with 2.5 s idle and a read in between.
  - after the delete, the connection sees `old:20, after:30`, every other process an empty database; after `Dispose` all is gone.
- 5.0.21, same program: `backup:100, after:30` and `after:30`, during and after. So this is a regression for a
  Shared user who restores or resets the file under an idle service, which 5.x allowed because Shared closed the file
  after each operation. v6 with `Shared One File=false` also gives the 5.0.21 result here.
- Documented limit, but not where it is met: `shared-mapped-operations.md:118` ("Close all participants before renaming or
  replacing a database") and the threat model in `migration-v6.md:76`. Neither says that 5.x accepted it, or that
  acknowledged writes vanish. I rate it high because the loss is silent and new.
- Evidence: `restore.txt`, blocks `shared move` and `shared delete` for v5, v6 and 15992ab07. Confidence: **reproduced** (head and top).
  macOS: expected the same (same code, POSIX rename), not run. Windows: not run; depends on whether the replace is
  permitted while the handles are open with FILE_SHARE_DELETE and the `-shm` is mapped.
- An in-place copy (`File.Copy(overwrite)`) is refused by .NET with a sharing error in v6. That is fine.
- Fix: before a retained writer core is used for a new operation, compare the file at the path with the admission's identity
  (one `stat`). On a difference, stop the connection with a clear error (the closed-connection path already has this check:
  `SharedParticipantRegistry.Inspect`). And name the change in the migration guide.

## 2. MEDIUM: only macOS FAT/exFAT notices that an open database was replaced; elsewhere two owners write one path and its one WAL

- Where: `NativeAdmission.cs:130-151` (entry looked up by file identity only) and `NativeAdmission.Folder.cs:49`
  (`RequireOwnPath` returns at once unless folder-keyed). Same at the top.
- The admission belongs to the inode, the WAL and everything else to the path. A new file at the path has another identity,
  so it gets a second admission, also in the same process, where the registry already has an entry with the same `Path`.
- Reproduced (head and 15992ab07), one process:
  - Direct + Direct (`replaced-held direct`): A open; backup renamed over `x.db`; B opens `x.db` and is admitted; B commits
    400 documents; A closes, then B closes, both cleanly. Reopened: `backup:100`. The 400 documents are lost.
  - legacy Shared + Direct (`replaced-held legacy`): the Shared connection keeps its admission on the old file but works on
    the new one, next to a Direct owner that believes it is alone. The 30 documents Shared wrote ("ok") are lost.
  - legacy Shared + Direct (`deleted legacy`): the Shared connection's close checkpoints and removes the live WAL of the
    new database under its Direct owner. The 300 documents the owner commits next are lost, also after a clean close.
  - Cross-process: a child Direct writer was admitted to the replaced file while the Shared connection was open (`replaced legacy`, `replaced shared`).
- 5.0.21 also loses data in the first two cases, but not in the third (count 600 there). The migration guide says to replace
  files only while no process has them open. Hence medium.
- The PR closes exactly this on macOS FAT ("a database that was deleted or replaced while open is never taken for the new
  file: refused as an alias"), and `storage-support.md` says nothing about the other volumes.
- Confidence: **reproduced**. On Windows a Direct holder's share mode blocks the replacement; the case is Linux and macOS.
- Fix: in `NativeAdmission.Open`, refuse as an alias when another native entry already has this canonical `Path` with a different
  identity (in process, a dictionary lookup). Give the rest one sentence in `storage-support.md`.

## 3. MEDIUM: under the opt-in, Direct and Shared connections of one process are two writers; the documentation says they share one engine

- Where: `NativeAdmission.Storage.cs:114-141` (a Shared open returns null and leaves no entry, so the Direct entry never sees it,
  and the check at line 133 cannot fire). Claim: `AdmissionMode.cs:17-23` (public XML documentation): "Connections of this process
  still share one engine". `storage-support.md` limits it to Direct, and does not name the mixed case. Same at the top.
- Steps: storage class network, `Admission=unsafe-shared-storage`; Direct open, 20 documents; Shared open of the same path in
  the same process writes 50; Direct writes 50; all closed cleanly.
- Wrong result: `direct:20, shared:50`. The 50 documents of the Direct connection are lost without an error.
  Expected: refused, as on local storage, where the same program gets "this process still has the database open in another mode".
- 5.0.21 loses the same data, and the opt-in promises 5.0.21 behaviour *across* processes. Inside the process v6 has the
  registry to prevent it, and it says that it does.
- Evidence: `optin-mixed.txt` (Debug build with `LITEDB_TEST_STORAGE_CLASS=network`; 2 of 2 runs, and 5.0.21, and v6 on local
  storage). Confidence: **reproduced** on Linux with the forced class, not on a real network mount. On Windows the share mode of the
  Direct writer should refuse the Shared open.
- Fix: register a Shared opt-in open as an unlocked entry with `Shared = true`, so either order gets the existing refusal. Or at
  least correct the XML documentation.

## 4. MEDIUM: macOS: a read-only open of a database on a read-only volume is refused, and the opt-in does not help

- Where: `DatabaseFileLock.cs:86-93`, `DatabaseLockFile.cs:79-84` (`IsImmutable` looks only at the file's 0222 mode bits),
  `NativeAdmission.cs:196-201`. Same at the top.
- Trace: `ReadOnly=true` on macOS needs `.litedb-admission/...lock` next to the file. On a read-only volume `mkdir` fails with
  EROFS (30); `IsPermissionFailure` is true; the fallback to the data file also requires that the file has no write bit.
  An ordinary 0644 database fails that test, so the open throws "Database admission refused: Creating database admission lock
  directory ... errno 30". It is a plain `IOException`, not `UnqualifiedStorageException`, so `Admission=unsafe-shared-storage` changes
  nothing. Nobody can change the mode on that volume: the only way out is to copy the file.
- Who meets it: a database shipped in a read-only `.dmg` (APFS or HFS+, 0644), a write-protected SD card or stick (FAT/exFAT).
  5.0.21 opened these. For FAT and exFAT **this PR introduces it**: at the base only `apfs` and `hfs` were native on macOS, and other
  local volumes opened without a lock file.
- Platform facts it depends on: HFS+/APFS images keep the 0644 mode (certain); FAT/exFAT mounted read-only still report write bits
  in `st_mode` (I believe so, not checked).
- Confidence: **traced**, not run.
- Fix: treat a volume with `MNT_RDONLY` (bit 0x1 of `f_flags`, which `DatabaseVolumePolicy.Classify` already reads at offset 64) as
  immutable: no writer can exist there.

## 5. MEDIUM: Windows: databases on RAM disks such as ImDisk or OSFMount cannot be opened in any mode, also not with the opt-in

- Where: `DatabaseFileIdentity.cs:132-148`: `CanonicalPath` throws when `GetFinalPathNameByHandleW` fails. Every file open passes it
  first (`NativeAdmission.Normalize`), before any classification. Same at the top. The function is older than this PR; the promise it
  breaks is this PR's ("any local drive on Windows", RAM drives named explicitly).
- Trace: the volume driver does not register with the mount manager; the call fails with ERROR_INVALID_FUNCTION (1); the
  code throws "Canonical database path failed (native error 1)". It is not an `UnqualifiedStorageException`, so neither the opt-in nor
  `Connection=Shared` helps. 5.0.21 opens there.
- Platform fact: reported for ImDisk and OSFMount by users of Python and Rust: https://sourceforge.net/p/imdisk-toolkit/tickets/61 ,
  https://forums.passmark.com/osforensics-osfmount-osfclone/60114-osfmount-getfinalpathnamebyhandlew-fails-with-error_invalid_function
- Confidence: **traced**; the platform behaviour is from those reports, not run.
- Fix: on ERROR_INVALID_FUNCTION, ERROR_NOT_SUPPORTED or ERROR_UNRECOGNIZED_VOLUME (1005) use the full path as the canonical path. The
  file identity still keys the native entry, so exclusion does not depend on it.

## 6. LOW: UBIFS (and eCryptfs) are refused as storage "of unknown locality", against D-23 "every local kernel file system"

- Where: `DatabaseVolumePolicy.cs:113-160` (not in the list) and `:184` (no block device: Unknown). Same at the top.
- UBIFS is the usual file system on raw NAND flash of embedded ARM Linux, the devices for which D-27 added 32-bit support. It
  uses an anonymous device number, so the block-device test cannot recognise it. The upgrade from 5.0.21 stops there, and the only way
  on is the unsafe opt-in, which gives up exclusion on a file system whose locks work.
- D-25 foresees it ("add it to the known set"); the message is clear and a workaround exists, hence low.
- Confidence: **traced**; the magic (UBIFS 0x24051905) and the anonymous device are from my knowledge of the kernel source. eCryptfs is
  0xf15f (`linux/magic.h`).
- Fix: add both magics to `ClassifyLinuxType`.

## 7. LOW: an ntfs-3g drive mounted through a systemd automount is refused, against D-30

- Where: `DatabaseVolumePolicy.cs:220-228` (`Mount` takes the first of several mounts with the longest mount point) and `:201-205`.
- With `x-systemd.automount` in fstab, an `autofs` mount and the real mount have the same mount point. The `autofs` line comes
  first in mountinfo, and the sort is stable, so `autofs` is taken. Its device is not the file's, so the `fuseblk` file is classified as
  virtual storage "(autofs)" and refused. Local types known by their magic are not affected.
- The same choice makes the path without the native ABI (`NativeAdmission.Unqualified.cs:77-82`) classify NFS under such an automount as
  local (`autofs`, `blockBacked: true`): opened without the opt-in, although D-27 says network mounts are refused there.
- Confidence: **traced**. The order (autofs first) follows from the mount order; I could not mount anything here to show it.
- Fix: among equal mount points take the last line, or the line whose device is the file's.

---

## Not yet carried to the top
Neither bce0a5431 nor 15992ab07 contains the head's last commit 5a2287dd4 (macOS FAT/exFAT: "do not trust a folder or database replaced
while open"). Until it is carried up, the top still has what that commit fixes: `RequireOwnPath` compares only `F_GETPATH`, and `Join` does
not check that the held `dir.lock` is still the folder's. Not counted as a finding.

## Checked, no defect found
- Rename of an open Direct database on Linux: the new name is refused in another process, which 5.0.21 allowed (`renamed`).
- A replacement racing an opener that already opened the old inode: the identity probe in `RequireEnforced` refuses it.
- Rebuild lock transfer (`LockReplacement`, `Replacement.Dispose`), the FAT rekey and its order (old key removed first, so a reused ID is
  harmless), and `AdoptData` on the folder lock.
- Folder admission (D-33): the counts, the upgrade to exclusive and the downgrade; the first database closing before the others; the rebuild candidate.
- Process exit: every lock ends with its descriptor; lock files stay and are reused; none is unlinked.
- Offline upgrade of legacy coordination files: exclusive admission is held across the deletes.
- Checkpoint modes 2 and 1: refused under the opt-in and on unclassified storage, as D-28(a) and D-29(e) say.
- D-24, D-25, D-26: the code does what the rows say. The Linux magics in the list agree with those I know.

## Read / not read
- Read in full: the product diff of `LiteDB/Client/Shared`, `Direct`, `Engine`, `Structures`, `Coordinated`; `RebuildService`, `RebuildRecovery`,
  part of `MappedRebuildRecovery`; `storage-support.md`, the native admission part of `direct-process-host.md`, the decision rows; the tests
  `MacFatAdmission`, `RealStorageAdmission`, `UnstableIdentity`, `StorageClassification`; the storage-matrix scripts.
- Not read: `UnsafeSharedStorage_Tests`, `DirectHostSafety_Tests`, the arm32 script, the workflow and ledger JSON, `DatabaseUnixBindings`.
- Not checked: anything on macOS or Windows, real network, FUSE or FAT mounts, power loss. No existing test suite was run.
