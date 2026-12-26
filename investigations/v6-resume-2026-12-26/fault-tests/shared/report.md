# Fault test of v6 Shared mode, 2026-12-25

Build: head 9fb89093f of PR 3232, Release (no test hooks), .NET 10, Linux x64, real child processes, real ext4 on a loop device.
"One-file" is the default Shared mode, "lease-file" is `Shared One File=false`.

## Result
No acknowledged data was lost, no snapshot was torn or stale, and no process hung, in about 270 rounds. Two new problems kill the process; neither damages data.

## Findings

### 1. HIGH: a second open on a full disk kills the process (one-file mode)
- **What happens:** `t.db-shm` does not exist yet and the disk has less than 1 MB free. The first open fails with `IOException: Shared allocation failed (native error 28)`. Every later open, in the same or another process, ends in SIGBUS. No `catch` can stop that. It lasts until space is freed; data is intact and the database then opens.
- **Regression:** 5.0.21 opens and reads the same file on the same full disk. Lease-file mode does too.
- **Who meets it:** the first v6 open of a 5.x file, or of a copied or restored database, on a full disk, with any retry or service restart.
- **Not affected:** a database whose `-shm` was already allocated by an earlier v6 open (tested, it opens, reads and writes).
- **Cause (seen in strace):** `SharedMemoryAuthority.Open` calls `SetLength` before `Allocate`. When `Allocate` fails, a sparse 1 MB file stays behind. The next first opener maps it and calls `oldMap.Zero(...)` before it allocates; the write into the hole is the SIGBUS.
- **Fix idea (not tried):** leave no sparse file after a failed allocation, and never write through a map before the blocks are allocated. Better still, let a full disk fall back to something that can read. The message should say that the disk is full.
- **Repro:** `full-disk-sigbus.sh <harness binary> [<5.0.21 binary>]`, 100% of runs.

### 2. MEDIUM: running out of file handles once breaks larger reads for good, and can kill the process
- **What happens:** the process is out of file handles when it makes its first read of more than 100 values. That read fails, and so does every later one, also after handles are free again and the database is reopened: `TypeInitializationException: SharedReaderCleanup`. Small reads and writes go on working. In 13 of 24 runs the process then died from an unhandled exception on a timer thread.
- **Cause (from the stack):** the static field `SharedReaderCleanup.Reaper` creates a `Timer`. If .NET cannot start its timer thread, the static initializer fails for the life of the process. The timer is registered anyway, and when it fires, `TimerDrain` hits the broken type and throws.
- **Limits:** seen in lease-file mode only. In one-file mode my runs did not hit it. It needs the first timer of the process, so an application that already uses timers is probably safe.
- **Repro:** `harness/file-handles-crash.py`.

### 3. LOW: a connection that only reads ignores the TIMEOUT pragma (lease-file mode)
`TIMEOUT` is 3 s in the file. Next to an open transaction, a connection that has only read so far waits 60 s, not 3 s. One-file mode waits 3 s. Repro: `harness/s7.py`.

### 4. LOW: the limit of 256 processes is not documented for users
In one-file mode process 257 is refused with "Shared process capacity exhausted before storage execution". I found no mention in the migration guide or release notes. Lease-file mode took all 264 processes I started. Slots of killed processes are reused. Repro: `harness/s4.py`.

### Known already
- **#2821 also happens in both Shared modes:** with a full disk, a commit is stored and still reported as failed, because the automatic checkpoint after it fails.

### Works as documented, but worth knowing
- A process that is paused while it holds a transaction, or only while it waits for the writer, stops all other writers until their `TIMEOUT`. Cold reads wait too.

## What ran
| Fault | How |
|---|---|
| Killed processes | SIGKILL at random times, and at the Nth write, sync, truncate, delete, open or lock call (strace) |
| Paused processes | SIGSTOP up to 1.2 s, some killed while paused |
| Power loss | ext4 shutdown without journal flush, remount, then check |
| Failing disk calls | EIO and ENOSPC, once or repeated, also followed by power loss |
| Full disk | real ENOSPC, space freed later; open connections had to go on by themselves |
| Creation and rebuild | several processes creating one file, rebuild, both with kills and power loss |
| Separate mutex areas | a private TMPDIR and home per process |
| Many processes | 264 at once; 400 started and killed beside two that stayed |

Checks: every transaction appends to a gap-free journal, so a lost, doubled or half commit shows. Readers compare each result with what was acknowledged before they started. After each round the file is opened Shared, again Shared, and Direct on a copy, compared with the ledgers and the replayed journal, then checked page by page with the verifier of LiteDB.Fuzz.
Control: with `durable commits=false`, power loss lost an acknowledged insert and the harness reported it (1 of 6 rounds).

## Not covered
Windows, macOS, .NET Framework, ARM, encrypted files, other file systems than ext4, a real power cut. Rounds were short (3 to 12 s), so rare races can remain.
