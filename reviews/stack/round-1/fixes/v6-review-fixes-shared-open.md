# v6/review-fixes-shared-open

Base `origin/v6/fix-3208-lease-once` at `15992ab07`. #3146 findings 1 to 7, #3132 findings 2, 5, 7 (its 1, 3, 4, 6 are the same as #3146 1, 3, 2, 4; its low 11 fell out of 1).
One commit per finding, plus one for the read-only reader (#3132 5), which can be dropped alone.

"Old v6" below is a build of `15992ab07` next to this one. The published `6.0.0-prerelease.355` uses the legacy two-file protocol; next to it both orders of opening, a suspended process, a moved folder and transactions of 8 s work. "Ends" is a process that ends at any point of the changed code.

## 1 and 7 – fixed (`58ddb1af2`)
- Cause: a leftover `-shm` was compared with the path, the mutex name, the sizes and the build that wrote it, and refused on every difference, although nobody was attached. That hit a
  moved or copied folder, another mount path, another mutex name strategy, a cut rekey or bootstrap, and another build.
- Change: one rule. An opener with bootstrap and exclusive DMS is alone, so any content of this ABI major is leftover state and is reset. With somebody attached every refusal stands. Kept and refused
  also when alone: a file that no build of ABI major 2 wrote (a newer major, SQLite, text), because it may be somebody else's file or a newer protocol.
- Why a reset loses no committed data: the map only knows who is attached, which snapshots they read, where the published end of the log is, and counters that tell participants that something changed. A commit
  is in the log, with its checksum, before the map says so. The first participant always recovers the data file and the log itself and does not ask the map. What the map alone knows (readers, requests,
  tenures) belongs to attached processes, and there are none.
- Copies: a reset takes a new random authority, from which the wake name comes; the mutex name comes from the path. A copy beside the open original therefore shares neither.
- Old v6: opens the reset map (same ABI and layout). It still refuses a leftover that differs; this build then opens it once and the old one can follow. Ends: during the reset the map is not Ready; the next opener resets it again.
- Tests: `SharedOneFileLeftover_Tests` (new), `SharedOneFileBootstrap_Tests`, `SharedOneFileEnvelopeCut_Tests`, `SharedOneFileLiveDimensions_Tests`. New tests on the product code of `15992ab07`: 29 fail. After: all pass.
  Six older tests pinned a refusal of leftovers; their inputs are kept and now expect the reset (coverage ledger).

## 2 – fixed (`0d071089c`)
- Cause: two constants of 5 s, one at the bootstrap mutex, one at the way to the writer. The owner of the bootstrap mutex can be converting or recovering a large file.
- Change: `SharedOpenWait`. Both waits last as long as the TIMEOUT pragma (read from the header page, and only when a wait passes 250 ms), and end in `LOCK_TIMEOUT` with what was waited for and what to do. At bootstrap and DMS the limit counts
  from the last visible change of the data file, the log, the sort file or the rebuild file, so a conversion that goes on is waited for however long it takes. Measured: 213 MB from 5.0.21 (600,000 documents) convert in 44 s, longest
  pause between two file changes 3.6 s.
- Old v6: keeps its own 5 s and fails as before next to this build. Ends: the mutex and the byte locks go with the process; the waiting opener takes over.
- Tests: `SharedOpenWait_Tests`, changed `SharedOneFileNotReadyOpen_Tests`, `SharedWriterTenureAttachLimit_Tests`. Without the fix 9 cases fail (5 in the not-Ready and attach-limit tests, 4 cases of `Open_waits_past_its_limit…`); with it all pass.

## 3 – fixed (`1baa28656`)
- Cause: Windows `EventWaitHandle` in the session namespace with the default access list. The second account got `UnauthorizedAccessException` in the constructor. macOS: `sem_open` loses mode bits to the umask of the creator. Measured with two accounts: the usual umask 022 does no harm, before or after; a strict one (077) refuses the other account. So the suspicion was right for strict umasks only.
- Change: `Global\` event with the access list of the mutexes. If the system refuses the event or the semaphore, an event of this process takes its place. The holder then sees a request of another process at its next look (20 ms at most).
- Other named objects on Windows: all mutexes already go through `SharedMutexFactory`; the coordinator pipes are documented as one account only; files inherit the access list of the directory. Nothing else found.
- Hosted Windows, two accounts with a logon of their own (scheduled tasks, session 0): before `FAILED UnauthorizedAccessException: Access to the path 'LiteDB.Shared.Wake.…' is denied`, after both write and see each other's rows.
  A task beside a program of the desktop session works before and after; before it had no common wake, because `Local\` is per session. Two programs with one logon (`Start-Process -Credential`) never failed: they share the logon SID.
- Old v6: has the `Local\` event, so the two do not wake each other and use the 20 ms look. Ends: the system removes the event with its last handle.

## 5 (#3132 2) – fixed (`76847db98`)
- `DatabaseFileRights`, with `DatabaseFileRights_Tests`. See the commit, and "Several accounts" in `docs/shared-mode-safety.md` on `v6/review-fixes`.

## 4 and #3132 7 – fixed (`5731ea374`)
- Cause: an idle tenure had no end; only its holder thread could answer a request. Cached reads slowed down for any owner of the writer, also their own idle one.
- Change: a tenure ends after 100 ms without an operation, transaction or open result, or after the cost of opening its core if that is more. The holder thread and its 20 ms polling end with it. Reads look only at requests.
- Why 100 ms: the unmapped path has used the same limit; it is far above the pause between two commits of a busy writer, and the cost rule means an owner never spends more than about half its time on reopening.
- What a user can notice: a writer with pauses above 100 ms opens a core for each write (about 1 ms on a small log), and a non-durable one syncs at the end of each tenure.
- Limits: a process that is paused within the 100 ms, or in a transaction, still holds the writer.
- The own writer request now ends with the write too. It used to stay for up to 100 ms and slowed the own reads down.
- Old v6: keeps its endless tenure; a request of this build ends it as before. Measured side by side: old one suspended while idle, this build gets no answer in 12 s; this build suspended while idle, the old one writes at once.
  Ends: unchanged, the abandoned mutex is recovered.
- Tests: `SharedWriterTenureIdle_Tests` (six, two with a real suspended process and real writers), `SharedWriterTenure_Tests`. Without the fix 4 fail (`An_idle_tenure…` twice, `A_process_that_is_paused…`, `Reads_do_not_wait…`); with it all pass.

## 6 – fixed (`926f09273`)
- Cause: an opener kept shared DMS of a map that is not Ready while it waited to become exclusive. Two openers without a common bootstrap mutex each waited for the other.
- Change: `SharedRangeLocks.EnterDms`. Shared DMS is kept only on a Ready map; otherwise it is dropped before the wait. Exclusive DMS is one byte lock of the system, so two openers cannot both become first.
- Old v6: keeps shared DMS while it waits; this build gives way to it, it becomes first and this one attaches. Two old ones still wait for each other. Ends: the byte lock goes with the process.
- Tests: two in `SharedOneFileNotReadyOpen_Tests` with forced timing (both openers stopped behind a leaving holder, 25 rounds). Without the fix both fail; with it both pass.

## #3132 5 – fixed in another way than proposed, chosen by the orchestrator as D-41 (`380d6b102`, recorded in `f70c13906`)
- A reader that may only read `-shm` cannot publish its snapshot. Instead of a byte range the reader takes no part in the protocol: each read owns the database mutex (and the `-lock` flock, for which read access is enough) until its result
  is complete, as every Shared read did in 5.0.21. Writers and checkpoints of both protocols need that mutex, so nothing else has to know the reader. No new state, nothing to clean up when the reader dies, and `-shm` stays closed to it.
- It claims neither protocol family, so it no longer keeps the owner out, and the owner no longer keeps it out. This replaces the documented refusal (w1-08-01), whose test is replaced too.
- Cost: an open result of such a reader blocks writers, as in 5.0.21. A rebuild is refused while it is attached. In another mutex store (another account on current .NET) it has no place in the queue, so next to a writer that never pauses it
  can wait until TIMEOUT.
- Alternative, not done: a shared byte range per snapshot. It needs a scan of the ranges at every checkpoint and says nothing about which version is read. More than small.
- Old v6: writers of either protocol coexist with it, because it holds only the mutex they already use. Ends: mutex and flock go with the process.
- Tests: two in `SharedOneFileDefaultFallback_Tests`, one with a killed reader. Without the fix both fail; with it both pass.

## Older tests that assumed an endless tenure
Found by a full net8.0 run on hosted Ubuntu with the idle limit cut to 1 ms: 9489 cases, 13 failed, none a product fault. Two expected an empty log that the end of the tenure had already removed (allowed once nobody
else is attached), eleven counted the steps of an idle close and saw one more ("reacquire"). They now set a long idle limit or accept both states; with 1 ms the changed classes pass.

## Checks at `380d6b102`
- Guards against `15992ab07`: contracts, coverage regression, fault points, reachability, regression proofs, net proofs, file sizes, handle inventory: all exit 0. `.github/scripts` unit tests: 240 OK.
- Shared tests on Windows and macOS 15 Intel (net8.0) at the same product code: two failures per system, both tests from the list above, fixed since.
- Hosted suites: run 51690651112 (Linux, Windows), run 51690655524 (macOS). The first try of net8.0 Windows 2/2 had 14 failures, all HTTP 503 while downloading test files from GitHub; only that job ran again.
  - `RESULT net8.0 ubuntu-latest: 9489 cases of 3963 methods, 9465 passed, 0 failed, 24 skipped`
  - `RESULT net8.0 windows-latest: 9481 cases of 3963 methods, 9440 passed, 0 failed, 41 skipped`
  - `RESULT net10.0 ubuntu-latest: 9489 cases of 3963 methods, 9465 passed, 0 failed, 24 skipped`
  - `RESULT net10.0 windows-latest: 9481 cases of 3963 methods, 9440 passed, 0 failed, 41 skipped`
  - `RESULT net481 windows-latest: 7200 cases of 2932 methods, 7191 passed, 0 failed, 9 skipped`
  - `RESULT net8.0 macos-15-intel: 60 cases of 42 methods, 60 passed, 0 failed, 0 skipped` (only the test classes changed last)
- Head `f70c13906` adds docs only; all guards passed again at this head.

## Not verified
- macOS ARM64 and a complete macOS suite; macOS had the Shared, rights and host tests on Intel with net8.0.
- Native AOT and net462.
- Two accounts on Windows on .NET Framework.
- The joined branch `v6/review-fixes`: only a trial merge, not built or tested here.
