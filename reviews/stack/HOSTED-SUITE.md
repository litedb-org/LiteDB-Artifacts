# Hosted test runs

Use this when the local build locks are busy, or for Windows, macOS and .NET Framework. It runs on GitHub, from a throwaway branch of the fork
(`JKamsker/LiteDB`). The workflow is [hosted-suite.yml](hosted-suite.yml).

**Never commit the workflow file to a `v6/review-fixes-*` branch.** The steps below use a separate worktree, so it cannot get there by accident.

## Settings
At the top of the file, under `env`:

| Setting | Meaning |
|---|---|
| `FRAMEWORKS` | `net8.0`, `net10.0`, `net481`, `net462`, separated by spaces. The last two always run on Windows |
| `OSES` | `ubuntu-latest`, `windows-latest`, `macos-latest`, for net8.0 and net10.0 |
| `FILTER` | empty: complete suite; otherwise a VSTest filter for net8.0 and net10.0 |
| `CLASSES` | empty: complete suite; otherwise full class names for net481 and net462 (their runner has no VSTest filters) |

`FILTER` and `CLASSES` are independent: with net8.0 and net481 together, set both, or the other one runs completely. Ask only for the systems you need.
A complete net8.0 or net10.0 suite is 2 jobs per system, a complete .NET Framework suite 3 jobs.

## Start
Commit your work first; the run tests that commit. `$SCRATCH` is your own scratchpad, `<name>` your branch without `v6/`.

```bash
NAME=hosted-<name>
git worktree add --detach "$SCRATCH/$NAME" HEAD
cp /tmp/litedb-proto/reviews/stack/hosted-suite.yml "$SCRATCH/$NAME/.github/workflows/tmp-hosted-suite.yml"
# edit the settings in that copy, not in the shared file
git -C "$SCRATCH/$NAME" add .github/workflows/tmp-hosted-suite.yml
git -C "$SCRATCH/$NAME" -c user.name='Jonas Kamsker' -c user.email=11245306+JKamsker@users.noreply.github.com \
    commit -q --no-verify -m "Temporary hosted test run"
git -C "$SCRATCH/$NAME" push fork "HEAD:refs/heads/tmp/$NAME"
```

The push starts the run; there is no button. It must be a `tmp/` branch, no other name starts it. Another push to the same branch starts another run.

```bash
gh run list -R JKamsker/LiteDB --branch "tmp/$NAME"
gh run view <run id> -R JKamsker/LiteDB
```

## Check that the tests ran
A green test job is not proof: `dotnet test -f net481` finds no test in our assembly and is green all the same. Read the job `executed`:

```bash
gh run view <run id> -R JKamsker/LiteDB --json jobs -q '.jobs[] | select(.name=="executed") | .databaseId'
gh api repos/JKamsker/LiteDB/actions/jobs/<job id>/logs | grep -v "36;1m" | grep -E "RESULT|FAILED|listed by|filter |class |##\[error\]"
```

It prints cases, passed, failed and skipped per framework and system, and fails when
- a session or a result file is missing or empty, or a test failed;
- complete net8.0/net10.0 suite: a test method that the assembly lists has no result ("without a result" must be 0);
- `FILTER`: a `FullyQualifiedName~` part, or `CLASSES`: a class, matched nothing.

A complete .NET Framework run has no such list. Its three sessions cover every namespace once; compare the case count with an earlier run.
Quote the `RESULT` line in your report, not the colour of the run.

## Limits
Those of the normal CI, none raised: `scripts/run-ci-tests.ps1` with `tests.runsettings` (300 seconds per session, 40 minutes per step), and 35 minutes per
.NET Framework job. A filter is one session: if it does not fit into 300 seconds, narrow it or run the complete suite. Do not raise the limit.

Do not repeat a job unless an infrastructure fault is proven, for example "The job was not acquired by Runner" (macOS), or "Downloading ... failed with HTTP 503"
(some tests fetch a fixture from GitHub). The message of a failed test is in the log of its test job. Then repeat only that job: `gh run rerun -R JKamsker/LiteDB --job <job id>`.

This runs the JIT tests only, not Native AOT (`scripts/validate-aot-test-suite.sh`).

## Clean up
Always, also after a red run, and only what you created:

```bash
git push fork --delete "tmp/$NAME"
git worktree remove --force "$SCRATCH/$NAME"
git status --short .github      # empty
```

The run and its logs stay on GitHub after that.

## Tried on 2026-12-24
Complete net10.0 suite on Linux: 9476 cases plus the 2 guard tests, 0 listed methods without a result; one test failed on an HTTP 503 of a fixture download.
Filtered net8.0 and net481 on Windows with one name that does not exist each: both test jobs green, `executed` red, as intended.
Not tried: macOS, net462, a complete .NET Framework suite, `gh run rerun`.
