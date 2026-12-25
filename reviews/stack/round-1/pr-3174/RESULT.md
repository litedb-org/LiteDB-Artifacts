# PR #3174, round 1: result

Base `5f71605a3`, head `39a63f931`. Everything below was checked at the top of the stack, `bce0a5431`. The code and text concerned are the same in #3210 (`67b60845d`).

## 1. Verdict

**Highest valid severity: medium. 0 critical, 0 high, 6 medium, 9 low.** Two reported findings were rejected.

Nobody found a way to lose or damage committed data in the database itself. All eight reviewers delivered. I checked every finding myself on Linux x64, .NET 8 (M2 on .NET 10). My programs and logs are in `lead-tests/`.

| ID | Severity | Finding | Kind | Found by |
|---|---|---|---|---|
| M1 | medium | A database moved or renamed after the last Shared `Dispose` cannot be opened under its new name for 1 s | code | A-opus, B-opus, C-opus |
| M2 | medium | `File.Copy` over the file and `File.Create` are refused for 1 s on Linux after a read | code or docs | A-opus |
| M3 | medium | Writable connections disposed at the same time all skip the idle checkpoint | code | B-opus |
| M4 | medium | With `durable commits=false`, the documented file copy can miss committed data | docs | C-sol, C-opus |
| M5 | medium | The test cited for the opener/drain guard passes without the guard | test | D-opus |
| M6 | medium | `Dictionary<DateTimeOffset, T>` keys come back with day and month swapped | code, older than this PR | C-opus |
| L1 | low | A Direct open that meets the end of a peer's own drain is refused | code | B-opus |
| L2 | low | Guide: a missing read-only file throws 101; in Shared mode it does not | code or docs | C-opus |
| L3 | low | Guide does not mention `RebuildOptions.RemovePassword` | docs | C-opus |
| L4 | low | Guide's edit list omits two connections with different settings in one process | docs | C-opus |
| L5 | low | `ReleaseIdle` throws when the folder is gone | code | C-opus |
| L6 | low | Guide: a process that cannot write the directory "keeps working" is too broad | docs | C-opus |
| L7 | low | Two outdated statements in `connection-string-parsing.md` | docs | C-opus |
| L8 | low | Two false gap texts in the safety evidence | evidence | D-opus |
| L9 | low | The "linger off" row of the descriptor report runs with linger on | test | D-opus |

## 2. Valid findings

### M1. A database moved or renamed after the last Shared `Dispose` cannot be opened under its new name for the linger interval

- **Severity:** medium. Ordinary code that worked in 5.0.21 throws. It ends by itself after 1 s, and no data is affected.
- **Where:** `LiteDB/Client/Shared/NativeAdmission.cs:136-138` (refusal) and `:98`; `SharedParticipantRegistry.cs:266` (release by path only). Docs that say the opposite: `docs/release-notes.md:286-287`, `docs/shared-one-file-linger.md:100`, `docs/migration-v6.md:30` and `:438`.
- **Steps, default settings:** open `a.db.tmp` with `connection=shared`, write, `Dispose`; `File.Move("a.db.tmp", "a.db")`; open `a.db`, Shared or Direct. Moving the folder does the same.
- **Wrong:** `IOException: Database admission refused: this process still has the database open in another mode or under another path`. If another process lingers, the opener gets "already open through a different canonical path" (Shared) or "another process holds incompatible Direct/Shared access" (Direct). **Expected:** it opens.
- **Cause:** admission is keyed by the file's identity and the idle participant's entry keeps the old path. An open releases only an idle participant registered under its own path. A peer process cannot be asked to leave, because the new name has no `-shm`.
- **Evidence:** reproduced in one process and across two. `lead-tests/file-work/top-bce0a5431.log`, `lead-tests/concurrent-dispose/top-bce0a5431.log` (last lines), `lead-tests/move-and-expiry-tests-top-bce0a5431.log`. Tests: `B-opus-tests/ReviewLingerMove_Tests.cs` (3 linger cases fail, 2 `linger=0` cases pass). macOS shares the code but was not run.
- **Fix:** if the entry found by identity has another path and only an idle participant holds it, release that participant outside the admission gate and retry once. For another lingering process, document on all platforms that `ReleaseIdle(old name)` must come before the move. `ReleaseIdle(new name)` does not help; name `ReleaseAllIdle()` in the message.

### M2. On Linux, `File.Copy(..., overwrite: true)` over the database and `File.Create` are refused for the linger interval when the last connection read something

- **Severity:** medium. An ordinary restore or template reset throws, and the docs promise that it works. `ReleaseIdle` avoids it.
- **Where:** `LiteDB/Client/Shared/SharedMemoryReaderTable.Linger.cs:472` keeps the cached read snapshot for the whole interval; `SharedSnapshotCache.cs:39-41`. Docs: `docs/shared-one-file-linger.md:73` and `:100`, `docs/release-notes.md:286-287`, `docs/migration-v6.md:30` and `:438`.
- **Steps:** open `a.db` with `connection=shared`, read, `Dispose`; `File.Copy("template.db", "a.db", true)`.
- **Wrong:** `IOException: The process cannot access the file ... because it is being used by another process`, for about 1 s. **Expected:** it works, as in 5.0.21 and as the docs say.
- **Cause:** on Unix .NET takes a shared `flock` for its file streams and an exclusive one for `FileShare.None`. The idle participant keeps open streams on `a.db`. My log lists its descriptors on `a.db` and the shared `flock`s of the process, but does not match lock to file. A last connection that only wrote does not cause it, and `File.WriteAllBytes` works.
- **Evidence:** reproduced, `lead-tests/file-work/top-bce0a5431.log`. It works with `shared linger=0`, with `ReleaseIdle` first, and on 5.0.21 (`A-opus-tests/file-work-5.0.21/rep5.log`). D-02 accepts this effect for Windows only.
- **Fix:** either let an idle participant keep no .NET stream with a `flock` on the data file on Unix, or correct the four places: `ReleaseIdle` first, on every platform.

### M3. Two or more writable connections of one process that are disposed at the same time all skip the idle checkpoint

- **Severity:** medium. No commit is lost, because the WAL stays valid. `.db` alone stays incomplete with no time limit while a read-only process is attached, against an explicit promise.
- **Where:** `LiteDB/Client/Shared/SharedEngine.Linger.cs:65`, `SharedMemoryReaderTable.Linger.cs:138`. Promise: `docs/shared-one-file-linger.md:308-335`; this case is not among its exceptions.
- **Steps, default settings:** a read-only process has the file open. A second process has two connections, each inserts, and both are disposed at the same time. Copy `.db`.
- **Wrong:** the copy lacks the commits and `-log` keeps them, also after the interval. **Expected:** the last writable `Dispose` completes `.db`.
- **Cause:** both read `_writableFacades == 2` in `LastWritableFacade`, both return, and only then do both leave. Between processes the "leaving" word prevents exactly this; inside one process nothing does.
- **Evidence:** reproduced, `lead-tests/concurrent-dispose/top-bce0a5431.log`: incomplete in 100 of 100 rounds with two connections and 99 of 100 with four; 0 of 200 when disposed one after another. `B-opus` found 0 of 200 without the read-only process. Program: `B-opus-tests/concurrent-dispose/`. **Start it with `dotnet x.dll run`, never with `dotnet run`: there it starts copies of itself without end.**
- **Fix:** let each writable leaver mark itself as leaving under the participant's gate before the check, so that the last one to mark itself runs the step. Test with two threads and a read-only peer.

### M4. With `durable commits=false`, copying the files as documented can miss committed data

- **Severity:** medium (C-sol reported high). The original database keeps everything, the option is not the default, and the copy must fall into the second after the last `Dispose`. The result is a backup that is incomplete without any error.
- **Where:** `docs/shared-one-file-linger.md:72` ("Nothing changes the files later, unless another process committed"); `docs/release-notes.md:299-300` ("Copying `.db` and `-log` together needs no check"); `docs/migration-v6.md:27` (recommends the option as "restores the 5.x behaviour" and names only power loss).
- **Steps:** `connection=shared;durable commits=false`, insert, `Dispose`. Copy `.db`; the linger interval ends and its checkpoint empties the WAL; copy `-log` if it exists.
- **Wrong:** 0 of 1 committed rows in the copy. **Expected:** the instructions give a complete copy.
- **Evidence:** reproduced, `lead-tests/copy-pair/`: durable commits or `shared linger=0` give 1 of 1. 5.0.21 gives 1 of 1 (`C-sol-tests/examples.log`).
- **Note:** the behaviour itself is settled (D-17). Only the instructions are wrong; other places in the guide already say to call `ReleaseIdle` before copying the bare `.db`.
- **Fix:** in all three places: with `durable commits=false` in Shared mode, call `ReleaseIdle(file)` before copying or replacing the files, also when both are copied.

### M5. The test cited for the opener/drain guard passes with the guard removed

- **Severity:** medium, as a serious gap in proof for a safety claim. The product is correct today.
- **Where:** guard `LiteDB/Client/Shared/SharedMemoryReaderTable.cs:219` (`while (_inspecting != 0) Monitor.Wait(_gate);`); test `LiteDB.Tests/Internals/SharedLingerTickerRaces_Tests.cs:129`, unchecked wait at `:144`; claim `.github/safety/fault-points.json:2907-2909` ("releases nothing until the inspection ends").
- **Steps:** remove the guard and run the linger tests. **Wrong:** all pass. **Expected:** the named test fails.
- **Evidence:** reproduced. Without the guard all 422 existing `SharedLinger*` tests pass and only the 4 new cases fail (`lead-tests/drain-guard/guard-removed.log`). With the guard 426 of 426 pass (`guard-present.log`). D-opus also saw a `NullReferenceException` from a plain read-only open without the guard.
- **Fix:** assert that the wait timed out, and for the read-only case wait for `idle.Closed`. Ready to use: `D-opus-tests/InspectionPinProof_Tests.cs`.

### M6. `Dictionary<DateTimeOffset, T>` keys come back with day and month swapped under de-DE, en-GB and similar cultures

- **Severity:** medium. Silently wrong values, but an uncommon key type. Older than this PR: the same code is in `dev`. The guide calls it a "known open bug" (`docs/migration-v6.md:507`), but I found no issue for it and it is not in the known list.
- **Where:** `LiteDB/Client/Mapper/BsonMapper.Serialize.cs:239-243` writes with the current culture; `BsonMapper.Deserialize.cs:378` reads with the invariant one.
- **Steps:** culture de-DE; save an entity with the key 3 April 2024; read it. **Wrong:** 4 March 2024. For 13 April the read throws 221. **Expected:** the same key.
- **Evidence:** reproduced, `lead-tests/library-users/v6-top-bce0a5431.log`. 5.0.21 threw `InvalidCastException` for every such read (`5.0.21.log`), so v6 turns an error into wrong data. The code comment gives compatibility as the reason, but 5.0.21 could not read these keys into an entity.
- **Fix:** write `ToString("o", CultureInfo.InvariantCulture)`, as for `DateTime`; the reader accepts both forms. Then remove the exception from the guide and the release notes.

### L1. A Direct open that meets the end of a peer's own drain gets one retry and can be refused

- **Severity:** low. A very short window; a second open works.
- **Where:** `LiteDB/Client/Shared/SharedExclusiveRequest.cs:110-112`; the peer releases admission last (`SharedMemoryReaderTable.cs:261-262`).
- **Steps:** a peer's interval ends; it has released slot and map but not yet native admission when a Direct open runs. **Wrong:** "another process holds incompatible Direct/Shared access". **Expected:** it waits for the release, as after a request (`ReleaseTail`).
- **Evidence:** reproduced only with a forced delay of 50 ms (`B-opus-tests/ReviewLingerExpiry_Tests.cs`, `lead-tests/move-and-expiry-tests-top-bce0a5431.log`). B-opus: 1236 natural attempts all succeeded.
- **Fix:** when the coordination file exists and its map is retired, retry within `ReleaseTail` on this path too.

### L2. A missing file opened read-only throws `LiteException` 101 only in Direct mode

- **Where:** `docs/migration-v6.md:503`, `docs/release-notes.md:844-845`; the exception comes from `LiteDB/Client/Shared/DatabaseFileIdentity.cs:36`.
- **Steps:** `filename=missing.db;readonly=true;connection=shared`, read. **Wrong:** `FileNotFoundException`. **Expected:** 101, as the guide says when it asks for the `catch` to be changed.
- **Evidence:** reproduced, `lead-tests/library-users/v6-top-bce0a5431.log` (C3). **Fix:** throw 101 in Shared mode too, or limit the sentence to Direct.

### L3. The guide does not say that `RebuildOptions { Password = null }` keeps the password

- **Where:** `LiteDB/Engine/Structures/RebuildOptions.cs:20-49`; `RemovePassword` appears nowhere in `docs/`.
- **Steps:** rebuild an encrypted file with `Password = null`, then open it without a password. **Wrong:** 217. In 5.0.21 the file is decrypted, although that rebuild call then throws 216. **Expected:** the guide names the change.
- **Evidence:** reproduced on both versions (C4 in both logs). The new default is safer. **Fix:** one row: use `RemovePassword = true` to decrypt.

### L4. The guide's edit list omits two connections with different settings in one process

- **Where:** `docs/migration-v6.md:22-43`; the only hint is "Align host settings" at `:443`.
- **Steps:** with a Direct connection open, open the same file with `readonly=true`, another `initial size` or `upgrade=true`. **Wrong:** `InvalidOperationException: Incompatible Direct engine settings`, and nothing in the list prepares the reader for it. All three open in 5.0.21 on Linux.
- **Evidence:** reproduced on both versions (C5 in both logs). **Fix:** one row: use the same connection string for all connections of a process.

### L5. `LiteDatabase.ReleaseIdle(file)` throws `DirectoryNotFoundException` when the folder is gone

- **Where:** `LiteDB/Client/Shared/SharedParticipantRegistry.cs`, `ReleaseIdle` through `DatabaseFileIdentity.CanonicalPath`.
- **Steps, Linux:** `Dispose`, delete the folder, `ReleaseIdle(file)`. **Wrong:** an exception from a clean-up call. **Expected:** no-op, as for a missing file.
- **Evidence:** reproduced (C7). **Fix:** treat a missing folder as "no idle participant", if possible after looking up the last known path.

### L6. "A process that cannot write the database directory keeps working" is too broad

- **Where:** `docs/migration-v6.md:232-235` (added by a later PR of the stack).
- **Steps:** a writable file in a directory without write access; open with default settings and only read.
- **Wrong:** a 5.0.21 file in Direct mode, and any file in Shared mode without coordination files, throw `UnauthorizedAccessException`. 5.0.21 reads all of them. Only a converted file in Direct mode works as stated. Direct with `readonly=true` works for both kinds of file.
- **Evidence:** reproduced on both versions (C9 in both logs). **Fix:** limit the sentence to Direct and converted files, and name `ReadOnly=true`.

### L7. Two outdated statements in `docs/connection-string-parsing.md`

- The list of keys that are recognised without a file name omits `admission` (`ConnectionString.cs:294` accepts it; reproduced, C8).
- Lines 117-126 still announce transaction handles as future Phase 4 work, although `BeginTransaction()` exists.
- **Fix:** add the key; link to `transaction-handles.md` instead.

### L8. Two false gap texts in the safety evidence

- `.github/safety/fault-points.json:2685`: "No parking exists yet (S6): every release disposes the connection." Parking is part of this PR and on by default.
- `.github/safety/contracts.json:2244`: "ABI-2 remains opt-in ... Windows, Linux ARM64 ... remain unqualified." One-file is the default (D-01) and both platforms are qualified. This text is older than the PR.
- **Evidence:** text against code. **Fix:** rewrite both for the current state.

### L9. The "linger off" row of the descriptor report is measured with linger on

- **Where:** `LiteDB.Tests/Internals/SharedLingerTickerLifetime_Tests.cs:187-197`. The connections of the "off" loop do not set `SharedLinger`, and the default is 1000.
- **Effect:** the printed comparison is wrong; nothing asserts on it. **Evidence:** read. **Fix:** `SharedLinger = 0` in that loop.

## 3. Already gone at the top, known, rejected

**Already gone at the top**
- From C-sol: the guide's texts about cloned global mappers, the unsigned assembly and unchanged `Select` source are already corrected.

**Known**
- None of the findings is one of the listed known items.

**Rejected**
- C-sol F2 (low), the guide's second C# program deletes its folder while the connection lingers and so fails on Windows: hosted Windows runs exactly this program with .NET 8 and .NET 10, and it exits 0 (run 51603453867, `documentation-migration-v6-2-run`).
- D-sol (medium), no proof that the parked connection is adopted: `SharedLingerParking_Tests.Reopen_with_equal_settings_adopts_the_parked_connection` asserts it and fails 2 of 2 under the reviewer's own mutation (`lead-tests/parked-null-mutation.log`). The criticised test does not claim it.

**Not counted, for the leads of the earlier phases**
- B-opus saw "Rebuild recovery is incomplete ... restore a complete database before removing this marker" from openers during another process's normal rebuild, in a stress mix with Direct and read-only opens (`B-opus-tests/stress/run2.out`). The code is older than this PR. With Shared connections only, I did not see it in 4626 opens next to 49 rebuilds (`lead-tests/rebuild-reader/rb.log`). Its cause in the mixed case is not examined.

## 4. What nobody read or could not check

- **Platforms:** nobody ran anything on Windows, macOS, ARM64, .NET Framework or Native AOT. M1 and M2 on macOS are assumed from shared code. The Windows result used above comes from hosted CI.
- **Power loss:** order of writes and syncs was only read, plus the simulated tests (A-sol).
- **Not read or only skimmed:** `docs/shared-one-file-linger-local-evidence.json` (nobody), `markers.json`, the class timings in `p5-intel-process-internals-capacity.json`, the table rows of `docs/validation/p5-reachability.md`.
- **Depth differs:** D-opus read the product diff in full; D-sol and C-sol read much of the diff only in part. B-sol's first pass was thin and had no test run; after I sent it back it covered the listed interleavings and ran 7 focused tests.
- **Published benchmark numbers** in the guide and the linger document were not checked.
- **#3210:** only A-opus, B-opus and C-sol ran with it. I compared the affected files and ran at `bce0a5431`.
- No full suite was run.

## 5. Running this round

- Memory and disk were sufficient (54 GB and at least 34 GB free), so both batches ran with four reviewers.
- My mistake: I started B-opus's harness with `dotnet run`, and it started about 1,090 copies of itself between 17:30 and 17:35. I stopped exactly those processes and removed their 1,088 folders in `/tmp`. The machine may have been slower for the other leads during that time.
- The reviewers' worktrees that I could identify, and mine, are free of `bin` and `obj`.
