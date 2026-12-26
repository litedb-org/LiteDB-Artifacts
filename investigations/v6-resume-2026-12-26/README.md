# Files for resuming the LiteDB v6 work

Collected on 2026-12-26, when the work was paused. The overview is the issue "Resume LiteDB v6 work" in litedb-org/LiteDB.
These are working files: reports, repro programs, harnesses and trial patches. They were written while the code changed, so a
report describes the commit named in it, and many of its findings are fixed since. The issue says what is still open.

| Folder | Contents |
|---|---|
| `bug-scout/` | How the bugs were picked (`top-8.md`, `picks-9-14.md`), one console program for all of them (`repro/Probe.cs`) and small damaged databases |
| `fault-tests/shared/` | Fault test of Shared mode with real processes, kills, a full disk and a power loss on ext4 |
| `fault-tests/encrypted/` | Fault test of encrypted files: crash, power loss, I/O errors |
| `fault-tests/upgrades/` | Fault test of upgrades from v4 and 5.x, with v4 files |
| `fault-tests/windows-macos/` | FaultLab, a fault test for Windows and macOS on hosted runners |
| `fault-tests/failed-log-sync/` | A failed sync of the log, then a reopen |
| `fault-tests/stream-full-disk/` | A database opened through a stream on a full disk (#3242) |
| `older-faults/issue-2785/` | A failed sync during a checkpoint: tests and a trial fix |
| `older-faults/issue-3258/` | A damaged v4 file and a prototype for #3258 |
| `v6-join/issue-3195/` | Trial merge of an older version of #3248 into v6 (`v6-merge.bundle`), and `V6Cases_Tests.cs`, to be run after the real merge |
| `v6-join/index-migration/` | What must hold where #3237, #3239 and #3240 meet |
| `v6-join/date-extremes/` | A finished change that has no pull request yet; it needs #3250 first |
| `v6-join/two-accounts/` | Checks the rights of database files with two real accounts |
| `reviews-of-3232/` | Reports, tests, scripts and trial patches of review rounds 2 to 6 of #3232 |
| `pull-request-reviews/` | Probe programs and trial patches for the reviews of #1969, #2576, #2766, #3053 and #3171 |

Before you run something:

- Paths in the scripts are those of the machine they were written on, for example `/home/user/LiteDB` or `/tmp/w`. Adjust them.
- Open copies of the database files, never the originals.
- Some scripts mount file systems, change accounts or fill a disk. Read them first and use a throwaway machine.
- A bundle is read with `git fetch <file> <branch>` in a clone that has the commits named in it.
