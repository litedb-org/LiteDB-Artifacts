# PR #3174, area C (behaviour for library users) — C-opus

Head `39a63f931`, base `5f71605a3`, top `bce0a5431`, #3210 `67b60845d`.
Line numbers are at the top unless marked "head". Test sources and outputs: `C-opus-tests/`.
Comparison runs used the NuGet package 5.0.21 against a Release build of the top (.NET 8 and netstandard2.0 build), Linux x64, ext4/tmp.

Count: critical 0, high 0, medium 2, low 7.

The edit list (findings 5 and 6) and the "101" and "cannot write the directory" sentences (findings 3 and 9) were added by later PRs of the stack, so they are at the top but not at head. All runs were made at the top; statements about head are from reading.

## Findings

### 1. Medium: after a default Shared close, a moved or renamed database cannot be opened under its new name for up to 1 s (Linux; macOS by the same code)

- Where: `LiteDB/Client/Shared/NativeAdmission.cs:138` (head `:144`), `LiteDB/Client/Shared/DatabasePathLock.cs:45` for other processes.
  Contradicted docs: `docs/release-notes.md:287`, `docs/shared-one-file-linger.md:100`, `docs/migration-v6.md:30` and `:438` ("required on Windows").
- Steps: `using (var db = new LiteDatabase("filename=a.db;connection=shared")) { insert }`, `File.Move("a.db", "b.db")`, open `b.db` (Shared or Direct) in the same process. This is the usual "build a file, then rename it into place" or "archive the old file" pattern.
- Result: `IOException: Database admission refused: this process still has the database open in another mode or under another path … Incompatible local Direct/Shared access or database alias.` From a second process: `IOException … The physical database is already open through a different canonical path. Use one path for all connections…`.
- Expected: opens, as 5.0.21 does and as the docs say ("On Linux and macOS the operations succeed; the next open sees the new file").
- Evidence: `x6 move` matrix. Fails with the default; works with `shared linger=0`, `shared one file=false`, a Direct first connection, `ReleaseIdle(old name)` before or after the move, or a 1.5 s wait. 5.0.21 always works.
- Cause: the lingering participant keeps its admission entry, which is found by inode but was registered under the old path. The open only releases idle participants of its *own* path (`ReleaseIdleForOpen(settings.Filename)`), so nothing asks this one to leave. The user's natural guess `ReleaseIdle(new name)` does not help either: the lookup is by path (`SharedParticipantRegistry.cs`, `ReleaseIdle`).
- Data is not affected; the open works once the interval is over.
- Confidence: reproduced on Linux, same process and second process. macOS traced only.
- Fix: when the entry with the same inode has another path and is held only by an idle participant, release that participant (by the entry's path, outside the gate) and retry once. For other processes, and until fixed: say in the three docs that `ReleaseIdle(old name)` is needed before a move on every platform.

### 2. Medium: `Dictionary<DateTimeOffset, T>` keys come back with day and month swapped, without an error, under de-DE, en-GB and similar cultures

- Where: `LiteDB/Client/Mapper/BsonMapper.Serialize.cs:239` (head `:231`), `BsonMapper.Deserialize.cs:378`. Not introduced by this PR; this PR's guide documents it (`docs/migration-v6.md`, dictionary-key row: "known open bug") without an issue number.
- Steps: `CultureInfo.CurrentCulture = de-DE`; save an entity with key 3 April 2024; read it.
- Result: the key is 4 March 2024. With a day above 12 the read throws `LiteException` 221. Expected: the same key.
- 5.0.21 threw `InvalidCastException` for every such read, so v6 turns an error into silently wrong data. The comment gives compatibility with the old spelling as the reason, but 5.0.21 could never read those keys through the mapper. The written form also drops fractions of a second.
- Confidence: reproduced.
- Fix: write `"o"` with the invariant culture, as already done for `DateTime`; keep the current reader, which accepts both forms. Then drop the exception from the guide row.

### 3. Low: the guide says a missing file opened read-only throws `LiteException` 101, but in Shared mode it still throws `FileNotFoundException`

- Where: `docs/migration-v6.md:503`, `docs/release-notes.md:845`; unchanged in #3210.
- Steps: `new LiteDatabase("filename=missing.db;readonly=true;connection=shared")` and read. Result: `FileNotFoundException: Database does not exist.` Direct: `LiteException` 101. Someone who follows "Change the `catch`" loses the Shared case.
- Confidence: reproduced. Fix: throw 101 in Shared mode too, or limit the sentence to Direct.

### 4. Low: the guide does not say that `RebuildOptions { Password = null }` no longer removes the password

- Where: `LiteDB/Engine/Structures/RebuildOptions.cs:20-49`; no mention of `RemovePassword` in the guide or release notes.
- Steps: open an encrypted file, `db.Rebuild(new RebuildOptions { Password = null })`, then open without a password.
- Result in v6: the call succeeds, the file stays encrypted and the open throws 217. In 5.0.21 the file is plain afterwards (the call itself then threw 216 "File is not encrypted", but the data file was decrypted and opens without a password). v6 needs `RemovePassword = true`.
- Confidence: reproduced on both versions. The safer default is fine; it is the missing sentence that misleads. Fix: one row in the API table.

### 5. Low: the "If your code does one of these" list omits that two connections of one process with different settings are refused

- Where: `docs/migration-v6.md:22-43`; the only trace is "Align host settings" in the later table (`:443`).
- Steps (one process, first connection still open): Direct writable plus Direct `readonly=true` on the same file; or a second connection that differs only in `initial size` or `upgrade=true`.
- Result: `InvalidOperationException: Incompatible Direct/Shared engine settings for an already-open physical database. Close all facades and results before changing settings.` All of these opened in 5.0.21. The list otherwise names the case "two processes without `connection=shared`", so a reader concludes that one process is unaffected. An "admin/report" connection with `readonly=true` beside the app's main one is a normal pattern.
- Confidence: reproduced. Fix: one row: "Opens one file twice in a process with different settings → use the same connection string for all of them".

### 6. Low: the first row of the edit list says `durable commits=false` "restores the 5.x behaviour", but in Shared mode a copy of `.db` taken after `Dispose` then lacks committed data

- Where: `docs/migration-v6.md:27`. The truth is in the same guide at `:439` and in `docs/shared-one-file-linger.md:71`.
- Steps: `connection=shared;durable commits=false`, insert, dispose, `File.Copy("a.db", "backup.db")`. Result: the copy has 0 of the committed rows (they are in `a-log.db` until the 1 s interval ends). Likewise restoring a copy over `a.db` in that second replays the later commits over it, without an error. In 5.0.21 the last `Dispose` checkpointed and both were safe.
- The behaviour itself is a settled decision (Q2). The defect is that the row that recommends the option names only the power-failure cost, and sends a user with a file-copy backup into a silently incomplete backup.
- Confidence: reproduced. Fix: add to that row "in Shared mode call `LiteDatabase.ReleaseIdle(filename)` before copying or replacing the file".

### 7. Low: `ReleaseIdle(file)` throws `DirectoryNotFoundException` when the folder is already gone, although a missing file is a no-op

- Where: `LiteDB/Client/Shared/SharedParticipantRegistry.cs` (`ReleaseIdle` → `DatabaseFileIdentity.CanonicalPath`).
- Steps: on Linux, dispose, `Directory.Delete(folder, true)`, `LiteDatabase.ReleaseIdle(file)` (clean-up code in the other order, or a path whose folder never existed). Result: `DirectoryNotFoundException: Database directory does not exist`. Expected: nothing to release, as for a missing file in an existing folder.
- Confidence: reproduced. Fix: treat a path that cannot be resolved because its folder is missing as "no participant", after trying the last known canonical paths; or document the exception.

### 8. Low: two stale or incomplete statements in `docs/connection-string-parsing.md`

- The list of options that are recognised as a single key (no filename) omits `admission`, though `LiteDB/Client/Structures/ConnectionString.cs:294` treats a bare `admission=native` as an option, not as a file name (reproduced: filename is empty).
- Lines 117-126 still say cooperative waiting is "deferred to Phase 4's" work and "Phase 4 will introduce thread-independent transaction handles". `BeginTransaction()` exists at the top and the guide recommends it, so a reader is told that the feature does not exist yet.
- Confidence: traced and reproduced (first), read (second). Fix: add the key; replace the paragraph with a link to `transaction-handles.md`.

### 9. Low: "On Linux a process that cannot write the database directory keeps working with an existing database" holds only for Direct connections and files v6 has already converted

- Where: `docs/migration-v6.md:232-235` (sentence added above this PR, commit `508928a7a`; not at head; unchanged in #3210). I did not run head.
- Steps: a database file the account can write in a directory it cannot write (mode 0555; for example a single file mounted into a container), opened with the default connection string and only read.
- Results at the top:
  - 5.0.21 file, Direct: the first read throws `UnauthorizedAccessException: Access to the path '…-log.db' is denied`, because the writable open wants to convert the file. 5.0.21 returned all 2000 rows.
  - Any file, `connection=shared` without existing coordination files: `UnauthorizedAccessException: Database access denied: …-shm`. 5.0.21 read it. The guide row at `:477` covers read-only connections only.
  - Converted file, Direct: reads work, as stated.
- Neither message points at the remedy (`ReadOnly=true` for Direct; conversion or `<database>-lock` beforehand for Shared), and no row of the guide has the case.
- Limited effect: writing never worked there in 5.0.21 either (no `-log` can be created), so only programs that just read are affected, and `ReadOnly=true` with Direct works on both kinds of file.
- Confidence: reproduced. Fix: limit the sentence to Direct and converted files, and add "open it with `ReadOnly=true`".

## Already gone at the top

None found.

## What I read, ran and could not check

Read at the top: `docs/migration-v6.md`, `connection-string-parsing.md`, `checkpoint-modes.md`, `shared-one-file-linger.md` in full; `release-notes.md` mostly (all of this PR's additions); parts of `transaction-handles*`, `storage-support.md`, `direct-process-host.md`, `shared-one-file-ownership.md`, `v6-decisions.md`; the documentation diff of #3210. Code: connection string parsing and rendering, `EngineSettings` and its fingerprint, `LiteDatabase` and `LiteDatabase.Idle`, the Shared lease, participant registry, native admission, `SharedEngine` (part), `$database`, `RebuildOptions`, dictionary mapping.

Checked and found correct (5.0.21 beside v6, about 190 cases, plus v6-only runs):

- Every row of the guide's "If your code does one of these" list that can run on Linux, except as reported above; the "need no edit" list; all C# samples compile and give the stated result.
- Public API difference between the two packages matches the guide's tables.
- Every connection-string option survives parse, render and parse again; quoting; unknown keys; LiteDB 4 leftovers such as `cache size=5000`; invalid values fail with a clear message.
- `ReleaseIdle` and `ReleaseAllIdle`: relative paths, symbolic links, active connections stay open, file handles really close, limit of 8 databases, expiry after 1 s, `shared linger=0`.
- `Checkpoint Syncs` refusals and `$database` values.
- 5.0.21 files, clean, encrypted and with a log left by a killed process: read-only opens change no byte; writable opens convert; 5.0.21 then refuses; restore of the backup returns to 5.0.21; a backup beside a newer log gives the documented 103.
- Cross-process Direct/Shared combinations; second `LiteDatabase` in one thread, nested reads and writes in a loop, 8 threads that open per request: v6 is correct in all of them, 5.0.21 failed or lost writes in several.
- Read-only files in Shared mode on the netstandard2.0 build, and the documented files left beside the database.
- All relative links and anchors in `docs/`, `README.md` and `AGENTS.md`.

Two harness lines say `HANG>20s` ("update same col in foreach"): that is my 20 s limit on 2000 separately synced commits on a loaded disk, not a hang; with `durable commits=false` they finish in about 1 s.

Could not check: Windows (sharing violations, retry and exit behaviour), macOS (finding 1 there is traced), .NET Framework and binding redirects, network storage and FAT/exFAT claims, the Moq rows, power-loss claims, the published benchmark numbers (no benchmarks allowed). #3210 was read for its documentation only, not run.
