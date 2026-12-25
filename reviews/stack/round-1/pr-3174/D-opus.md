# PR 3174, reviewer D-opus (whole diff in file order, and whether the tests prove what they claim)

Base `5f71605a3`, head `39a63f931`, top `bce0a5431`. Findings: 0 critical, 0 high, 1 medium, 2 low.
I found no defect in the product code. All three findings are about tests or evidence files.

## 1. [medium] The test cited for the opener/drain lifetime guard passes with that guard removed

**Where**
- Test: `LiteDB.Tests/Internals/SharedLingerTickerRaces_Tests.cs:129`, wait at `:144` (same lines at head and top).
- Guard: `LiteDB/Client/Shared/SharedMemoryReaderTable.cs:218` (head), `:219` (top): `while (_inspecting != 0) Monitor.Wait(_gate);`
- Claim: `.github/safety/fault-points.json:2879` (head), `:2907` (top), hook `AttachStage`: "A drain that begins while an opener inspects the idle participant **releases nothing until the inspection ends**".
  `docs/shared-one-file-linger.md:611` promises the same.

**Steps**
1. Remove the wait, so an idle drain unmaps `-shm` and drops native admission while an opener is still reading them.
2. Run `Reopen_while_the_idle_participant_drains_goes_cold_without_an_error`.

**Result:** it passes, both cases, in 9 of 9 runs. **Expected:** it fails.

**Why it cannot see the break**
- The hook calls `detached.Wait(1 s)` and discards the result. The comment above it says the wait must time out when the guard works, but nothing asserts that.
- Writable opener: a read of the closed map throws `ObjectDisposedException`. `Inspect` catches it as an
  `InvalidOperationException` and goes cold, which is the result the test expects.
- Read-only opener: the failure needs native admission to be gone, but `detached` is set at `dms-released`, just before that.

**What the guard prevents.** With the guard removed and the hook waiting until the participant has closed, a plain read-only
`new LiteDatabase(...)` throws `NullReferenceException` from `NativeAdmission.get_Identity()` (reproduced).
`SharedMemoryMap.Load` checks `_acquired` and then dereferences the raw pointer, so an unmap between the two could also
crash the process (traced only). The trigger is ordinary: a reopen at the moment the 1 s interval ends.
The product is correct today; the gap is that a regression would not be noticed. None of the other tests I read covers this wait.

**Evidence:** `D-opus-tests/InspectionPinProof_Tests.cs`, the same schedule plus the missing assertion.
Guard present: 4 of 4 pass. Guard removed: 4 of 4 fail.

**Confidence:** reproduced.

**Fix:** keep the result of the wait and assert that it is false. For the read-only case, wait for `idle.Closed` instead of
`dms-released`. The attached file does both.

## 2. [low] Two gap texts in the safety evidence are false for this code

- `.github/safety/fault-points.json:2657` (head), `:2685` (top), hook `LeaseStage`: "No parking exists yet (S6): every
  release disposes the connection." Parking is in this PR and on by default, and `SharedConnectionLease_Tests` runs the
  lease races with it on (`linger: null`). Added by this PR.
- `.github/safety/contracts.json:2234` (head), `:2244` (top): "ABI-2 remains opt-in ... Windows, Linux ARM64 ... remain
  unqualified." One-file is the default (D-01), and `SharedMemoryAuthority.IsPlatformQualified` includes Windows x64 and
  Linux ARM64. Older than this PR (base line 1930), but this is the release-evidence PR and it is still there at the top.

**Effect:** someone using these files to judge release readiness gets a wrong picture of what is on by default and what is
qualified. **Expected:** the gaps name what is really open. **Confidence:** traced (text against code).
**Fix:** rewrite both texts for the current state.

## 3. [low] The "linger off" row of the descriptor report is measured with linger on

**Where:** `LiteDB.Tests/Internals/SharedLingerTickerLifetime_Tests.cs:197` (head and top). The connections are opened at
`:187`, in the `"off" + i` loop.

**Steps:** the loop builds a `ConnectionString` without `SharedLinger`. The default has been 1000 since S8, so those eight
connections linger. **Result:** the row "opened and closed with linger off", printed in every hosted Linux and macOS run,
shows eight idle participants. **Expected:** it shows the linger-off comparison that the comment above the test promises.

**Effect:** small. Nothing is asserted on that row, and the per-participant numbers quoted in
`docs/shared-one-file-linger.md:603-607` come from other rows and are not affected. **Confidence:** traced.
**Fix:** set `SharedLinger = 0` in that loop.

## Already gone at the top

Nothing. All three findings are still there at `bce0a5431`.

## Mutation checks

I broke 26 guarded lines one at a time, on the top version, and ran only the related test classes (Linux x64, net8.0,
Release with test hooks). The patch, scripts and results are in `D-opus-tests/`. The wait in finding 1 is mutation 7.

- **20 were caught** by a test that names the broken behaviour: stamp change time and WAL stamp; released check of the
  lease; content words at final close; the post-detach sweep, its file-identity check and its read-only rule; the isolated
  250 ms budget; the settings check before parking; the fresh read of the exclusive sequence; dead-slot check of the
  exclusive scan; alias with its own WAL; peer in use; lease-held report; re-entrant Dispose; deferred opted-out
  checkpoint; lost transaction not reported to an adopter; previous-chain completeness; durable copy flag; re-reading the
  published salt.
- **1 was missed and matters:** finding 1.
- **5 were missed, and I do not count them as findings**, because by reading the code another check gives the same result:
  - `StillQuiet` at idle entry, and the second `Quiet` comparison in `TryCapture`: the content words are compared again at every tick and before reuse.
  - `OpenerIdentity` in `TryAdopt`: the stamp compares the data file identity too.
  - `_handleLease` in `ParkableLocked`: the tenure step refuses.
  - The copy-flag test in `BarrierMayBeIncomplete`: flagged pages still carry the old salt, so the salt test refuses them.

  No test in the classes I ran would notice if one of these five were removed.

## Checked and found in order

- Every `File.cs#Method` named in `.github/safety/*.json` and `docs/*.md`, and every relative doc link, at head and top. The
  only missing test names are in historical entries that explain the rename or removal.
- The platform attributes give real skips, not silent passes. The checkpoint-modes job is in the `needs` list of the safety
  evidence job. The Python script tests run in PR CI.
- `docs/validation/p5-reachability.md` marks its CI column UNPROVEN and does not claim more. That workflow runs only by dispatch.
- The second C# example of the migration guide (delete the directory without `ReleaseIdle`) passed on hosted Windows, in the
  Transaction handle compatibility jobs of PR head `e5acfa8ba`.

## Read, not read, could not check

- **Read in full (base to head):** product code, workflows and scripts, fuzz targets, process harnesses, benchmark tool
  changes, all test changes, the `contracts`, `ci-evidence`, `coverage-ledger` and `fault-points` diffs, and the docs diffs.
  I read the `Internals` linger tests in their top version.
- **Only skimmed:** `markers.json`, the class timings in `p5-intel-process-internals-capacity.json`, the table rows of `p5-reachability.md`.
- **Not read:** `docs/shared-one-file-linger-local-evidence.json`; the later PRs between head and top, except where a finding
  needed them; #3210, except for checking that the texts of findings 2 and 3 are still there.
- **Could not check:** anything on Windows, macOS or ARM64, on net9/net10, or under real power loss. I did not run the full suite.
