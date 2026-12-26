# Review round 2, storage: PR 3232 at `9fb89093f` (base `af3112b2b`)

Area: disk, WAL, checkpoint, recovery, rebuild, file rights, encryption. Linux x64, .NET 8 only. One reviewer, not the eight of round 1.

**Highest severity: medium. 0 critical, 0 high, 1 medium, 1 low.** One observation is not explained (O1).

## S1 (medium): a large sort in Shared mode writes the sort keys to a file in the system temp folder that every account can read

- **Where:** `LiteDB/Engine/EngineSettings.cs:455` (`SharedReadSnapshot` returns a plain `TempStream`), `LiteDB/Engine/Disk/Streams/TempStream.cs:77` (the file gets umask rights). Set by `SharedEngine.Query.cs:146` and `:399`. The code is older than this PR, but the PR's new promise does not hold for it: `docs/migration-v6.md:514` and `docs/shared-mode-safety.md` say that the sort file gets the rights of the data file.
- **Steps:** Unix, umask 022, a data file of mode 0600 in a directory of mode 0700, `Connection=Shared`. Read a sorted query whose keys do not fit into 10 MB.
- **Wrong results, all reproduced:**
  1. `/tmp/litedb_<guid>.db` has mode 0644. Another account that may not even enter the database directory read the sorted field values from it. With a password the content is encrypted.
  2. If the process is killed during the query, the file (37 MB in the test) stays. A later clean run does not remove it.
  3. Without a usable temp folder the query fails with `DirectoryNotFoundException`, and on a temp folder of 8 MB with "No space left on device". 5.0.21 sorts beside the database: with the same missing temp folder and a 31 MB file it returns all 80,000 rows. Direct mode in v6 worked without a temp folder too.
- **Expected:** the sort file has the rights of the data file, as in Direct mode, and does not need a system temp folder.
- **Evidence:** `SharedSortFileRights_Tests.cs`: Direct passes, both kinds of Shared fail on the head.
- **Proposed fix:** give each Shared snapshot its own uniquely named sort file beside the database, created through `DatabaseFileRights.Create`. Only where that directory cannot be written, use the temp folder with mode 0600. On Unix the name can be removed right after the open, so a killed process leaves nothing. `EngineSettings.TempStream` of the caller is also skipped on this path (read in the code, not tested).

## S2 (low): a new file beside the database is open to the creator's own group for a moment

- **Where:** `LiteDB/Client/Shared/DatabaseFileRights.cs`, `Create`: the file is created with the final mode, and gets its group only after that.
- **Steps:** data file `alice:dbg` 0660; `bob` (primary group `bob`, member of `dbg`) creates the log with umask 002.
- **Wrong result:** `openat(... O_CREAT|O_EXCL, 0660)`, then `fchown(-1, dbg)`. Between the two calls the file belongs to group `bob` with group rights. A member of that group who opens it then keeps the handle and can read the later log. Seen with strace; nobody was made to win the race.
- **Proposed fix:** always create with 0600, as already done when there is an access list. `Apply` sets the final mode.

## O1: one thread that did not return, not explained

In one early run of `dispose-interrupt.cs` (Direct, random `Thread.Interrupt`, `Dispose` beside running calls) a worker thread had not ended 20 s after `Dispose`. Test suites ran at the same time. It did not come back in about 3,460 later rounds of the same test family, part of them under disk load, so there is no stack and no cause. That first version of the program also had interrupt faults of its own (one ended the process), so it may be the program. Not a finding.

Update, 11:22 UTC: the work on #3232 reports that `InterruptStress_Tests.Direct` also hung once in hosted CI (arm64, net10.0), so this is probably a real defect. Its suspicion, not proven yet: `ReaderWriterLockSlim` of the WAL index loses a waiter count after a second interrupt.

## Round 1 fixes checked

| Fix | How | Result |
|---|---|---|
| Rights, group, rebuild (#3131, #3132) | two real accounts, kill, rebuild by the other account | holds, except S1 and S2 |
| Direct without a home folder (#3131 H2) | numeric account, no home: create, checkpoint, rebuild, also with password | holds |
| Two writers after a read-only close (#3131 H1) | 505 processes that switch between reading and writing | no accepted write missing; only 55 writes were accepted, so this is weak evidence |
| Stacked mounts (#3187 M4) | five real stacked mounts, one with a space in its name | opens and reads back on all |
| Stream database and Dispose (#3210 1, 2) | 74 rounds in memory, 345 on a file stream with interrupts; 30 databases copied between calls and opened | no lost commit |
| Interrupts (#3210 3 to 9) | about 3,460 rounds, all in Direct, encrypted or on streams | no lost commit |
| Replaced file (#3187 H1, M1) | the tests of the PR; Direct across two processes by hand | holds; Direct across processes keeps the old file, as documented |

Tests of the PR in this area, net8.0, in three groups that overlap a little: 4,254 passed, 18 failed, 27 skipped. All 18 could not find the v4 test files, because I ran a copy of the build output outside the repository. Run again from the repository, they all pass.

## Looked for and not found

- Process kills: 195 databases (plain, encrypted, Shared, and files written alternately by 5.0.21 and v6), several kills each: no lost commit, no damaged index, rebuild fine.
- Full disk on a small tmpfs (plain, encrypted, Shared), then more space and a rebuild. An early version of the script reported two lost writes with a password; it dropped the last lines of output on a timeout. With complete output there was none.

## Not checked

Windows (`WalFileStream` was only read), macOS, .NET Framework, .NET 10, Native AOT, real power loss, network storage, ReFS. The Shared coordination files were reviewed separately.

---

# Recheck of the fixes, 2026-12-25, head 9b233a86e

**S1, S2 and O1 are closed. One new low finding (S3, documentation only). Nothing above low.**
Same limits as before: one reviewer, Linux x64, .NET 8. Windows, macOS, .NET Framework, .NET 10 and Native AOT were not run here.

| Finding | Result | How it was checked |
| --- | --- | --- |
| S1 sort file | Closed | Direct, Shared and `Shared One File=false`: the file is beside the database and already deleted while in use. After a kill nothing is left beside the database or in `/tmp`. With a missing temp folder all 60,000 rows come back. |
| S2 rights window | Closed | System call trace with a second account: created with 0600, then the group, then 0660. |
| O1 hang | Cause proven, closed | `harness/old-lock-hang.cs` runs the PR's lock test against `ReaderWriterLockSlim`: 10 of 10 runs leave readers waiting for ever. The PR's test passes with the new lock. Dispose with interrupts: 2,485 rounds, no hang, no lost commit. |

Also run on this head:

- 197 PR tests of the changed parts: all pass. The full suite was not run here.
- Process kills: 48 databases (plain, encrypted, Shared, alternating with 5.0.21), 0 bad. Full disk: 22 cases, 0 bad. Stream model: 10 seeds, 0 bad.
- Parallel large sorts, five threads, each value compared: 416 sorts in six kinds of connection, 0 wrong. Speed against 9fb89093f is the same within the noise.
- Full disk during a sort: Direct stops the engine with a clear error, Shared goes on; Shared sorts right again once there is space.
- File name lengths 200 to 255: names that worked still work, names whose log does not fit are refused at the open. The refusal leaves an empty data file and `.litedb-admission`.
- Logs left by a killed 5.0.21, with two real accounts and root: rights only shrink, documents stay, a read-only open changes nothing.

## S3 (low, documentation): the open does not always succeed when the log belongs to another account

`docs/migration-v6.md:516` and `docs/shared-mode-safety.md:224` say that for an account that may not change the rights of an old log, the database still opens. With the usual log of 5.x (`bob:bob 0644`, beside a data file `alice:dbg 0660`) it does not: `alice` gets `UnauthorizedAccessException: Access to the path 'x-log.db' is denied`, in Direct and Shared.
5.0.21 opens the same files, reads all 300 documents and fails at the first write. v6 with `ReadOnly=true` opens and reads them too. Nothing is lost, and an open by the owner of the log or by root fixes it.
Suggested text: the database opens if that account may write to the log; otherwise the open is refused, and the owner of the log or root must open it first (or run `chmod`).
Reproduce: `harness/old-log-rights.sh`, case "other owner, not mine".
