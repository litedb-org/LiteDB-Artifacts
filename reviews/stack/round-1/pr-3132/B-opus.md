# PR #3132 (v6 phase 2), focus area B (coordination and lifetime), Opus

Base `6db558e2b`, head `77713876f`, top `bce0a5431`. All runs: top, Release, net8.0 build on Linux x64,
real processes, `Connection=Shared`; the same program against NuGet 5.0.21 for comparison.
The program is kept in `/tmp/litedb-proto/reviews/stack/round-1/pr-3132/B-opus-probe/`.

`67b60845d` (#3210) does not merge cleanly into the top, so nothing was run with it.

**Count: critical 0, high 0, medium 3, low 2.**

| # | Severity | Title | At head | At top |
| --- | --- | --- | --- | --- |
| B1 | medium | Opening a Shared database fails after 5 s while another process has a longer transaction | yes, same limit in the code | yes, reproduced |
| B2 | medium | A paused process that wrote last blocks all other processes without a time limit | no | yes, reproduced |
| B3 | medium | After one write, warm reads of the same process stay about 6-8x slower than they need to be | the condition is there; the retained owner that triggers it is not | yes, reproduced |
| B4 | low | A damaged live `-shm` header makes a read recurse until the process dies | yes, same code | yes, reproduced |
| B5 | low | Two openers in different mutex domains can block each other for 60 s and then fail | other form | yes, traced only |

---

## B1. Opening a Shared database fails after 5 s while another process has a longer transaction

**Severity:** medium
**Place at head:** `SharedMemoryReaderTable.cs:80-81` (main mutex), `SharedMemoryAuthority.cs:63-65` (bootstrap)
**Place at top:** `SharedMemoryReaderTable.cs:142-144`, `SharedMemoryAuthority.cs:28-29`, `:45`, `:119-121`

**Steps**
1. Process A opens the database in Shared mode, calls `BeginTrans`, inserts, and commits after 8 s.
2. Process B runs `new LiteDatabase("filename=...;connection=shared")` during those 8 s.

**Result:** B's constructor throws after 5092 ms:
`IOException: Protected Shared storage validation timed out.`

**Expected:** B waits, as 5.0.21 does. There the open took 58 ms and B's write finished after 6274 ms,
when A had committed.

**Evidence:** reproduced as above. By the same code any hold of the main mutex over 5 s has this effect:
a long bulk insert, a large checkpoint, a rebuild. The bootstrap wait has a separate 5 s limit
(`Shared bootstrap is busy.`): the first opener holds bootstrap during its WAL recovery, so a second
process that starts while a large WAL is recovered fails too (traced, not run).

The limit is on purpose and described in `docs/shared-one-file-ownership.md` (attach row of the fairness
table), but I found it neither in `docs/v6-decisions.md` nor in the migration guide. For an application
that only recompiles, a start that used to wait now fails, with a message that does not say that another
process is busy.

**Confidence:** reproduced (main mutex), traced (bootstrap).
**Proposed fix:** let the attach wait as long as an operation does. If 5 s must stay, throw the lock-timeout
`LiteException` with a message that names the cause, and put it in the migration guide.

---

## B2. A paused process that wrote last blocks all other processes without a time limit

**Severity:** medium
**Place at head:** not present; the retained writer tenure comes with phase 3 on top of this protocol
**Place at top:** `SharedWriterTenure.cs:59-81` (`ShouldEnd` returns false without pressure),
`SharedMutexPin.cs:418-477` (the holder thread is the only one that can release)

**Steps**
1. A and B have the database open. A writes one document and is then idle: no operation, no transaction.
2. A is paused. I used `SIGSTOP`; a debugger break or `docker pause` stops all threads in the same way.
3. B reads or writes.

**Result:** B's `Count()` did not return until A was continued, 13.8 s later in my run. I found no time limit
on that wait. If B is not yet open at step 3, its constructor fails after 5091 ms (B1).

**Expected:** an idle process holds nothing that others need. 5.0.21: `Count()` 0 ms, write 22 ms with A
stopped; an open plus write by a new process 59 ms and 238 ms.

**Evidence:** reproduced, both variants, both versions. Cause: after its last write A keeps the main mutex,
its `flock` and the WRITE lock until its own holder thread sees a request. A paused process sees none, and
all three locks stay held because it is alive.

In 5.0.21 a process also blocks others when it is paused inside an operation. New is that the last writer
does so while idle, until some other process asks, so a debugger break in one of two programs is enough.

**Confidence:** reproduced.
**Proposed fix:** end a tenure that has been idle for a short bounded time (some 100 ms) even without a request.
That keeps the gain for busy writers and limits the exposure to that window.

---

## B3. After one write, warm reads of the same process stay about 6-8x slower than they need to be

**Severity:** medium
**Place at head:** `SharedMemoryReadAdmission.cs:64`
**Place at top:** `SharedMemoryReadAdmission.cs:64`, used by `SharedEngine.CoordinatedReads.cs:144`

**Steps**
1. One process, one Shared connection, no other process. Warm up with a few `FindById(1)`.
2. Time 2000 `FindById(1)`; insert one document; time 2000 `FindById(1)` several times.

**Result**

| 2000 reads | Wall time | Slowest read |
| --- | --- | --- |
| before the write | 66-85 ms | not noted |
| after the write, every round | 158-290 ms (CPU time 28-52 ms) | up to 3-10 ms |
| after the write, line 64 switched off | 25-42 ms | about 0.5 ms |

The rounds before the write include start-up cost, so the third row is the fair comparison. The rounds after the
write did not recover while the connection stayed open. `shared linger=0` gives the same.

**Expected:** reads do not wait when no writer waits.

**Evidence:** reproduced; the cause is confirmed by the third row, which differs only in that line.
`ShouldYieldToWriter` returns true whenever `WriterOwner != 0`. At the top the process's own idle tenure keeps
`WriterOwner` set, so the 7:1 read pacer sleeps for a writer that does not exist. Reads in another process
were not slowed, because their first cold read ends the tenure.

**Confidence:** reproduced.
**Proposed fix:** drop the `WriterOwner` test and rely on the writer requests, which expire after 100 ms, or at
least ignore an owner that is this process's own idle tenure. Check writer progress under continuous reads
afterwards; I only measured the reads.

---

## B4. A damaged live `-shm` header makes a read recurse until the process dies

**Severity:** low (needs something else to overwrite the `-shm` file while it is in use)
**Place at head:** `SharedEngine.Query.cs:250-261`, same pattern at `:101-108`
**Place at top:** `SharedEngine.Query.cs:258-271`, same pattern at `:106-114`

**Steps**
1. Open Shared, `Count()` once.
2. Overwrite one byte of the header of `<db>-shm` (I used offset 64), as a restore or copy over the live
   file could.
3. `Count()` again.

**Result:** `Stack overflow.` and the process aborts (exit code 134). The trace repeats
`QuerySnapshot` -> `QueryCore` -> `QuerySnapshot`. The application cannot catch it. The same with
`readonly=true`.

**Expected:** the `IOException` "Shared mapped authority changed or is damaged." that the check throws.

**Evidence:** reproduced, both variants. `TryRegisterLease` turns that `IOException` into `null`; the caller then
retries `QueryCore`, whose condition `_owner.OwnsDirectly || _settings.SharedOneFile` is still true, so the
retry takes the same path. Running out of reader generations is not affected: it has its own exception and is
not retried. I found no way to trigger this without damage to the file.

**Confidence:** reproduced (the path through `QuerySnapshot`), traced (the second place).
**Proposed fix:** with `SharedOneFile`, let the exception from `Register` through instead of retrying, in both places.

---

## B5. Two openers in different mutex domains can block each other for 60 s and then fail

**Severity:** low
**Place at head:** `SharedMemoryAuthority.cs:77-79`; there is no wait yet
**Place at top:** `SharedMemoryAuthority.cs:133-155`, `WaitSole` at `:260-269`

**Steps** (Unix; accounts or containers whose .NET named mutexes differ, a setup that
`docs/shared-mode-safety.md` supports through the lock file)
1. C, the last participant, is closing: it holds DMS exclusively and has marked the map as retired.
2. A and B open at the same time. Both fail `TryExclusiveDms` and wait in `ShareDms`.
3. C exits. A and B both get shared DMS and both find the map not Ready.

**Result:** each calls `WaitSole`, which keeps its own shared DMS while it asks for exclusive DMS. Neither can get
it. After the 60 s limit an opener fails with `Live Shared authority is not Ready`, a message that tells the
operator to look for a hung process. If one gives up first, the other can go on.

**Expected:** one of them becomes the first opener, the other attaches.

**Evidence:** traced only. The code relies on "Bootstrap is ours, so nobody new attaches", but bootstrap is only a
named mutex. The main mutex has a `flock` beside it for exactly this case; bootstrap has none. Not run: it
needs two accounts or containers and a hit in the short close window.

**Confidence:** traced.
**Proposed fix:** take a `flock` for bootstrap as well, or release shared DMS between the attempts in `WaitSole`
and wait a random short time.

---

## Already gone at the top

- An opener that meets a participant on its way out (killed closer, forked child) failed at once with "Live
  Shared authority is not Ready"; the top waits for it. B5 is what remains of that.

## Suspected, not counted

- After a process dies while it writes, the "abandoned" result of the main mutex decides whether `EnterWrite`
  retries for a WRITE lock that is still being released (`SharedRangeLocks.cs:134-149`, top). Some paths take the
  mutex and drop that result (`SharedEngine.Readers.cs:317-328`, `SharedEngine.Transactions.cs:112`). A writer that
  follows directly could then fail once with "Shared main mutex / WRITE ownership mismatch." I could not show
  that the lock is still held at that point.

## Read and found in order

Warm read admission against the structural fence (barriers on both sides); lease scan with free slots skipped;
writer request tickets and their expiry; slot claim and liveness bytes, including slots of dead processes;
writer enter and exit; registry attach, retire and inspection; handoff between holder and owner; lock order
bootstrap, DMS, main, WRITE, also during truncation next to other processes. These were read, not tested. An idle
peer that is not paused did not block another process (run).

## Read

At the top: the coordination files in `LiteDB/Client/Shared/` (layout, envelope, map, range locks, authority, writer,
reader table with linger and parking, writer requests and tenure, read admission, snapshot cache, participant registry,
main mutex, turnstile, pin, lock file, final close, truncation, maintenance, log sweep, read pacer) and
`SharedEngine.*`; the checkpoint part of `WalIndexService`. Documents: `shared-one-file-ownership.md`,
`v6-decisions.md`, parts of `shared-one-file-prototype.md`, `migration-v6.md` and `shared-mode-safety.md`.
At the head only the places named above were compared.

## Not read

`SharedExclusiveRequest*`, `SharedIdleTicker`, `SharedIdleStamp`, `SharedWakeSignal`, `NativeAdmission*`,
`SharedPlatformAllocation`, `SharedTransactionOwnership`, the remaining `DiskService` and `TransactionMonitor` changes,
the tests of the pull request (apart from names in the documents), the tools and scripts, and #3210 beyond its list of files (it changes `SharedEngine.*`, none of the places of B1-B5).

## Could not check

Windows and macOS (only Linux x64 was run), ARM64, setups with two accounts or containers, the top together with
#3210, and behaviour under long load.
