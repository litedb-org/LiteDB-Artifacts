# r-3187-last-commit: review of the last commit of litedb-org/LiteDB#3187

- **Commit:** `1ef3e5b5a0c168518fd3df888a2572bf2f2bc29d` (still the PR head on 2026-12-24), against its parent `741a23bc7`.
- **Earlier reviews:** none covers this commit. `r-storage-tiers-5.md` approved the parent; `storage-tiers.md` "Fix round 6" is the author's own log.

## Verdict: FIX NEEDED (2 important, 1 minor)

The three round-5 minors are answered, and the commit is better than its parent. But two cases of "rename or replace while open" remain on macOS FAT/exFAT. In one, a second process can write a file this process is writing. In the other, an open returns a deleted file. Both also exist on the parent, so they are gaps, not regressions. Finding 3 is new in this commit. A small patch fixes all three in the Linux emulation below.

Everything here affects macOS `msdos`/`exfat` only.

## Findings

### 1. Important: after the folder is renamed and recreated, a second process can write a database this process has open
**Where:** `LiteDB/Client/Shared/NativeAdmission.Folder.cs:37` (`HeldFolder`) and `:75-88` (`Join`), called from `NativeAdmission.cs:144`. Older than this commit (D-33, round 5).

**How it fails:** the held folder is found by its path string. `Join` never checks that the held `dir.lock` is the one now in that directory, and it takes no lock when the folder already has a writer.
1. Process A opens `data/x.db`.
2. `data` is renamed to `data-old`, and a new `data` is created.
3. A opens `data/y.db`. It joins the old folder, whose lock is on `data-old/.litedb-admission/dir.lock`. Nothing locks the new `dir.lock`.
4. Process B opens `data/y.db` for writing and is admitted. Two processes write one file.

By the same logic, a drive that is removed and mounted again while A has not disposed `x.db` ends the same way (reasoned, not run).

**Evidence:** `Folder_renamed_and_recreated` fails with "Conflicting open unexpectedly succeeded" on this commit and on the parent. The control without the rename passes. The docs only call moving a *database* to another directory unsupported; they do not mention renaming the folder.

**Fix:** in `Join`, before anything is shared, require that `folder.Lock` and the new admission hold the same lock file (compare the two lock descriptors as in finding 2). Otherwise refuse and name the folder rule.

### 2. Important: an open database that was replaced on disk is taken for the file now at that path
**Where:** `NativeAdmission.Folder.cs:46` and `:55` (`RequireOwnPath`), `DatabaseFileLock.cs:126-131` (`TryCurrentPath`).

**How it fails:** the check relies on "two files never agree" on `F_GETPATH`, and on null for a deleted file. The XNU source says otherwise. For a file without hard links, `unlink` and rename-over keep the vnode's name and parent (`vfs_syscalls.c`: only `VISHARDLINK` clears the parent on unlink, and a rename updates only the moved file). msdosfs calls `cache_purge`, which clears neither, and always reports one link. So a deleted file still reports its old path.
1. A connection has `x.db` open.
2. `x.db` is deleted and a backup is copied there, or a backup is renamed over it.
3. The same process opens `x.db` again. The key matches and both paths are equal, so it attaches to the old host.

The new connection reads the deleted file, not the restored one, and its writes are lost when the last connection closes. With inode keys (plain Linux run) the same test opens the restored file.

**Evidence:** `Replaced_while_open` fails for both variants on this commit and on the parent. With the emulation returning null for deleted files, as the commit assumes, the open is refused. No hosted test covers a file deleted while open.

**Fix:** treat two descriptors as one file only if `F_GETPATH` is equal **and** a fresh `fstat` identity of both, read at the same moment under `Gate`, is equal. Unstable IDs do not matter for this: both descriptors of one file share one vnode. Correct the two comments and add a hosted test for delete-and-copy and for rename-over.

### 3. Minor, new in this commit: a second read-only database in an unwritable folder is refused
**Where:** `NativeAdmission.Folder.cs:79` (`LocksDataFile` guard, the answer to nit N3).

**How it fails:** the volume is read-only, there is no `dir.lock`, and the files carry the read-only attribute. One process opens `a.db` read-only, then `b.db` read-only. The second open is refused with "open one database of this directory at a time". The parent accepted it. Two separate processes can still do it, because each locks its own data file. `docs/storage-support.md` says read-only openers of a folder coexist.

**Evidence:** `Two_read_only_databases_in_an_unwritable_folder` passes on the parent and fails on this commit.

**Fix:** if the joiner also locks its own data file (`file.LocksDataFile`), call `file.Admit(shared)` and return. Keep the refusal for every other joiner.

## What is correct
- **Round-5 minors:** the old name of a renamed open database is refused and no file is created. A move to another folder gives no second host in the process. The spelling and one-file Shared texts now match the code.
- **Linux, Windows, APFS:** unchanged. `RequireOwnPath` returns at once unless the file is folder-keyed, `RefuseRenamedHost` looks up a `folder:` key that never exists there, and the path comparison still applies to every entry without a folder.
- **After the dev merge** (`aab7f42c2`): all changed files except the coverage ledger are byte-identical. The ledger merged cleanly, is valid JSON and keeps the same number of MacFat references. The only other file changed under `LiteDB/Client` is `SharedMutexOwner.cs`, which admission does not use. I did not build or test the merge.

## Tests
| Run | Result |
|---|---|
| Full CI 51070927632 on this head, job 157691023183 (macOS 26 arm64) | exFAT 17/17, FAT32 17/17 |
| Fork run 51068761096, this commit (macOS 15 and 26, x64) | 17/17 per image; its tree equals this head except `.github` |
| Same fork run, parent plus new tests | 3 of 17 fail per image: exactly the three new rename/move tests |
| Local, unmodified head, Linux net8.0: Admission, NativeBinding, DirectProcessHost, PathFence | 247 passed, 20 skipped |
| Local emulation with the proposed fix | all probes pass; no MacFat test changes result |

The fourth new test (created under the decomposed spelling) also passes without the change. The hosted log does not print whether the other spelling joined or was refused.

**Emulation:** a scratch clone forces the folder-keyed path on Linux and answers `F_GETPATH` from `/proc/self/fd`, keeping the last name of a deleted file as XNU does. On ext4, 8 of the 16 MacFat tests cannot pass, because they need a case-insensitive or normalizing volume.

## Not verified
- Findings 1 to 3 were not run on a Mac. They rest on the shared C# logic run in the emulation; finding 2 also rests on the XNU (xnu-11215.1.10) and msdosfs sources.
- `F_GETPATH` for a deleted file under macOS 26's user-space FAT/exFAT drivers, and in the exFAT driver.
- The proposed ID comparison on real FAT/exFAT. On Linux the deleted file is already rejected by its link count of 0.
- macOS 14 and earlier, macOS 15 arm64, and pulling a real drive.

## Files
`r-3187-last-commit-evidence/`: `ReviewProbe_Tests.cs`, `shim.py`, `proposed-fix-with-shim.patch` (includes the emulation; do not commit it as is) and the run logs.

Nothing was pushed or commented; no containers and no benchmarks.
