# v6/review-fixes-storage

**Final state, 2026-12-25, 09:47 UTC.** Written for someone who takes over on another machine. Repository of the branch and of all runs: the fork `JKamsker/LiteDB`.
- Branch `v6/review-fixes-storage`, head `461a2e1844734a75383753cc60a6130d2f728d73`, pushed. All findings are fixed. No PR, nothing on litedb-org.
- **Left to do:** (1) one macOS job, see "Open run"; (2) delete the temporary branch after it; (3) the join with `v6/review-fixes`, see "Merge notes", and complete suites on the result.
- Finding numbers are those of the review of PR #3187 (`round-1/pr-3187/RESULT.md`). Three defects that the review does not list were found by the tests and fixed: the two sections "New", and the second process in K2.

Base: the joined branch `v6/review-fixes` (fork), started at `e04f3d652`, joined head `6cc203a49` (admission, interrupts, linger, linq-storage, compat) merged in `da1819d77`. #3187 H1, M1 to M7 and K2 of `pr-3187/RESULT.md`.
Every choice below is the implementing agent's or the orchestrator's, none is the owner's. The one that changes what a user of 5.0.21 sees is recorded as D-40.

## H1 and M1 – fixed (`563edcc35`)
- Cause H1: a one-file Shared connection keeps its writer (and its read snapshot) between operations and never looked at the path again. M1: the process registry is keyed by the file identity only, so the new file at the same path got a
  second owner beside the old one, with one log for both.
- Change H1: the engine remembers the identity of the file it opened. It compares it with the file now at the path before a commit is confirmed, before a checkpoint and a rebuild, when an engine opens and when a kept one is used again for a read.
  If they differ the engine stops, the transaction is discarded, and the call throws `IOException` ("… was replaced, moved or deleted while a Shared connection had it open …"). A close then neither checkpoints nor deletes the log at the path.
- Why an error and not following, as 5.0.21 did: the map (`-shm`), the kept writer, the read cache and the native locks would all have to move while other processes may still use the old file. Legacy Shared opens its files for every operation, so
  there following is simple and stays; its native admission now goes along (it stayed on the old file before, so a Direct open of the new file did not know about it).
- Cost: one look at the path per write call and per read that uses the kept writer (`open(O_PATH)`+`fstat`+`close`; `CreateFileW` with access 0 on Windows). Warm cached reads: nothing per query. The idle tick of the read cache looks at the
  path, so a warm reader sees the old data for at most about the linger interval (1 s by default, 0.1 s without linger) and then gets the error. No benchmark was run.
- Change M1: an open is refused while this process still has the file open that was at this path before, in every combination of Direct, one-file and legacy Shared. A participant that only lingers is released first, so close, replace, open works.
- Not affected (tests): a normal rebuild, a rename while closed, a second hard link that appears while the database is open. Hard links and bind mounts at open keep their old rules. On macOS FAT/exFAT nothing changes (D-33 covers it, file IDs prove nothing).
- An old log beside a new file: v6 frames are salted, so a foreign log is not applied. Beside a 5.x file the open fails and changes nothing. A backup of the same database and the same log generation still gets the log applied: documented, was so before.
- `v6/review-fixes-shared-open` has no detection of a replaced file to reuse: it resets leftover maps when nobody is attached. The two do not overlap; after a replacement and a close its reset lets the next open succeed.
- Tests: `SharedReplacedFile_Tests` (25 cases) and `ReplacedFileOwners_Tests` (17). With the path check always true, as before: 20 of 25 fail. Without the M1 lookup and without following: 13 of 17 fail. After: all pass.

## M2 – fixed (`c58cb02c9`)
- Cause: without native admission only a Direct open was entered in the process registry; a Shared open got nothing.
- Change: a Shared open gets an unlocked entry too, on opt-in storage and on platforms without native locks. Direct and Shared refuse each other in both orders ("this process still has the database open in another mode …"). Peers of one mode still join.
- Two spellings of one path (a case variant on a share, two mounts) are still two databases, as documented.
- Text of `AdmissionMode.UnsafeSharedStorage`, `storage-support.md` and the migration guide corrected.
- Test: `UnsafeSharedStorage_Tests.Direct_and_Shared_refuse_each_other…` (both orders, opt-in and platform). Without the comparison all 4 cases fail; with it all pass.

## M3 – fixed (`a16bd5faa`)
- Cause: `GetFinalPathNameByHandleW` fails with error 1 on a drive that is not registered with the mount manager.
- Change: for error 1 only, the full path stands for the missing name. The same helper now serves `SharedFileHandles`, which had its own copy with the same defect: there a handle without a name serves one lease and is not kept.
- Limit: a junction or `subst` name for such a drive is refused as an alias. Documented.
- Test: `WindowsRamDisk_Tests` (Direct, opt-in, one-file, legacy Shared; write, rebuild, reopen, Direct against Shared), with a test hook, or on a real drive with `LITEDB_RAMDISK_DIR`. Fault point `NoFinalPath` registered.

## M4 – fixed (`0bbd139fe`), not in the way the review proposed
- "The last of the equally long matches" is not enough. Tried with `bwrap` on kernel 6.8: a tmpfs mounted later on `/mnt` covers an older one there and also `/mnt/b` below it. `stat` of `/mnt/b/…` gives 0:82 (the later one), the rule would give 0:81.
  Mounts placed beneath another (kernel 6.5 and later) are also listed out of order.
- Change: follow the path from mount to mount by the parent IDs of `/proc/self/mountinfo`, as the kernel does.
- Tests: `StorageClassification_Tests` with rows as the kernel wrote them, and against the real stacked mounts of the machine (`/proc/sys/fs/binfmt_misc`). With the old choice 3 fail; with the new one all pass. The CI storage matrix now mounts its `ntfs-3g` image over
  another mount.

## K2 – fixed (`8be95eb10`, `461a2e184`)
- Cause: macOS keeps admission in a lock file beside the database. The fallback without it asked for missing write bits only.
- Change: a volume mounted read-only (`MNT_RDONLY`) counts the same. `ReadOnly=true` in Direct mode opens there; several processes can read.
- Limits, documented: Shared read-only still needs a `<database>-lock` file in the image (existing rule); on FAT/exFAT one process opens one database of a folder at a time; remounting the volume writable while it is open is outside the guarantee.
- Test: `MacReadOnlyVolume_Tests` with real images (APFS, HFS+, exFAT, FAT32). It does nothing on other systems.
- The first hosted Mac run (51743179735, net8.0 part 1) proved the opening on all four formats, and showed that a second process was refused: without a lock file the locks are on the data file, where macOS also shows the whole-file flock of every `FileStream`,
  and the probe took it for a Shared participant. The older rule (no write bits, directory not writable) had the same defect. `461a2e184`: in this fallback nobody can write, so a probe finds nobody to exclude, and the check that the storage enforces locks is skipped.
  Proven on hosted macOS 15.8.3 and 26.7.3 (run 51752603689): with both changes 114 passed, 0 failed, 20 skipped; without the second change 6 of 8 fail; without the first 4 of 4 fail.
  Tests: a real second process on every image, and in `DirectHostReadOnlyAdmission_Tests.Read_only_file_and_directory…`. Shared next to Direct in this fallback is no longer refused; both only read. Not tested: Shared readers of several processes there.

## M5 and M6 – fixed (`4fda84a2c`, one commit: both change where `NativeAdmission.Open` holds its lock)
- Cause M5: the warning of the opt-in ran trace and event listeners inside `NativeAdmission.Gate`. Cause M6: the file was opened and its storage classified inside it. Every open and close of the process takes that lock.
- Change M6: `Open` looks at the path, opens and classifies the file (or the directory of a missing one) before the lock, and only registers it, or takes its locks, inside. When this process replaced a database file in between (a rebuild, legacy Shared following a
  new file), the open starts again: a counter under the lock says so. One lock per path was not needed.
- Change M5: the entry keeps the storage found, and the warning is written after the admission is taken, with no lock and no path fence held. Also Shared. Still once per file. No other callback or trace call runs under that lock; test hooks do.
- Races the lock covered: two opens of one new file stay ordered by the path fence, which every creator takes; a close in between leaves no entry, so the open takes its own locks; an open that meets the last step of a rebuild (new file in place, locks not moved yet) is
  refused with "busy; retry opening". Without that line it said "first close the connections that still use the old file".
- An open that meets the recovery marker of a rebuild now waits up to 5 s for it, as other callers outside the lock do since `admission`; before, inside the lock, it was refused at once.
- Still inside the lock: file calls on databases that were admitted, so on qualified local storage (rebuild replacement, `FollowFile`). A share mounted over such a directory while the database is open is not covered.
- Tests: `AdmissionGate_Tests` (these 16 cases; two more belong to `707af2f92`): a listener that waits for another thread's opens; a hanging classification (Direct, one-file, legacy Shared; existing and missing file) beside opens and closes of other databases; an open against rebuild and close; two creators.
  With the product code of `da1819d77`: listener 4 of 4, share 5 of 5, rebuild/close 3 of 3 fail; the creators pass (nothing was wrong there). Without the counter the rebuild case fails; without the "busy" line its test fails. With the change all 16 pass.

## K1, missing test – added (`bc1b7a0ba`)
- `RealStorageAdmission_Tests.Network_and_virtual_storage_is_refused_unless_opted_in` now rebuilds in Direct and legacy Shared on the real mounts of the storage matrix.

## New, found by that test – fixed (`e7797de0a`)
- Legacy Shared with the opt-in could not run at all on Linux NFS: every operation failed with "flock failed with errno 9". The database lock file is opened for reading, and Linux NFS makes an exclusive flock a lock of the server, which needs a descriptor open for writing.
  5.0.21 had no such lock and worked. The review did not have this; no earlier test opened Shared on the NFS mount.
- Change: when flock answers EBADF, `SharedLockFile` opens the file again for writing. Everywhere else read access still suffices. The path fence is not changed: it does without a lock on such storage, as documented. Docs: every account needs write access to `-lock` on NFS.
- Test: the NFS session of the storage matrix. Before: failed (run 51722675160, job `matrix`). After: passed, rebuild included (run 51725763843, job `matrix`). No local reproduction (NFS needs root).

## New, found by the hosted net462 run – fixed (`707af2f92`)
- Windows: `DatabaseFileIdentity.CanonicalPath` looks for the file, and if there is none for a dangling link. A file that another opener created between the two looks was refused with "unresolved reparse point". Old (`496798767`), independent of the lock; Unix was right.
- Found by `AdmissionGate_Tests.Two_opens_of_one_new_file…` (legacy Shared) on net462, run 51725763833: 1 of 7770.
- Change: ask whether the thing found is a link. Test hook `PathMissing` (registered). Tests: the file created exactly there; a link to a missing file is still refused.

## M7 – fixed (`5ffb5f66c`)
- The guide now says that App Service empties `/tmp` and `D:\local`, which data may go there, and what the opt-in with a single writer takes (one instance, own file per slot, stop before a deployment, overlapped recycling off, remaining risk).
  AWS row: EBS that outlives the instance; instance storage and `/tmp` of Lambda for caches only. Checked against Microsoft Learn (app settings reference, operating system functionality). Nothing was run on Azure or AWS.

## Results
Local (net8.0 and net10.0, no failure; on `bc1b7a0ba`, the one-file group on `e7797de0a`): admission, opt-in, replaced files, classification 372 passed; Direct host 215; rebuild, alias, interrupt 564; one-file, linger, snapshot, participants 1415 (in parts; as one group it hits the 300 s limit).
Guards against `6cc203a49`: coverage regression, fault points, reachability, contracts, file sizes, net proof, regression proof, handle inventory: pass on `bc1b7a0ba`; coverage regression, fault points, reachability, contracts, file sizes and handle inventory again on `461a2e184`: pass. `.github/scripts` unit tests: 259 OK on `bc1b7a0ba`.

Hosted, complete suites on `e7797de0a` (run 51725763833):
- net8.0 ubuntu 10105 passed, 0 failed, 28 skipped; net8.0 windows 10069, 0, 44; net10.0 ubuntu 10106, 0, 28; net10.0 windows 10070, 0, 44; every listed method has a result.
- net481 7761 passed, 0 failed, 9 skipped; net462 7760, 1 failed (the Windows race above), 9.
- macOS: no job got a runner ("not acquired by Runner").

Hosted, run 51725763843: real ImDisk drive 4 of 4 (M3); storage matrix, all six sessions pass: exfat, vfat, ntfs-3g over another mount as native (M4), bindfs, bindfs with lock forwarding, nfs4 (K1, legacy Shared).

Hosted, complete suites on `707af2f92` (run 51743179735; the commit after it changes macOS only): net8.0 windows 10071 passed, 0 failed, 44 skipped; net10.0 windows 10072, 0, 44; net462 7762, 0, 9.
The Windows race (run 51743179792, job `race`): 18 of 18 with the fix; without it the test for it fails.
macOS net8.0, first half, on `707af2f92`: 5610 passed, 4 failed (K2 above), 29 skipped.

Hosted, complete macOS suites on `461a2e184` (run 51752603733, macos-latest), counted from the job logs, no session cut off:
- net8.0 part 1: 5666 passed, 0 failed, 29 skipped. net10.0 part 1: 5666, 0, 29. net10.0 part 2: 4518, 0, 9.
- net8.0 part 2: **not run yet**, see "Open run".
Hosted, macOS 15.8.3 and 26.7.3 on `461a2e184` (run 51752603689, finished, green): the K2 proof above, replaced files, admission, opt-in.

## Open run
One run is open, and in it one job. Everything else of this branch is finished.

| | |
|---|---|
| Repository | `JKamsker/LiteDB` |
| Run | 51752603733, "tmp hosted suite", attempt 4: <https://github.com/JKamsker/LiteDB/actions/runs/51752603733> |
| Temporary branch | `tmp/hosted-review-fixes-storage`, commit `16a9bca33` = `461a2e184` plus two workflow files |

State on 2026-12-25, 09:47 UTC:

| Job | State |
|---|---|
| `net8.0 macos-latest 1/2` | passed |
| `net10.0 macos-latest 1/2` | passed |
| `net10.0 macos-latest 2/2` | passed |
| `net8.0 macos-latest 2/2` | **queued**, no runner in three attempts, started again 09:42 UTC |
| `executed` | not started: it waits for the job above |

- **Nobody watches the run any more**: jobs without a runner are not started again by themselves.
- **Passed** means: the job `executed` is green, and its log has the two lines `RESULT net8.0 macos-latest` and `RESULT net10.0 macos-latest` with `0 failed`, and "without a result: 0" under each. The colour of the test jobs alone is not enough.
  `gh run view 51752603733 -R JKamsker/LiteDB --json jobs -q '.jobs[]|select(.name=="executed")|.databaseId'`, then
  `gh api repos/JKamsker/LiteDB/actions/jobs/<job id>/logs | grep -v "36;1m" | grep -E "RESULT|FAILED|listed by|##\[error\]"`
- **No runner:** the job ends as "cancelled" with the annotation "The job was not acquired by Runner of type hosted even after multiple attempts" (`gh api repos/JKamsker/LiteDB/check-runs/<job id>/annotations -q '.[].message'`). `executed` is then red
  with "no results of 2/2". That is no test failure. When the run has ended: `gh run rerun 51752603733 -R JKamsker/LiteDB --failed`. It starts only the lost job and `executed`; the results of the passed jobs stay. Repeat as often as needed.
- **A test failed:** do not start the job again; the test is named in its log. This half has never run on macOS net8.0 with this branch; the same half passed on net10.0.

**To delete afterwards** (not before the run is done): `tmp/hosted-review-fixes-storage`, the only temporary branch of this work: `git push <fork> --delete tmp/hosted-review-fixes-storage`. Its older runs, all ended: 51695609534, 51695609584, 51722675134, 51722675160, 51725763833,
51725763843, 51743179735, 51743179792, 51752603689. Their red or cancelled jobs are explained above or were replaced by a later run.

## Not verified
- NFS or SMB under a systemd automount on a platform without native locks (M4, other direction): only through captured mount rows.
- Native AOT was not run.
- The storage sessions of the normal CI on other systems did not run on this branch: writing on real macOS FAT and exFAT volumes (`MacFatAdmission_Tests`, skipped in all runs above) and the Windows network share. M5 and M6 changed the code they use.
- macOS net8.0, second half of the suite (the open run).
- No complete suite on the merge with the joined branch.
- Complete Linux suites ran on `e7797de0a`, complete Windows suites on `707af2f92`, not on `461a2e184`. What came after changes product code for Windows only (`707af2f92`) and macOS only (`461a2e184`). The test that `461a2e184` extends (`Read_only_file_and_directory…`, a second
  process) ran on Linux and macOS, not on Windows. Complete net481 suite: on `e7797de0a` only.
- K2: Shared readers of several processes on a read-only volume.
- Known limit of M6: a share mounted over the directory of an open database.
- M7: nothing was run on Azure or AWS. H1: no benchmark was run.

## Merge notes
- `NativeAdmission.Open` is split into `Open`, `TryOpen` (before the lock) and `Register` (inside). A branch that changes the old body: opening and classifying belong in `TryOpen`, entry lookup and locks in `Register`; nothing in `Register` may touch a file on
  storage that is not qualified, or call the application.
- `shared-open` is joined by now. Tried here with the joined head `f96e2399f`, not pushed: six conflicts (`NativeAdmission.cs`, `.Storage.cs`, `.Unqualified.cs`, `migration-v6.md`, `shared-mode-safety.md`, `v6-decisions.md`). The resolved files are in
  `v6-review-fixes-storage-merge/` next to this log; the merge commit `368bb8f9a` exists only on the first machine. **The folder has to be uploaded with this log**; without it, follow these notes. `NativeAdmission.cs`: this branch's version, with `protectedReads` passed through `Open`, `TryOpen` and `Register`, and `HasProtectedReaders` of the joined branch. Docs: both sides.
- **No conflict shows it:** `SharedEngine.cs` gets 501 lines, one too many for the guard. The saved file has one comment line less.
- On that merge, net8.0: build, 196 tests (admission, opt-in, replaced file, classification, lock files) and 152 (protected readers, rights, linger move, fallback, Direct host) pass; the guards pass. No complete suite ran on it.
- In the merge `HoldsOldFile` went away: `RequireNoOldFile` sets `PreviousPath`, so `OpenAfterMove` of `linger` releases a participant that only lingers on the old file.
- `docs/v6-decisions.md`: D-39 is taken by `interrupts`, this branch uses D-40.
