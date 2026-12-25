# PR 3146, focus A (data safety), A-opus

Base `77713876f`, head `d1492819f`, top `bce0a5431`. Two findings: one high, one medium. I found no way to lose or damage committed data.

## 1. Windows: a second account in the same session cannot open the database, because the wake event has no access list
Severity: high. `LiteDB/Client/Shared/SharedWakeSignal.cs:26` at head and at the top (same lines).

`new EventWaitHandle(false, AutoReset, "LiteDB.Shared.Wake.<authority>")` creates the event with the default access list of the first process: its own account (for an elevated process: Administrators), SYSTEM, and read/execute for its logon session. .NET opens an existing event with `EVENT_MODIFY_STATE` (`EventWaitHandle.Windows.cs`, `AccessRights`, `CreateEventEx`). For another account Windows answers ERROR_ACCESS_DENIED, and .NET throws `UnauthorizedAccessException`.
`SharedMutexFactory` creates every mutex with `D:(A;;GA;;;WD)` (access for everyone) for exactly this case, and `docs/shared-mode-safety.md` says "Windows keeps its machine-wide `Global\` mutex with a world-accessible ACL".

Steps (default settings, Windows x64, .NET 8+):
1. Service A runs as LocalService and opens the database with `Connection=Shared`. All services and IIS app pools run in session 0, so they share one event namespace.
2. Service B runs as another service account, has full rights on the files, and opens the same database.
3. B attaches: `SharedMemoryAuthority.Open` -> `CreateMap` -> `SharedMemoryMap` constructor -> `SharedWakeSignal.Open(authority)`. The authority id is the same, so the event name is the same.
The same happens when an elevated process opens first and a normal process of the same user opens second.

Wrong result: B's open throws `UnauthorizedAccessException` for as long as A has the database open. Nothing falls back: `CanFallBackToLegacyReadOnly` covers only read-only opens. 5.0.21 and the lease-file protocol support this, because they only need the mutex. So the default change of this PR breaks such an installation on upgrade.
Expected: B opens. The event is only a hint; `WriterWake` in the map is what counts.

Evidence: code trace, plus the .NET 8.0.0 source of `CreateEventCore`. `SharedPlatformWake_Tests` opens its peer handles under one account, so no test covers this.
Confidence: traced. I have no Windows machine here.
Fix: create the event with the same security descriptor as the mutex. If it still cannot be opened, run without the signal, as the holder's timed wait (20 ms) already covers a lost wake.
Side effect of the same line: the name has no `Global\` prefix, so processes in different sessions (a service and a desktop app) get two events and never wake each other. They only see the 20 ms timed wait.

## 2. Two containers that open while a third closes block each other for 60 seconds; then one open fails
Severity: medium. `LiteDB/Client/Shared/SharedMemoryAuthority.cs:124-133` and `WaitSole` at `:244` at head; `:140-149` and `:260` at the top.
Unix only, with processes that do not share the named-mutex store (containers with a private /tmp, two accounts on .NET 8.0.32+). `docs/shared-mode-safety.md` "Cross-process exclusion on Unix" lists this deployment as supported.

Steps:
1. X (container 1) is in its final close. It holds DMS exclusive and has set Control to 0.
2. Y (container 2) and Z (container 3) open. `TryExclusiveDms` fails for both, so both poll in `ShareDms`. Each holds its own `.Bootstrap` mutex, because the mutex has no lock-file half (the main mutex has one).
3. X releases DMS. Y and Z both get DMS shared, both see a map that is not Ready, and both call `WaitSole`.
4. `WaitSole` keeps the shared lock while it retries the exclusive lock. So each one waits for the other.

Wrong result: both opens hang for the whole 60 s budget. Then one throws `IOException: Live Shared authority is not Ready ... Look for a LiteDB process that is hung or stopped`, and the other opens after 60 s. No process is hung or stopped.
Expected: one opener becomes the first participant, and the other attaches at once. This is what happens when both share the mutex store.
The comments that state the guard are wrong for this deployment: "Bootstrap is ours, so nobody new attaches while the holder leaves" (WaitSole) and "no opener can find a retired map behind our DMS" (SharedMemoryFinalClose).

Evidence: three real processes under `bwrap --tmpfs /tmp`, with the database directory shared. Test hooks only stretch the race: X pauses 1.5 s after it retires the map, Y pauses 100 ms at "not-ready-wait".
```
head, private /tmp   16:57:09.092 X closed
                     16:57:09.094 Y not-ready-wait
                     16:57:09.094 Z not-ready-wait
                     16:58:07.639 Y FAILED after 60.0s IOException: Live Shared authority is not Ready: ...
                     16:58:07.760 Z opened after 60.1s
head, one /tmp       Y opened after 1.6s, Z opened after 1.6s
top, private /tmp    Y FAILED after 60.1s (same message), Z opened after 60.2s
```
Without the hooks I did not hit it in 1,662 open/close cycles of 6 processes in 60 s, so the window is narrow. No data was lost.
Confidence: reproduced with hooks, at head and at the top.
Fix: in `WaitSole`, release the shared DMS lock between tries and start again from `TryExclusiveDms`/`ShareDms`, with some jitter. Or give the bootstrap mutex a lock-file half, as `SharedMainMutex` has.

## Already gone at the top
- Final close at head opens the database by path without checking the file identity (SharedMemoryFinalClose.Run), so a file that was replaced while the connection was open can get the wrong checkpoint. The top checks the identity first.

## Checked by running
Kill test at head (Release, .NET 10.0.11, Linux x64): 3 processes with inserts, 60 KB documents, explicit transactions, checkpoints, partial reads and rebuilds, each killed with SIGKILL after 0.4 to 2.5 s and started again, for 45 s.
- One mutex store: 78 kills, 932 acknowledged documents, 0 lost, no exception.
- Separate mutex stores (private /tmp): 75 kills, 741 acknowledged documents, 0 lost. Two rebuilds were refused because another process had the database open, as documented.
In both runs the count through the secondary index equals the count of documents.
This does not simulate power loss.

## Read
- At head: the full engine diff (disk, WAL index, checkpoint, drain, rebuild, index migration, upgrade, settings), the one-file authority, map, range locks, writer, reader table, truncation, final close, maintenance, offline upgrade, native admission, platform allocation, wake signal, transactions and ownership; the docs changed by this PR.
- At the top: `docs/v6-decisions.md`, the same Shared files, the mutex and lock-file code, tenure, requests, log sweep, rebuild recovery, disk service.
- Tests read for what they prove: truncate crash, conversion power loss, not-ready process, both mutex-store tests. The first two check what they claim.

## Not read
- Most other test files of the PR, the CI workflows, the qualification scripts (except the cross-process and reader-death ones), the safety JSON files, the measurement tools.
- `SharedDiagnostics*` and `SharedWalReport`, except where they are called.

## Could not check
- Windows, macOS, ARM64 and 32-bit: read only, nothing run. Finding 1 needs a run with two Windows accounts.
- macOS wake semaphore: `sem_open` uses mode 0666, which the umask reduces. A second account may be refused there in the same way as in finding 1. Not traced to the end.
- Real power loss.
