# v6/review-fixes-ci

Base `origin/v6/fix-3208-lease-once` at `15992ab07`. Scope after the owner's reduction: M11 and M12 of pr-3184.
Already committed before the reduction and therefore still in the branch, one commit each: L11, L13+L14, L15, L17 of pr-3184 and L8 of pr-3147.
Dropped, not in the branch: L8, L9, L10 of pr-3184.

## M11 (pr-3184) – fixed, `cc730a383`
- Cause: `aot-smoke-linux`, `aot-parity`, `aot-parity-alpine` were in neither the `needs` of `safety-evidence` nor `ci-evidence.json`. They were the only missing jobs of `_reusable-ci.yml`; the other workflows have no such evidence job.
- Change: declared in both. `check_test_evidence.py` reads the workflow file and fails on any job that is not declared, whatever `needs` says.
- Test: `test_test_evidence.py` (a job in neither list; the real workflow against both lists). With the old `ci-evidence.json` the second one fails.

## M12 (pr-3184) – fixed
- Cause: the gate printed failures in both modes and passed. Alpine is the only place where the suite runs on musl.
- The 28 failures there (identical sets in runs 51477388458, 51535639488, 51603453991), none a defect of LiteDB on musl:
  - 24 need the mapped Shared layout, which refuses overlayfs, the container's `/tmp`. With a volume for `/tmp` 22 of them pass and 2 (`Processes_with_separate_mutex_stores_exclude_each_other`) end at the documented refusal of Shared under Unix Native AOT.
  - 4 (`DirectHostReadOnlyAdmission_Tests.Read_only_file_and_directory_...[0..3]`) cannot deny write access because the container runs as root. Listed.
- Change: `known-host-failures.tsv` (runtime identifier, test, reason). Any other test that fails as Native AOT and does not pass under the JIT (failed or skipped) fails the gate, on every platform. The Windows failure of litedb-org/LiteDB#3185 was a comment and is an entry now.
- Test: `scripts/test-aot-test-suite-gate.py`: listed for linux-musl passes; linux-x64, win-x64 and an entry without a reason fail. With the old script the first new case fails ("expected exit 1, got 0").
- Hosted proof: https://github.com/JKamsker/LiteDB/actions/runs/51643358827 (throwaway branch, deleted). All four Alpine legs pass. Windows net10.0 shard 3/3 accepts the #3185 entry and fails only on five `Issue3208Interrupt_Tests`; the same five fail on the base commit (run 51627033082) and are listed on `v6/review-fixes-interrupts`.

## Kept because committed before the reduction
- L13, L14 `0efaa36ea`: the refusal names Mono full AOT; the iOS report names its commit and what changed since. Test `The_refusal_names_every_runtime_it_applies_to`.
- L15 `3be454bf9`: EXPLAIN, FOR UPDATE, INTO with an auto-id type and SELECT without FROM in the published SQL sweep.
- L11 `403ee9fc4`: `publish-release.yml` runs the partitioned suite in its own job and publishes only the tested commit. Tests in `test_run_ci_tests.py`, both fail with the old workflow. Not run hosted.
- L17 `d8922db14`: DLL size removed from the README.
- pr-3147 L8 `f0d94c3af`: `contracts.json`: 73 texts rewritten, 67 entries removed, 33 moved or added to the contract they prove, 21 trimmed, 5 duplicates removed. `check_contracts.py` refuses a text shared by two tests (90 errors with the old file, 0 now). The bodies behind the shared texts were read; the other ~589 texts were checked against their test by keywords and failure model, not line by line.
  Not covered by any contract: native admission/exclusive ownership (its tests sit under reader-snapshot), and waiting for a collection lock or a close that cancels a waiting begin. `safety-machinery` has no power-loss entry any more. The title of `shared-one-file` names only ABI-2, though many entries prove the legacy Shared path.

## Remark: `dotnet test -f net481` finds no test and is green – no change needed
Read every `dotnet test`/`vstest` call in `.github/workflows` and `scripts`, with the framework matrices behind them: all run net8.0, net9.0 or net10.0. .NET Framework runs only through `xunit.console`:
- `_reusable-ci.yml` `test-windows-framework` (net481, net462 in the full tier) throws when a session reports zero tests, and `check_test_evidence.py` fails on a partition without tests or without the runtime guard.
- `p3-windows-qualification.yml` `refusal` (net481) requires at least 6 tests, all passed, none skipped.

## Hosted suites
https://github.com/JKamsker/LiteDB/actions/runs/51665207229 (jobs `revision` and `test` of the changed `publish-release.yml`, publishing steps removed), Linux, commit e4e4c0894 = branch head plus the throwaway workflow:
- .NET 8: 9395 passed, 24 not executed, 0 failed. .NET 10: the same.
- The self-test step failed there because the throwaway branch lacked `fuzz.yml`, which `NightlyCorpusCache_Tests` reads. Repeated with the file in run 51673473616.
- Run 51673473616: the .NET 8 job with the fuzz and repro-runner self-tests is green. Its last job, the comparison of the tested commit with the release ref, never got a runner and was cancelled, so that step has not run hosted.

## Hand-over
Head `40fe89e5c` on the fork, base `15992ab07`. Merges without conflict into `origin/v6/fix-3208-lease-once` at `af3112b2b`, which already lists the interrupt tests that failed on Windows.
Throwaway branches and worktrees are deleted.
