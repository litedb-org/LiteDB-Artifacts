# Focus B review: concurrency and lifetime

Head under review: 39a63f931 (PR #3174); top stack bce0a5431 plus #3210 67b60845d.

## Summary
No concrete Focus-B defect found at the top of the stack.

## Findings

None.

## Already gone at the top

None recorded. The final stack includes the late-release timeout fix, cap-eviction retry behavior, idle-close inspection fence, and process-exit ticker shutdown that I checked.

## Review trace

- `SharedConnectionLease`: first release atomically claims the lease, classifies in-flight calls, parks only a clean idle connection, and late releases wait for the first outcome or return without disposing after the bound.
- `SharedEngine.Parking` and `SharedMemoryReaderTable.Parking`: parking is gated by `_useLock` and the participant gate; adoption transfers the idle reference and facade under the same gate; mismatched settings/files release the idle participant before cold attach.
- `SharedIdleTicker`: the process-wide timer is one-shot and rearmed under `L`; tick evaluation never holds `L` while taking a participant gate; cap eviction removes an entry only after a completed transition; drains are counted until `CloseResources` finishes.
- `SharedMemoryReaderTable.Linger`: idle intervals have unique IDs and stamps; inspection prevents a concurrent close from releasing mapped resources; exclusive sequence changes and content changes cause a drain; the drain always reaches `CloseResources`.
- `SharedParticipantRegistry`: attach/adopt serialization is per canonical identity; process-exit and load-context shutdown refuse new idle entries, release registered idle participants, and dispose the ticker/worker.
- `SharedExclusiveRequest`: non-participant exclusive opens map a Ready authority under bootstrap+DMS, increment the request sequence, retry boundedly, and only treat native admission success as acquisition.

## Interleavings walked

- Last connection dispose racing a same-file open: the opener serializes on the per-identity registry gate; if the table is idle it takes an inspection count, and `CloseResources` waits for that count before releasing the map/admission. If the close already won, `TryRetain` waits for `_closing` and then retries cold after the table retires.
- Idle expiry racing adoption: both `TryAdoptParked` and `BeginIdleClose` take the participant gate. Adoption clears the idle marker/ticker entry and reattaches the surrendered facade atomically; expiry changes the interval to closing and queues a drain. The copied ticker entry includes `_idleInterval`, so an old tick cannot close a new idle interval.
- Drain I/O failure: `Drain` converts validation failures to `Foreign`; `CloseResources` is in a `finally` that disposes the authority/admission, invokes the registry retirement callback, clears `_closing`, decrements ticker drain accounting, and pulses waiters. Final-close I/O failures are captured for diagnostics and leave the WAL authoritative.
- Query reader or transaction open during dispose: `ParkableLocked` rejects retained reads, generations, transactions, handles, snapshots, local readers, uncertain storage, and admitted calls. The ordinary dispose path requests/awaits the pin, waits admitted calls, and closes resources only after those edges are gone; a late lease release cannot dispose a connection after its first release timed out.
- Exclusive process while a connection lingers: the requester first attempts native admission, then maps a Ready authority under bootstrap plus shared DMS, increments `ExclusiveSequence`, and retries. The idle peer observes the sequence at the next ticker tick, leaves idle, and drains; if the peer is active (`IdleUntil == 0`) the refusal is immediate. The requester retries the native operation rather than inferring success from mapped state.
- Slow/suspended lingering process: the exclusive request has a five-second deadline and an overdue marker check; a peer whose idle/drain marker is stale produces a bounded refusal. A same-process Direct/legacy open waits at most `IdleCloseWait` for an already-running idle close before taking admission.
- Many short-lived files: `SharedIdleTicker` enforces eight idle entries plus at most one counted drain; the oldest entry is evicted through `EvictForCap` and queued on a worker. A failed/interrupted eviction remains registered for a later tick.
- Process exit or collectible load-context unload during a drain: shutdown first refuses new idle registration, scans registered tables, waits for worker lanes within `ExitWait`, and unconditionally disposes the timer/set in `Shutdown`; the ticker's unload detector handles the late-subscription race.
- Concurrent `ReleaseIdle`/`ReleaseAllIdle`: the participant gate makes only one caller transition idle to closing; other callers wait for or observe the completed transition. `ReleaseIdleForOpen` can disable the close wait when a process-wide admission gate is held, and the resulting drain skips the post-detach sweep.
- Open/dispose while a drain needs a lock: lock order is participant gate → ticker set lock only at transition points; ticker evaluation copies the set before taking participant gates; final close releases the participant authority before native admission and never holds the ticker set lock while doing storage I/O.

No test files were added to `B-sol-tests/`.

## What I read and checked

Read `REVIEWER.md`, `AGENT-RULES-sol.md`, the full PR stat/name set, the top-of-stack Shared lifetime/concurrency sources under `LiteDB/Client/Shared`, the related `LiteDatabase` disposal path, and `docs/shared-one-file-linger.md` / `docs/v6-decisions.md`. I inspected the relevant linger, ticker, parking, registry, exclusive-request, mutex-pin, and disposal code at `bce0a5431` (the stated top-of-stack commit).

I created a detached worktree at the top commit and ran the focused command below with the corrected `flock -o` form. It passed after waiting for the shared build lock: 7 passed, 0 failed, 0 skipped, net8.0, 23 seconds.

```text
flock -o /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true --settings tests.runsettings --filter 'FullyQualifiedName~SharedLingerTickerRaces_Tests|FullyQualifiedName~SharedConnectionLeaseLateDispose_Tests'
```
