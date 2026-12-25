# PR #3187, reviewer D-opus: whole diff in file order, tests, CI, evidence

Head bb3e305e0, base b4bd009b5. Evidence is in `D-opus-evidence/`: `ReviewD_Tests.cs.txt` (my tests),
`mutations.diff` (guards that `REVD_MUT=<name>` switches off, and the trial fix), one log per run, `run1-summary.txt`
and `run2-summary.txt`.

| # | Severity | Title |
|---|---|---|
| 1 | medium | Every rebuild on opted-in storage is refused, and the test, the contract entry and the CI job that claim it works all hide it |
| 2 | low | The rekey after a rebuild on FAT/exFAT has no test: remove it and everything passes |
| 3 | low | The `storage-admission` job drops four tests that apply there; the ledger says it does not |
| 4 | low | Unsupported lock calls and a denied `fstatfs` have no test |

## 1. Every rebuild on opted-in storage is refused, and the proof for it hides that

- **Severity:** medium. An exception in a valid, documented use, and a Direct connection that is dead afterwards. No
  data is lost. It is at the upper end of medium: it fails every time, not in a race.
- **Where:** `LiteDB/Engine/Services/RebuildService.cs:103` at the head. The same code at the same line is at the top,
  in bce0a5431 and in 15992ab07.
- **Confidence:** reproduced at the head with the storage class forced for the whole directory; traced at the top
  (identical code). Not run on a real NFS or SMB mount.

**Cause.** `BuildReplacement` opens the temporary database `<name>-temp.db` with a new `EngineSettings` that does not
copy `Admission`. That file is next to the database, so on the same network, virtual or unknown storage, and is opened
with the default `Admission=native`. `DirectProcessHost.Attach` -> `NativeAdmission.QualifyCreation` refuses it
(`NativeAdmission.Storage.cs:151`).

**Steps and wrong result.** Database on network storage, `Admission=unsafe-shared-storage`:

| Call | Result at the head | Expected (as in 5.0.21 and at the base of this PR) |
|---|---|---|
| Direct `db.Rebuild()` | `IOException`: "... `test-temp.db` is on network storage (nfs4) ... set Admission=unsafe-shared-storage" | rebuilt |
| any later call on that connection | `LiteException: This engine instance already disposed.` until it is closed and opened again | works |
| Shared `db.Rebuild()` | the same `IOException`; the connection keeps working | rebuilt |
| open a v4 file with `Upgrade=true` | the same `IOException`; the file cannot be opened there at all | upgraded |
| open with `Auto-Rebuild=true` a file marked invalid | the same `IOException` | rebuilt |

The message tells the user to set the option that is already set. Password and collation changes go through `Rebuild`
too. The migration guide says each listed setup (Azure App Service `/home`, EFS, Azure Files, WSL2 `/mnt/c`, Docker
Desktop) "opens as in 5.0.21" with the opt-in; v4 files and rebuilds do not. By the code, local storage whose locks are
ignored, and platforms without the lock ABI on a network mount with the opt-in, take the same path.

At the base the temporary engine opened without native admission on such storage, so this PR introduces the failure
(traced).

**Why nothing caught it.** Two proofs claim this works, and the third place that could show it does not try:
- `DirectHostSafety_Tests.Network_storage_opens_creates_and_rebuilds_with_the_unsafe_shared_storage_opt_in` calls
  `Rebuild()`, but `AdmissionTestHooks.UnsupportedVolume(canonical)` forces the class of that one path. `test-temp.db`
  stays on local storage and gets native admission. `contracts.json` (reader-snapshot) repeats the claim: "creates,
  checkpoints, rebuilds and reopens".
- The CI job `storage-admission` does force every path, but sets `LITEDB_TEST_ADMISSION=unsafe-shared-storage`. That
  turns on `EngineSettings.TestDefaultAdmission`, which gives the opt-in to every settings object that did not choose
  one, the rebuild's included. The job supplies exactly the value the product forgets.
- `RealStorageAdmission_Tests.Network_and_virtual_storage_is_refused_unless_opted_in`, the only one on real network and
  FUSE mounts with the opt-in, never rebuilds.

**Evidence.**

| Run | Direct | Shared | v4 upgrade | Auto-rebuild |
|---|---|---|---|---|
| plain (`rebuild-opt-in.log`) | fails | fails | fails | fails |
| with the two variables of the CI job (`rebuild-opt-in-ci-env.log`) | passes | passes | passes | my test was not valid yet in that run |
| `Admission = _settings.Admission` added (`rebuild-opt-in-with-fix.log`) | passes | passes | passes | passes |

**Proposed fix.** Set `Admission = _settings.Admission` in `BuildReplacement`. Force the directory
(`AdmissionTestHooks.VolumeUnder`) in the test above, add a Shared rebuild and a v4 upgrade, and add a rebuild to the
real-mount test (bindfs, NFS, SMB).

## 2. The rekey after a rebuild on FAT/exFAT has no test

- **Severity:** low (proof gap; I found no defect in the code).
- **Where:** `LiteDB/Client/Shared/NativeAdmission.Replacement.cs:104`,
  `(Published && live.Volume?.UnstableIdentity == true)`; the condition is unchanged at the top. Test:
  `LiteDB.Tests/Engine/UnstableIdentityAdmission_Tests.cs`.
- **Claim:** the test class says a rename can change FAT file IDs, that a rebuild therefore rekeys by the identity at
  the live path, and that `RealStorageAdmission_Tests` repeats this on real exFAT and vfat.
- **What happens:** the test forces only the name `vfat` on the runner's own disk. The file ID does not change there, so
  the first half of the condition is always true. With the second half removed, all 107 selected tests pass, both
  `UnstableIdentityAdmission_Tests` included (`mut-rekey.log`; `control-rekey.log` shows that the switch was on in the
  test process).
- **Why it matters:** if IDs do change and this branch is wrong, `Replacement.Dispose` closes the lock on the new live
  file: this process still writes the database, and another process is let in.
- **Platform facts it depends on:** Windows documents that a FAT file ID comes from the position of the directory entry
  and can change; no CI session runs on a Windows FAT or exFAT volume. For Linux I believe the kernel keeps the inode
  number of a file that is held open across a rename (the replacement is held open here), so the vfat and exFAT matrix
  sessions would not reach the branch either. I did not verify the Linux part.
- **Confidence:** reproduced (guard removed, tests pass); the Linux matrix part is suspected.
- **Proposed fix:** a test hook that returns another identity for the live path after the rename, or a FAT32/exFAT VHD
  session in the Windows matrix job.

## 3. The `storage-admission` job drops four tests that apply there

- **Severity:** low.
- **Where:** `.github/workflows/_reusable-ci.yml`, job `storage-admission`, `FullyQualifiedName!~_storage_`; ledger
  entry `v6-storage-admission-jobs-added` in `coverage-ledger.json`.
- **What happens:** the filter is meant for the storage-class tests, but it matches any name with `_storage_`. It also
  removes:
  - `Facades_share_storage_and_release_only_on_last_dispose`
  - `Fatal_storage_failure_stops_all_facades_and_refuses_attach_until_last_release`
  - `Reentrant_open_from_final_checkpoint_cannot_create_a_second_storage_core`
  - `Symlink_aliases_share_canonical_storage_and_separate_alias_wal_is_rejected`

  These check that one process has one storage core, which is what the unlocked host entry must still guarantee. The
  ledger says the job excludes "only the tests that need native admission or the platform/one-file paths", and the
  workflow comment says they "assert what the forced storage cannot provide".
- **Evidence:** all four pass with the job's two variables (`excluded-in-ci-env.log`), so they can simply be included.
- **Confidence:** reproduced.
- **Proposed fix:** exclude the storage-class tests by full name.

## 4. Unsupported lock calls and a denied `fstatfs` have no test

- **Severity:** low.
- **Where:** `DatabaseFileLock.LocksUnsupported` (`DatabaseFileLock.cs:401`) and `DatabaseVolumePolicy.cs:49`; both are
  still at the top.
- **What happens:** docs/storage-support.md and D-28(d) say ENOLCK, ENOSYS and EOPNOTSUPP mean refused storage with the
  opt-in (reason `unsupported-locks`), and D-29(b) says a denied `fstatfs` means unknown storage. With either rule
  switched off, all 107 selected tests pass (`mut-unsupported.log`, `mut-fstatfs.log`), and a search of the tests finds
  neither outcome by name. If the first rule broke, the opt-in would stop working on storage without lock support.
- **Confidence:** reproduced (rule removed, tests pass). I found no defect in the rules themselves.
- **Proposed fix:** a test hook that returns an errno for the lock call and for `fstatfs`.

## Already gone at the top
None.

## For the lead: the top does not contain the last commit of this PR
5a2287dd4 ("do not trust a folder or database replaced while open") is in neither bce0a5431 nor 15992ab07. At bce0a5431
`MacFatAdmission_Tests.Replaced.cs`, `SameDatabase` and `SameLockFile` do not exist. This is a pending carry-up, not a
defect of this PR, but whoever judges the macOS FAT code at the top sees the older version.

## Checked and found sound
- `check_trx_executed.py` fails on no tests, a skipped test, a failure or an aborted run. Every storage, arm32 and macOS
  session calls it. A wrong file system name makes the macOS tests skip, which fails the session. The evidence job
  requires all three new jobs to succeed.
- The abi-less "no lock" check is not empty: the glibc and musl legs need the same `/proc/locks` pattern to match.
- The hook-based trial-lock tests pass with the real trial removed (`mut-trial.log`), as expected: the hook answers
  first. By reading, the lock-forwarding bindfs session covers the real trial for Direct and Shared, and
  `fault-points.json` says so.
- The harness accepts only a real lock conflict as a refusal. With `LITEDB_HARNESS_REFUSAL` set it also rejects busy and
  retry.
- The macOS test with two accepted outcomes checks the row count in both, so a second host cannot pass it.

## What I read and did not read
- Read: the diff of all 56 files (the repeated ledger entries only as a pattern), the surrounding code of the rebuild,
  upgrade and recovery paths, the D-23 to D-33 rows of docs/v6-decisions.md, and the difference between this head and
  the top for the storage files.
- Not read: the end of the PR text, and the CI logs of earlier runs. I did not open the other reviewers' files.
- Could not check: macOS, Windows, QEMU/arm32, and real NFS, SMB, FUSE, vfat or exFAT mounts. All my runs were Linux x64,
  net8.0, at the head; nothing was run at the top.
