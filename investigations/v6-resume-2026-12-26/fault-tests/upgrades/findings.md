# Fault tests of upgrades to v6, 2026-12-25

Tested: PR #3232 at 9fb89093f, Linux x64, .NET 8, Direct mode. v4 files were written by the released 4.1.4 package, 5.x files by
5.0.6, 5.0.9, 5.0.12, 5.0.17 and 5.0.21. The v4 cases were repeated on PR #3233 at ab60010c7 (based on dev), and most also on 5.0.21.
Not run: Shared mode, Windows, macOS, .NET Framework, v3 files, and 5.0.0 to 5.0.5 (their files are already on the known list in `pending-activation.json`).

## Result
- **5.x to v6: no loss found.** Every document, index and stored file arrived in every run, and every interrupted upgrade could be repeated.
- **v4 to v6: the install step is sound, reading the old file is not.** Whenever an upgrade failed, the v4 file was byte for byte unchanged, or intact under its backup name.

## Findings

| | Severity | Finding | State |
|---|---|---|---|
| U1 | High | Timestamps change by one hour, without an error | open, no PR |
| U2 | High | A v4 file with an unfinished commit upgrades to half of that commit, without an error | fixed by #3233 |
| U3 | High | A v4 file over 4 GB cannot be upgraded | fixed by #3233 |
| U4 | Medium | An index on a v4 field with a dash becomes a different index; if unique, it blocks the upgrade | open |
| U5 | Medium | Valid v4 collection names and index names block the upgrade | open, partly in #3233 |
| U6 | Low to medium | A killed upgrade leaves full copies behind, one more per attempt | open |
| U7 | Low | The disk filling up at one exact write leaves the database locked although nothing was moved | open, pinned by a test |
| U8 | Low | #3233 reports errors for a healthy v4 file | open, in #3233 |

### U1: timestamps change by one hour
- **What happens:** on a machine whose time zone has summer time, dates in the first pass of the repeated autumn hour are stored one hour later. In Vienna, 2020-10-25 00:30Z becomes 01:30Z. No error, no report.
- **Where:** the v4 upgrade, and also `Rebuild()` of 5.x files and of files created by v6. AutoRebuild uses the same reader; I did not run it. The ordinary in-place 5.x upgrade is not affected. 5.0.21 has the same fault. A run in UTC changes nothing.
- **Also:** a unique index or `_id` on dates can then see two different values as equal, and the upgrade is refused (`v4-iddates.db`). Dates in the last hour of year 9999 are changed as well.
- **Cause (from the code):** both file readers convert dates to local time, and writing converts them back. The repeated hour has no unique way back. `FileReaderV7.cs`: `BsonSerializer.Deserialize(data)`; `FileReaderV8.Documents.cs`: `new BufferReader(docBytes, false)`.
- **Repro:** open `files/v4-dates.db` with `upgrade=true` and `TZ=Europe/Vienna`, then read it with `TZ=UTC`. For Rebuild: `tools/rb`.

### U2: an unfinished v4 commit
- **What happens:** v4 overwrites pages in place and keeps the originals at the end of the file until the commit is done. I killed 4.1.4 at each of its 83 writes. In 21 cases v4 rolls the commit back when it opens the file. PR #3232 ignores the saved pages in all 21, for plain and encrypted files, and keeps a mix: for example 126 documents, 60 old and 66 from the unfinished commit, where v4 gives 120.
- **State:** #3233 gives v4's result in all 21 cases, plain and encrypted. Its own test only modeled this state; these runs confirm it with a killed process.
- **Repro:** `files/v4-interrupted-commit.db`; the expected documents are beside it.

### U3: v4 files over 4 GB
- **What happens:** 4,294,557,696 bytes upgrades fully. 4,295,090,176 bytes fails with a false "duplicate key" (error 110). Larger files failed with 110 or 999. The source stays intact. The page position overflows 32 bits.
- **State:** #3233 upgrades a 4,315,938,816 byte file completely (4,720 large and 5,620 small documents checked).

### U4: indexes on fields with a dash
- **What happens:** v4 stores the index on `first-name` as `$.first-name`. v6 reads that as `$.first` minus `$.name`. All documents arrive, but the index holds null for all of them. If the index is unique, the upgrade fails with "duplicate value is 'null'" (`v4-uniq-dash.db`). Same on #3233.
- **Watch out:** #2823 will let upgrades continue past duplicates. With this fault, or with U1, that would reject good documents as duplicates. Fix U4 and U1 first, or together with it.

### U5: names that v5 and v6 refuse
Each of these is valid in 4.1.4 and stops the whole upgrade, also in 5.0.21. The only way out is to rename or drop them with LiteDB 4 first; the migration guide does not mention it.
- Collection names with a dash or a leading digit: `my-data`, `2019`. #3233 leaves this out on purpose.
- Two indexes whose names become equal: `Address.City` and `AddressCity`, `first_name` and `firstname`, or the same first 32 letters.
- An index that contains MaxValue or MinValue.
- Only #3232: index names that start with a digit or have no Latin letters, a unique index on `$.mail[*]`, and v4 expressions with `&&` or `ALL(...)`. #3233 drops these indexes and reports them.

### U6: copies left by a killed upgrade
`x-temp.db` and `x-temp-log.db` stay after a crash. The next attempt makes `x-temp-1.db`, and so on. A later successful upgrade does not remove them. A service that is killed and restarted during a long upgrade can fill its disk this way.

### U7: disk full while the guard file is written
The upgrade writes `x-rebuild.db` just before it swaps the files. If the disk is full at exactly that write, or its sync fails, the guard stays and every later open is refused with error 139, although no file was moved. `Marker_flush_failure_leaves_the_original_pair_untouched_and_access_blocked` pins this as intended. On a real full disk (1 MB tmpfs) the upgrade failed earlier, cleaned up, and worked after space was freed.

A crash between the guard and the end of the swap also ends in error 139. That is by design. I followed the instructions in the message for one such state, and the upgrade then completed.

### U8: false reports in #3233
After a refused duplicate `_id`, a 4.1.4 file keeps an unused index entry. #3233 then writes two `_rebuild_errors` entries for a file where nothing is lost. Its description says that intact v4 files upgrade without any report. Repro: `files/v4-id-accent.db` (four entries, all 11 documents arrive).

### Seen again, already covered
Duplicate keys that differ in case (#2823), v4 documents nested over 256 levels (#2981), and indexes on `FIRST(...)` (#3191).

## What was run
Each stopping point is one write, sync, resize, rename or delete made by the upgrading process. After each one the file was opened again and every document, stored file and index was compared with what the old version had read.

| Test | Runs | Outcome |
|---|---|---|
| Clean 5.x upgrade, with and without an unfinished log, plain and encrypted, 5 versions | 20 files | all correct |
| 5.x upgrade stopped by crash, torn write, full disk or I/O error at every point (5.0.21, plain) | 648 | all correct after reopening |
| Same, encrypted 5.0.21 with a log (crash), 5.0.6 with a log (torn write) | 183 | all correct |
| Second crash while recovering from the first | 179 pairs (5.x), 8 (v4) | all correct |
| Simulated power loss: unsynced writes lost, partly lost or torn | 299 states (5.x) | all correct |
| 5.0.9 or 5.0.21 itself killed while working, then opened with v6 | 284 | same content as the old version recovers |
| v4 upgrade stopped by crash, torn write, full disk or I/O error | 436 | correct, or error 139 with the original intact |
| Simulated power loss during a v4 upgrade | 187 states | correct, or error 139 with the original intact |
| v4 features and unusual names or values | 81 files | see U1, U4, U5 |

Limits: power loss is simulated from a recorded trace. Stopping points were sampled in the v4 runs and in part of the 5.x runs. Index checks sample every seventh document. Databases were small except for U3.

`tools/` has the programs. They expect to sit in `/tmp/w/t`, with the LiteDB packages in `/tmp/w/pk`. `shim.c` stops a process at write number N, `crash.py` runs the stopping points, `dbl.py` the double crashes, `power.py` the power loss, `v4crash.py` and `v5crash.py` kill the old version.
