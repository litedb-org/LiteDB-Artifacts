# PR #3131 - focus D (whole diff, tests) - Opus

Base d88022ca3, head 6db558e2b, top bce0a5431 + #3210 67b60845d.

Findings: 0 critical, 0 high, 0 medium, 1 low.

## Findings

### 1. The test for `ReadTransform` in a range delete never reaches the range delete

- **Severity:** low (test gap; the product code is correct)
- **Where:** test `LiteDB.Tests/Engine/PrimaryKeyDeleteRange_Tests.cs:111`
  (`Read_transform_retains_query_callback_semantics`), same line at head and top. Guard it should prove:
  `LiteDB/Engine/Engine/Delete.cs:73` (head), `:76` (top). #3210 changes neither file.
- **Steps:** `DeleteMany` uses the new range path (`DeleteRange`) only when `!_settings.DurableCommits` and
  `_settings.ReadTransform == null`. The test sets a `ReadTransform` but leaves `DurableCommits` at its default
  (`true`), so the first condition already sends it down the old query path. Commit 5aec98912 added the
  `!DurableCommits` condition after the test was written; the other tests of the class got a `durable`
  parameter, this one did not.
- **Wrong result:** the test passes with the `ReadTransform` guard removed. In that state a database with
  `DurableCommits=false` and a `ReadTransform` deletes a range without calling the transform, and nothing in
  the listed evidence notices (`.github/repro-ci.json` names this test as a permanent guard).
- **Expected:** the test fails when the guard is gone.
- **Evidence (reproduced at the top, net8.0, Linux):** `D-opus-mutations.diff` (switch `MUTX=rt` drops the guard) and
  `D-opus-ReadTransformDelete_Tests.cs` (the same test with `DurableCommits` as a parameter):
  - guard removed: all 54 `PrimaryKeyDelete*` cases pass, the shipped test included;
    `Read_transform_is_called_by_a_range_delete(durable: False)` fails: "Expected calls to be greater than 0, but found 0."
  - guard in place: all 3 pass.
- **Same cause, same fix:** no test shows that `DeleteMany` takes the range path at all. With the path switched off
  (`MUTX=off`) all 54 cases still pass. From reading, no test deletes a primary-key range with
  `DurableCommits=false` on a collection with a vector index, so the vector loop in `DeleteRange` is not run either.
- **Confidence:** reproduced (the vector part: from a search of the tests, not run).
- **Fix:** give the test `DurableCommits = false`; add one assertion or test counter that the range path ran, and one
  range delete on a collection with a vector index.

## Already gone at the top

- `NativeAdmission.LockReplacement` (head `NativeAdmission.cs:75`, `:199`): in one process a read-only Shared connection
  opened first keeps a read-only descriptor, and a later writable Shared connection joins it. Its `Rebuild` then needs an
  exclusive lock on that descriptor, which Linux and macOS refuse (EBADF). Traced, not run. Top: `NeedsWritableLock`/`MoveLocks`.
- `DirectProcessHost.Attach` (head) builds a new engine under the process-wide registry gate, so a slow first open of one
  file blocks opens of all others. The document says so. Top: construction runs outside the gate.
- `docs/direct-process-host.md` (head) says both "Unsupported kernels/filesystems fail closed" and "Elsewhere a file
  database is not refused". Rewritten at the top.

## Checks that the main tests prove their claims

I removed single safety steps at the top and ran the group commit and Direct host group tests (95 cases, all pass unchanged):

| Step removed | Result |
| --- | --- |
| readers capped at the synced version (`WalIndexService.PinSnapshot`) | 37 of 95 fail, in 10 classes |
| commit ticket taken from the versions a writer saw (`CaptureDependency`) | 47 of 95 fail |
| checkpoint keeps every pending commit version (`LiveVersions`) | 5 fail |
| leader checks for a stopped engine before its sync | 4 of 10 fail (the two `*Stop` classes) |

Removing the cap in the property `WalIndexService.CurrentReadVersion` alone fails nothing. It does not pin readers: Direct uses
it only for `$database` output, and `PublishDurableCommit` clamps again. Not a finding.

## Checked, no finding

- **CI:** the partition check in `run-ci-tests.ps1` requires every discovered test in exactly one partition, so every net8.0/net10.0
  test of this PR is in the normal CI. `p1-handle-safety.yml` and `p1-update-safety.yml` run only by dispatch or on
  their old branches, but add no test that normal CI lacks. All test names in `.github` exist at head; the two missing at the
  top are history entries that record a rename.
- **Tests for one OS:** five test files (`DirectHostReadOnlyAdmission`, `DatabaseMountIdentity`, `OpenCost`, `WalFileAllocation`,
  `WalPositionalReader`) return early on other systems and count as passed there. The CI workflow has jobs for Linux, Windows
  and macOS, so the full tier runs each on its system.
- **Static test hooks:** the test assembly runs without parallel collections, so hooks cannot be hit by other tests.
- **Unique `EnsureIndex` over a non-unique index:** now throws code 135 (5.0.21 returned `false`). In the release notes, and in the
  migration guide at the top.
- **Fuzz re-pin, benchmark gate:** a re-pin needs a passing replay and keeps the input pin; an incomplete or noisy run is never a pass.

## What I read

- The diff of `LiteDB/`, `LiteDB.Tests`, `LiteDB.Fuzz`, `LiteDB.Fuzz.Tests`, `.github/workflows`, `scripts`, `docs`, and
  `tools/VectorCompatibility`. Most time on commit, log, recovery and the Direct host.
- The top versions of the same tests, and the top or #3210 version of the product code where a suspicion needed it.

## What I did not read, or only in part

- `.github/scripts/test_benchmark_gate.py`; the second half of `tools/Ab5021Benchmarks/README.md`; `Program.cs` and `ScenarioMeasurement.cs` there; the hash changes in `regressions.json`.
- Parts of `coverage-ledger.json` and `contracts.json`.
- #3210 beyond its changes to `docs/direct-process-host.md` and the two files of finding 1.

## What I could not check

- Windows and macOS behaviour (overlapped WAL I/O, `FileAllocationInfo`, Darwin locks): read only.
- Real power loss. The tests model it with file images; the docs say so.
- I built and ran tests only at the top, on net8.0, and only the classes named above. No CI results were looked at.
