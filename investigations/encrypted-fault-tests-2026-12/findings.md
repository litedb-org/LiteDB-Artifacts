# Fault tests of encrypted files on v6, 2026-12-25

Tested: PR 3232 at 9fb89093f (its head 0fcac9cf only adds documentation; repros rerun there), Release, Linux x64, .NET 10, Direct mode. Compared with unencrypted files and with 5.0.21.
"Reproduced" means it was run. This is the report as written before any fix; the state after the fixes is in README.md.

Run the repros: build `LiteDB.csproj` for net10.0, then
`dotnet run --project repro -p:LiteDBDll=<path to LiteDB.dll> -- E1` (leave out `E1` to run all; it covers E1 to E8, and `ECB` for the known #2777). The same program runs against 5.0.21.

## Result
No acknowledged transaction was lost in any crash, power loss, full disk or I/O error I produced on intact files.
The one data loss found (E1) needs a data file that was cut short by something else.
No password-protected database wrote readable content to its own data file, log, sort file or shared-memory file.
Readable copies come only from adding or removing a password (E3, E9).

## Problems

### E1. Medium, data loss: a cut-off data file makes v6 delete a log full of committed data
- **Reproduced.** 100 committed documents are in the log. The encrypted data file is cut to 64, 5,000 or 8,192 bytes, as after an interrupted copy or file system damage. v6 opens without an error, shows 0 documents, and the log is gone. It is not kept anywhere.
- **5.0.21** opens the same files and returns all 100 documents, so this is a regression. An unencrypted v6 file cut the same way is refused and both files stay unchanged.
- **Cause (from the code):** `FileStreamFactory.GetLength` reports 0 for an encrypted file that ends inside or right after its first page. `DiskService` then creates a new database without looking at the log, and recovery discards the log because its salt does not match.
- **Related:** #2785 (its fix thread handles logs that do not match). A completely empty data file has the same effect with and without a password, so the fix should cover new, empty and first-page-only data files.
- **Must keep working:** an interrupted creation (first page only, log absent or without commits) still opens.

### E2. Medium: `Rebuild` with a password on a stream database does nothing and reports success
- **Reproduced**, same in 5.0.21. `Rebuild(new RebuildOptions { Password = "new" })` returns 0 and the stream stays readable. The caller believes the data is encrypted. `RemovePassword` is ignored the same way.
- **Cause:** `Engine/Rebuild.cs` returns 0 without a filename. #2549 calls that intended for a plain rebuild; ignoring a password change is a different matter. Suggestion: throw when the options ask for a password or collation change.

### E3. Medium, needs a decision: setting a password leaves a readable copy of the database
- **Reproduced.** After `Rebuild` with a first password, `data-backup.db` still holds everything unencrypted. After changing a password, the backup still opens with the old one.
- The backup is intended, but neither the API comments nor the docs warn about it. At least document it; deleting the backup is the open question of #2450.

### E4. Low: a leftover sort file with another password blocks large sorts
- **Reproduced**, but I placed the leftover file by hand. `data-tmp.db` survives a crash during a large sort. If the database beside it then has another password (for example a restored backup), every sort that needs the file fails with "Invalid password" (217) until the database is closed cleanly once. An unencrypted or zeroed leftover gives "File is not encrypted" (216). Other reads and writes work.
- **Cause:** `SortDisk` opens an existing scratch file and checks its password instead of starting it over.

### E5. Low: a leftover rebuild log makes the next password change fail once
- **Reproduced**, leftover placed by hand. If `data-temp-log.db` is left without `data-temp.db` (a kill between the two deletes, or a user who removes only the visible file), a rebuild to another password fails with "Invalid password". The database is untouched, the failed attempt removes the leftover, and the second try works. 5.0.21 fails every time.
- **Cause:** `RebuildService` looks for a free name for the temporary data file but not for its log.

### E6. Low: damage in the first page of the log is reported as a wrong password
- **Reproduced**, same in 5.0.21. One changed byte among the 49 bytes that hold the marker, salt and password check of the log blocks the whole database with 217 or 216, although the data file is fine and the password is right. Nothing is changed on disk. The message should name the log file.
- The same 49 bytes in the data file exist only once. If one of them is damaged the database cannot be opened by any means, also not by a rebuild. That is a property of the 5.x format.

### E7. Low: a refused creation leaves an encrypted stub
- **Reproduced**, same in 5.0.21. `InitialSize` together with a password is refused (210), but an 8 KB `data.db` stays behind. Creating the database again without a password then fails with 217.

### E8. Low: an interrupted creation can leave a file that never opens
- **Seen in the power-loss model.** If power fails during the very first creation and only a later part of the first page reaches the disk, every open fails with 216 or 103 until someone deletes the file. No data exists at that point. Unencrypted files have the same problem.

### E9. Low: a killed "remove password" leaves a readable copy
- **Reproduced.** If the process dies while the password is being removed, the readable `data-temp.db` stays beside the still encrypted database. Later opens neither remove nor mention it.

### E10. Low: a finished password removal can be undone by a power loss right after it
- **Seen in the power-loss model.** `Rebuild` returns before the renames are synced. Until the next commit, a power loss can bring back the old file with the old password. No document is lost. Direct mode only: one-file Shared syncs the directory.

### E11. Low, documented behaviour: a disk that is full at one exact moment locks the database
- **Reproduced with an injected error.** If writing the recovery marker fails, no file has moved, but the marker stays and every open is refused (139) until someone removes it. Same without a password.

## Known, not counted
- Equal content is visible as equal encrypted blocks (AES-ECB): #2777. In my sample one block occurred 6,240 times among 11,776.
- A damaged frame in the middle of the log drops all later commits. The next writable open removes them; `$database` only shows a byte count. Same without a password.
- `AutoRebuild` does not start on a checksum error (documented). An explicit `Rebuild()` worked in all 45 encrypted cases tried and reported what it could not read.

## What was run
| Test | Amount | Lost acknowledged data |
|---|---|---|
| Process killed after every file operation: commits, checkpoints, large transactions, checkpoint beside an open reader, four kinds of rebuild | 2,651 states | 0 |
| Power loss: unsynced writes lost, reordered or torn at 512 bytes | 18,104 states | 0 |
| Second crash during recovery (6 starting points) | 1,415 kills, 2,112 power losses | 0 |
| Injected full disk, short write, I/O error, failed sync | about 450 runs | 0 |
| Really full disk (tmpfs of 40 to 760 KB) | 124 runs | 0 |
| Real `kill -9` | 75 runs | 0 |
| Random damage: bits, zeroed blocks, swapped pages | 600 data files | none read wrongly without an error |
| Wrong, missing, empty or differently cased password; read-only, upgrade, auto-rebuild | 64 Direct combinations | files unchanged, right password works after |

- States inside the installation step of a rebuild need the documented manual restore (error 139). I did that restore in each case and all data was there.
- As a control I let the power-loss model ignore syncs: the checker then reported loss or damage in 181 of 188 states, so it does detect it.
- **Not covered:** crashes in Shared mode with a password (only checked there that nothing readable is written), Windows, macOS, .NET Framework, upgrades of encrypted v4 and 5.x files, vector indexes.

`harness/` holds the fault injector (`shim.c`, loaded with LD_PRELOAD) and the crash checker (`Program.cs`, `Q.cs`). See README.md for how to run them.
