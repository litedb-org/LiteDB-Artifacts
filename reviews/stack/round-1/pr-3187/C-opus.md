# PR #3187 "Phase 7: storage support", focus C (library users and platforms), reviewer Opus 5.6

Head bb3e305e0, base b4bd009b5, top 15992ab07 (which also contains bce0a5431). Findings: 0 critical, 0 high, 3 medium, 3 low.
Evidence: `C-opus-evidence/COpusReview_Tests.cs` (net8.0, Release, TESTING), logs `head-bb3e305e0.log` and `top-15992ab07.log`.

## C1. medium: Rebuild, auto-rebuild and the LiteDB 4 upgrade always fail on storage opened with `Admission=unsafe-shared-storage`

**Where:** `LiteDB/Engine/Services/RebuildService.cs:103` (head and top, same code). Added by this PR: before it, such storage was not refused.

**Steps**
1. The database is on network, virtual or unknown storage (or storage whose trial lock is granted), and the
   connection sets `Admission=unsafe-shared-storage`.
2. Do one of these:
   - `db.Rebuild()`, Direct or Shared
   - open with `auto-rebuild=true` a file whose invalid-state flag is set
   - open a LiteDB 4 file with `upgrade=true`

**Wrong result**
- `BuildReplacement` opens the `-temp` file with a new `EngineSettings` that sets `RebuildCandidate = true` but not
  `Admission`. `DirectProcessHost.Attach` calls `QualifyCreation`, which refuses the temporary file:
  `Database admission refused: The database '.../test-temp.db' is on network storage (nfs4). ... set Admission=unsafe-shared-storage`.
  The message asks for the option the caller has already set.
- Direct: the engine was closed before the build. The same `LiteDatabase` then throws `This engine instance already disposed.`
  on every call until it is opened again. Shared keeps working.
- Auto-rebuild and the v4 upgrade: the database does not open at all.
- The original data stays intact, and the `-temp` file is not left behind.
- By the code, a platform without the lock ABI on a network mount with the opt-in takes the same route
  (`RequirePlatformStorage` on the temporary file). Not run.

**Expected:** these work under the opt-in as in 5.0.21. `EngineSettings.cs:98` and the `RebuildCandidate` comment say the
copy "takes the database's admission route".

**Why no test caught it:** `AdmissionTestHooks.UnsupportedVolume` forces the class of one path only, so the `-temp` file
counts as local. `RealStorageAdmission_Tests.Network_and_virtual_storage_is_refused_unless_opted_in` (real NFS, SMB, bindfs)
never rebuilds.

**Evidence:** reproduced at the head and at the top with `VolumeUnder(directory, Network, "nfs4")`:
`Rebuild_on_opted_in_storage(Direct)`, `(Shared)` and `V4_upgrade_on_opted_in_storage` fail in both logs.
`Auto_rebuild_on_opted_in_storage` is valid only in the top log (in the head log my first version of that test broke the
page checksum; the code is the same). The local controls for the upgrade and auto-rebuild pass.

**Confidence:** reproduced.

**Fix:** pass `Admission = _settings.Admission` to the candidate settings. Add a rebuild to the opt-in half of the real-mount
test, and one test with `VolumeUnder`. The obsolete static `LiteEngine.Upgrade(filename, ...)` has no way to opt in either; its
message already points to `upgrade=true`.

## C2. medium: of two mounts on one mount point LiteDB reads the lower one, so an automounted `ntfs-3g` drive is refused

**Where:** `LiteDB/Client/Shared/DatabaseVolumePolicy.cs:220-229` (`Mount`; the file is identical at the top). `Mount` is older
than this PR, but this PR lets its result decide between admission and refusal for `fuseblk` (D-30) and on platforms without
the lock ABI (D-27).

**Steps**
1. A systemd automount (`x-systemd.automount` in fstab) mounts the real file system on top of its `autofs` mount, on the same
   mount point. Both lines stay in `/proc/self/mountinfo`, `autofs` first.
2. `Mount` sorts by mount-point length with `OrderByDescending`, which is stable, and takes the first line. For equal lengths
   that is the older, covered mount.

**Wrong result**
- `ntfs-3g` or `exfat-fuse` on an automounted local disk: format `autofs`, whose device is not the file's, so the class falls
  back to FUSE = virtual. The open is refused with "virtual storage (autofs)", although D-30 says it is local. The only way
  in is the unsafe opt-in, which gives up native admission.
- Local file systems whose type is not in the known list, automounted: refused as unknown.
- Platforms without the lock ABI (x86 Linux, 32-bit ARM with glibc before 2.28): `ClassifyLinuxMount("autofs", 0, blockBacked: true)`
  returns Native, so an automounted **NFS or SMB** share is accepted without the opt-in, with only the "local" warning.
  D-27 says it must be refused.
- Automounted NFS or SMB on supported platforms is still refused, because statfs decides, but the message and
  `nativeAdmissionOff` name `autofs` instead of `nfs4` or `cifs`.

**Evidence:** `Stacked_mounts_use_the_top_one` fails at the head and at the top on the stacked mount every systemd host has:
```
38 26 0:33 / /proc/sys/fs/binfmt_misc ... - autofs systemd-1 ...
50 38 0:36 / /proc/sys/fs/binfmt_misc ... - binfmt_misc binfmt_misc rw
statfs format of the file: binfmt_misc, Mount(): autofs
```

**Confidence:** the wrong mount is reproduced; the refusal of an automounted `fuseblk` drive and the acceptance on the ABI-less
path are traced (no real `ntfs-3g` automount was made).

**Fix:** take the last of the equally long matches (`mountinfo` lists a covering mount after the covered one), or match the mount
by the `statx` mount ID or the file's device. Test it with the `binfmt_misc` stack or a parser that takes the lines as input.

## C3. medium: Windows drives that the mount manager does not know (ImDisk and OSFMount RAM disks) cannot be opened, also with the opt-in

**Where:** `LiteDB/Client/Shared/DatabaseFileIdentity.cs:130-157` (`CanonicalPath`; identical at the top). The function comes from an
earlier layer. This PR documents RAM drives as Local (`docs/storage-support.md`, Windows row) and promises that the opt-in opens
other drives as 5.0.21 did.

**Steps:** on Windows, open a database on an ImDisk or OSFMount RAM disk (NTFS), for example `R:\test.db`.

**Wrong result**
- `NativeAdmission.Normalize` calls `CanonicalPath`. For a file that does not exist yet it calls it for the parent directory.
- `GetFinalPathNameByHandleW(..., 0)` returns 0 with error 1, and the code throws
  `Canonical database path failed (native error 1). Database admission requires working OS locks on a supported local filesystem.`
- This is before the volume is classified and outside the `UnqualifiedStorageException` handling. So
  `Admission=unsafe-shared-storage` changes nothing and the message does not name a way out. 5.0.21 opened such drives.

**Depends on this platform fact:** `GetFinalPathNameByHandleW` with `VOLUME_NAME_DOS` fails with ERROR_INVALID_FUNCTION on volumes that
bypass the mount manager. Reported for ImDisk (JDK-8269068, Python issue 31842) and for OSFMount (PassMark forum threads 60114 and
49217). I read these through a search summary and did not run Windows. If Dokan or WinFsp drives mounted without the mount manager
behave the same way, the promised opt-in cannot open them either; I found no source for that.

**Confidence:** traced through the code; the platform fact is from the reports above.

**Fix:** when `GetFinalPathNameByHandleW` fails with 1 (or 3, no drive letter), keep `Path.GetFullPath` of the file as the canonical path.
Volume classification and `LockFileEx` work on the handle and do not need the final name. A second spelling is still caught by the file
identity.

## C4. low: eCryptfs and AUFS are local kernel file systems, but are refused as "unknown"

**Where:** `DatabaseVolumePolicy.cs:112-157` (`ClassifyLinuxType`) and `:183-194` (`ClassifyLinuxMount`); identical at the top.

**Steps:** open a database in an eCryptfs directory (older Ubuntu "encrypted home", Synology encrypted shared folders) or inside a
container on Docker's old `aufs` driver.

**Wrong result:** both have an anonymous device number (major 0) and are in no list, so the class is Unknown and the default open is
refused. D-23 says every local kernel file system gets native admission, and 5.0.21 opened them. The opt-in works around it. The
migration guide does not list these setups.

**Depends on:** the magics (eCryptfs `0xf15f`, AUFS `0x61756673`) and the anonymous device number. D-25 foresees adding such types to the
known set, so this is a gap in the list and not in the design.

**Confidence:** traced.

**Fix:** add both to `ClassifyLinuxType`, with overlayfs' caveat in the table (locks live on the stacked inode, so a writer in the lower
directory is not kept out). The trial lock still checks enforcement.

## C5. low: the connection-string page does not list `admission` as a reserved single key

**Where:** `docs/connection-string-parsing.md:14-22` (same at the top).

**Wrong result:** the page lists every key that turns a single `key=value` into an option instead of a filename. The code
(`ConnectionString.cs`, `LooksLikeKeyValueConnectionString`) and `ConnectionStringBareKey_Tests` have `admission`; the page does not.
Someone who checks the page for names a bare `x=y` path must avoid misses it.

**Confidence:** traced. **Fix:** add `admission` to the list.

## C6. low: `docs/storage-support.md` lists GlusterFS as Network, the code reports Virtual

**Where:** the Linux row "NFS (v3, v4), CIFS/SMB, Ceph, AFS, Coda, GlusterFS" against `DatabaseVolumePolicy.cs:183-187`; same at the top.

**Wrong result:** a normal GlusterFS mount is FUSE (`fuse.glusterfs`), so the refusal, the warning and `nativeAdmissionOff` say
`virtual storage (fuse.glusterfs)`. It is refused by default either way.

**Confidence:** traced. **Fix:** move GlusterFS to the FUSE row.

## Already gone at the top
None of the findings above.

## Note on the top of the stack (not a finding)
bb3e305e0 is not an ancestor of 15992ab07. The top therefore still has the macOS FAT/exFAT code from before 5a2287dd4
(`SameDatabase` and `SameLockFile` are missing), and its `storage-support.md` lacks the "Renaming, moving or replacing the folder" text.
Phase 7 still has to be carried up.

## Checked, nothing found
- `Admission` key: parsing, case, invalid values, rendering, bare-key form; `EngineSettings` clone, fingerprint and Direct host match.
- A real 5.0.21 file on opted-in storage, Direct and Shared: read-only, writable with index migration, insert, checkpoint (tested, passes).
- Refusal on create in Direct, Shared and coordinated; `$database` fields; warning once per file on Trace and EventSource; the rebuild copy
  does not warn.
- Linux `statfs` magics, Darwin `statfs` and `stat` offsets, 32-bit ARM `stat64` and `flock64` layouts, `O_LARGEFILE`, and the library
  probing order on glibc and musl, by reading.
- gVisor: it implements the OFD lock commands since 2023, so its tmpfs gets native admission; its gofer mounts report 9p and are refused.
- Android, iOS and FreeBSD take the path without native admission and are not refused (reading only).

## Read
All production code of the diff; the diffs of the storage docs and decision rows D-23 to D-33; `UnsafeSharedStorage_Tests`,
`RealStorageAdmission_Tests`, `AdmissionTestHooks`; the three storage-matrix scripts; the surrounding rebuild, upgrade, Shared
constructor and connection-string code; the relevant files at the top.

## Not read, or only skimmed
`MacFatAdmission_Tests`, `DirectHostSafety_Tests`, the ARM32 script, the CI YAML, the safety ledgers, the macOS folder admission for races
(other focus areas).

## Could not check
- Windows, macOS, 32-bit ARM, Native AOT and .NET Framework were not run. Network storage was forced with the test hook, not a real mount.
- FAT and exFAT on Windows: the documented support has no CI session there (the Windows storage matrix runs SMB only).

## Independence
While I waited for the lock I listed processes to find my own job. The output also showed command lines of the lead and of other
reviewers, with parts of their test code, including a rebuild test under the opt-in. C1 to C3 were already written in my draft
file and my test file before that. I left out what I only saw there: one physical file opened by two routes in one process, and a database file that
is replaced while it is open.
