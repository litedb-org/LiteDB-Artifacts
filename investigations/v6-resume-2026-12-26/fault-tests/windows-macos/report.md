# Fault tests of v6 on Windows and macOS, 2026-12-25

Tested: the branch of PR #3232 at 9fb89093f, Direct mode, unencrypted, release build without test hooks.
Windows Server 2025 (.NET 10 and .NET Framework 4.8.1), macOS 15 ARM (.NET 10), Linux x64 (.NET 8 and 10) for comparison.
Runs: [Windows and macOS](https://github.com/litedb-org/LiteDB/actions/runs/51774586391), [Windows repro](https://github.com/litedb-org/LiteDB/actions/runs/51780978189).
Raw output is next to this file (`fault-lab-windows-2025/`, `fault-lab-macos-15/`, `linux/`, `windows-run2/`, `windows-run3/`). `FaultLab/` is the test program (put it in `tools/FaultLab` of a checkout, run `FaultLab run <scenario> <seconds>`), `FaultLabProbe/` the known bugs. `tmp-fault-lab.yml` runs both on hosted runners: on your own branch, set the branch name in it, choose the scenarios at the top; never merge it.

## Result
- **No acknowledged commit was lost and no wrong data was read** with durable commits, on any system.
- After each fault went away the database opened again, except in finding 1 and in the known case of a process killed during a Direct `Rebuild()`.

## New findings

### 1. High, Windows: another program reading the files can leave the database blocked after `Rebuild()`
- **What happens:** a program holds the replacement (`-temp`) and the original (`-backup`) open for a moment, without allowing deletion. `Rebuild()` fails, its undo fails too, there is no live `.db` file any more, and every open is refused with error 139 until somebody moves files by hand.
- **Data:** nothing is lost. After following the error message by hand, all documents were there.
- **How often:** 15 of 16 tries when both files were held (scenario `rebuildhold`; in the 16th only one of them was caught). With a simulated scanner that opens every new file for up to 40 ms (scenario `scanner`), it happened 4 times in about 450 rebuilds. Real scanners were not tested; many allow deletion, and then all 473 rebuilds worked.
- **Cause (code):** `RebuildService.InstallLocked` waits up to 5 s for a locked file only when it moves the original away. The other moves, including every undo step, are tried once.
- **Not only v6:** `dev` has the same single-try moves. By reading, not run there.
- **Same cause, milder:** if only one file is held (`-temp`, `-rebuild` or `-log`), the original stays live, but `Rebuild()` fails and the connection is unusable until reopened (that part is #1958). With `-log` held it fails at once, without waiting. With `-temp` held, a full copy of the database stays behind.
- **Linux and macOS:** not affected, open files can be renamed there.

### 2. Medium, Windows: a program that has the log file memory-mapped stops the engine at a checkpoint
- `Checkpoint()` throws `IOException` 0x800704C8, later calls fail, and reopening fails for as long as the mapping exists. Afterwards everything is there.
- The final step, shortening the log to zero, is refused by Windows. The data file is already complete by then, so stopping looks avoidable (my reading of the code).
- Repro: scenario `mapped`, case `log/open`.

### 3. Low to medium, .NET Framework only: opening after `Thread.Interrupt` can throw `NullReferenceException`
- 9 times in three runs of about 90 opens each ([run](https://github.com/litedb-org/LiteDB/actions/runs/51784225182), `windows-run3/`), 3 per process. The next tries opened normally and no data was affected.
- **Where:** `LiteEngine.Close` (`LiteEngine.cs:384`), called from the `catch` in `LiteEngine.Open` (line 273). There `_state` is still null.
- **Cause (by reading):** in the .NET Standard 2.0 build, `SpanAssemblies.Load()` runs before `_state` is assigned. When it fails, the cleanup itself fails and hides the original error. An interrupted assembly load is one way; a missing or wrong `System.Memory` or `System.Buffers` would probably show the same useless error, which I did not test.
- Repro: scenario `interrupt`.

### 4. Low: a path that is too long for the log file is noticed only at the first write
- The open succeeds, the first write fails and the engine stops. .NET Framework: whole path of 256 to 259 characters. Linux and macOS: file name of 252 to 255 characters. .NET 10 on Windows refuses such names (250 or more) at open.
- `Rebuild()` fails earlier still, from 254 (path, .NET Framework) or 246 to 247 (file name) characters.
- Repro: scenario `longpath`.

## Different from Linux, but not a bug
- **macOS, APFS:** on a completely full disk a crashed database sometimes cannot be opened (6 of 45 tries: "No space left on device"). It opens, complete, once space is free.
- **Windows:** while another program holds a byte lock on the files, checkpoint, open and `Rebuild()` fail. Data was complete afterwards.

## Known bugs
All known bugs that reproduced on Linux reproduce on Windows and macOS with the same results: #2981, #3195, #3198, #3193, #3190, #3191, #2803, #3047, #2785, #2953, #2854, #2826, #2823, #2450, #2549, #3043. #1958 showed up with a full disk and with held files.
A kill during a Direct `Rebuild()` can leave the database blocked until files are moved by hand. This is documented behaviour. It happened in 2 of 38 such kills on macOS, 1 of 8 on Linux and 0 of 13 on Windows.

## What was covered

| Fault | Windows | macOS |
|---|---|---|
| Process killed while writing, in a checkpoint or in a rebuild | about 530 kills; NTFS, compressed NTFS, exFAT, FAT32 | about 370 kills; APFS, HFS+, exFAT, FAT32 |
| Disk full while writing | 139 rounds; NTFS, exFAT | 185 rounds; APFS, HFS+, exFAT |
| Disk full in rebuild, index, sort, drop, checkpoint, open, create | 84 cases | 42 cases |
| Disk removed under a running writer | 68 times with durable commits | 61 times with durable commits |
| Copies of the disk image while writing | not possible | 39 images with durable commits |
| Files held, byte-locked, memory-mapped | yes | held and mapped; .NET has no byte locks there |
| Other spellings of the path, links, read-only files and folders | yes | yes |

## Limits
- No real power cut. The disk removal test is weak evidence for one: without durable commits, where losses are allowed, it showed a loss only once.
- Disk removal on HFS+ gave no result because the macOS disk tool failed.
- Not run: Intel Macs, .NET 8 on Windows and macOS, ReFS, real virus scanners.
- Shared mode, encryption and upgrades were tested separately.

## Status on PR #3232 at 9b233a86e
[Windows run on .NET Framework 4.8.1](https://github.com/litedb-org/LiteDB/actions/runs/51791354049), output in `windows-run4/`; Linux run locally on .NET 10.
- Finding 3: fixed. 136 opens under interrupts, no `NullReferenceException`; the 3 failed opens show the real error (`FileLoadException` for System.Buffers).
- Finding 4: fixed on Linux (names of 252 and 255 characters are refused at open). **Not fixed on .NET Framework:** whole paths of 256, 258 and 259 characters still open and fail at the first write, `DirectoryNotFoundException`. macOS not rerun.
- Finding 2: unchanged, documented as a known limit in #3232.
- Finding 1: with the work on #1958, not rerun.
