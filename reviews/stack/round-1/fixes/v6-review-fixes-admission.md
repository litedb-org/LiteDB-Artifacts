# v6/review-fixes-admission

Base `origin/v6/fix-3208-lease-once` at `15992ab07`. Scope after the owner's reduction: H1, H2, M1 of pr-3131. Dropped: L1 to L5 and two of the three points of L6.
One point of L6 fell out of H1: the sentence "New-host construction still uses the registry gate" in `docs/direct-process-host.md`.

## H1 – fixed (`92bb9b58a`)
- Cause: an open takes its admission before the host registry. When the last read-only database closed in between, the writable open built its host on that shared lock.
- Change: `NativeAdmission.Open` gives an open of the other strength an uncounted view (`NamedOnly`), never a reference. `DirectProcessHost.Attach` builds a host only on a
  counted, unfailed admission of its own strength, and gives the admission back and tries again otherwise. The host constructor checks it once more.
- The orchestrator's rule ("a host runs only on an admission of its own strength, taken or confirmed inside the registry gate") also showed these cases, fixed with it:
  a read-only open that meets a closing writer; an open that meets a failed replacement; a read-only open that rebuilt the file kept the exclusive lock (it goes back to a shared
  one now); a rebuilt file that was swapped before its lock was registered (refused now); a failed replacement left its lock to the finalizer (freed with the entry now).
- Tests: `DirectHostAdmissionStrength_Tests` (6 cases), harness mode `direct-host-handoff` (two real processes), fault point `BeforeHostRegistry`.
  Before (product code of `15992ab07` plus the hook): 6 of 6 fail. After: 6 of 6 pass.
- The reviewer's two-process program (`lead-two-writers-Program.cs.txt`): 66739 writable opens in 60 s against the closing reader, none without the exclusive lock (before: the first one).

## H2 – fixed
- Cause: the path fence took a .NET named mutex. Current .NET versions keep those below `XDG_RUNTIME_DIR` or the user's home.
- Change: on Unix the fence is a lock inside the process (`PathGate`, by thread, recursive, 5 s as before) plus the existing flock. No named mutex. Windows is unchanged.
- What orders two processes where no path lock file can be made (now in `docs/direct-process-host.md`):
  - Directory not writable or read-only file system: the process can neither create nor rename there, so it replaces nothing. All it does under the fence is an explicit checkpoint, and it
    holds the exclusive native admission for that. A process with more rights needs the same admission to replace the file and is refused.
  - Read-only open that cannot create the lock file: it creates nothing; native admission orders it.
  - No flock, or storage without native admission: refused by default; with the opt-in (D-23) nothing orders two processes, as in 5.0.21. This is weaker than before for two
    processes of one account on opted-in storage: the mutex used to order their creation and maintenance, and nothing else.
- Shared mode in the same containers: still needs named mutexes. Its error was .NET's "The system cannot open the device or file specified"; it now names `XDG_RUNTIME_DIR`, what to set it to, and
  that Direct works without. Finishing an interrupted *Shared* rebuild from a Direct open needs them too and gives the same message.
- Along with it: a Direct open refused by another process's Shared mode got the mutex error instead of the refusal; it gets the refusal now (`SharedRequesterView.TryOpen`).
- Before (path fence, mutex factory and requester view of `92bb9b58a` plus the test switch): 4 of 4 new tests fail, and all three containers fail with the mutex error. After: all pass.
- Tests: `DirectWithoutNamedMutex_Tests` (simulate the failing runtime call, because older runtimes keep the mutexes in `/tmp`), one case in `SharedLingerExclusiveHandoff_Tests`.
  Real containers: `.github/scripts/direct-container-accounts.sh`, one step in the Linux item of the existing `storage-matrix` job: numeric user, `www-data`, read-only root file system.

## M1 – fixed
- Cause: the settings of the rebuild candidate lost `Admission`, so its `-temp` file was refused.
- Change: `Admission = _settings.Admission` in `RebuildService`.
- Tests: `UnsafeSharedStorageRebuild_Tests` (Direct and Shared rebuild, auto-rebuild, v4 upgrade); the shipped `DirectHostSafety` test now marks the whole directory as network storage.
  Before: 5 of 5 fail. After: all pass.

## Test runs
Head `093a53f7b`, pushed to the fork. Guards pass against `15992ab07`.
| Run | Result |
|---|---|
| net8.0 complete, workstation, runtime 8.0.34 | every CI partition passed, 3950 methods, 0 failed |
| net10.0 complete, hosted Linux (51673710585) | 9452 cases: 9428 passed, 0 failed, 24 skipped; methods without a result: 0 |
| net481 complete, hosted Windows (same run) | 7207 cases: 7198 passed, 0 failed, 9 skipped |
| net10.0, hosted Windows, admission/Direct/rebuild groups (51659563359) | 495 passed, 0 failed, 23 skipped |
| net8.0, hosted macOS, same groups (51657046416) | 499 passed, 0 failed, 22 skipped |
| Native AOT feature parity net10.0, hosted Linux (51657046416) | passed |
| Containers: .NET 8 image (workstation, hosted Linux), .NET 10 image (workstation, net8.0 build rolled forward) | numeric user, `www-data`, read-only root: Direct works, Shared names `XDG_RUNTIME_DIR` |

The hosted runs of 51657046416 used `15d6f3729`; `093a53f7b` differs from it by one comment and one exception filter (`PathTooLongException` keeps its own message).

## Not verified
- macOS with net10.0 and Native AOT on macOS: GitHub never gave these jobs a runner (two attempts each).
- The new step in the `storage-matrix` job itself; the script it calls ran on a hosted Linux runner.
- net462, x86 and ARM64.
- `PathGate` waits 5 s like the mutex did (L1 stays as it was).

## For the integrator
- `SharedMutexFactory.CreateFileFenced` is gone; `Create` is the only entry. `v6/review-fixes-ci` changes the AOT message in the same file.
- `_reusable-ci.yml` gets one step in `storage-matrix`, the ledger one entry (`v6-direct-container-accounts`).
- `DirectProcessHost.Attach` is reordered by H1; `v6/review-fixes-interrupts` works in the same method.
