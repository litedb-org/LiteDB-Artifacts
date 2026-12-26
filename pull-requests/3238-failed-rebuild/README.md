# PR 3238: files for whoever resumes it

Belongs to https://github.com/litedb-org/LiteDB/pull/3238 (open the database again after a failed rebuild, #1958).
The handoff comment on that PR has the state and the next steps.

- `run-suite.sh`: the complete test suite on Linux.
- `hosted-platform-tests.yml`: temporary workflow for the related tests on hosted Windows (.NET 8 and .NET Framework 4.8.1) and macOS.
  `dotnet test -f net481` is green without running any test, so this uses `xunit.console` and fails when no test ran.
- `repro/`: test programs for the older faults below.

## Older faults, not fixed in PR 3238

The reviews found them beside #1958 on 2026-12-25. They are also in the base, PR 3232 (checked on f0060321a). No issue is filed for them. None loses a confirmed document.

Copy a file from `repro/` into `LiteDB.Tests/Engine/` and run it with
`dotnet test LiteDB.Tests -c Release -f net8.0 -p:TestingEnabled=true --filter "FullyQualifiedName~<class>"`.
They are probes: most print a result instead of asserting, so a green test does not mean that the fault is gone.
`R8Self_Tests` and `R8Drain_Tests` append to the file named by `R8_OUT`, `ZzLog_Tests` writes the file named by `ZZ_OUT`. Set these variables first.
`ZProbeC_Tests` prints to the test output (`--logger "console;verbosity=detailed"`). All five build on 09a3d985.

### Medium

1. **Dispose in a stream callback of the thread's own checkpoint hangs**, when data and log are both caller streams, or when an insert starts the checkpoint. `R8Self_Tests`. Idea: skip the close checkpoint when this thread is already in one.
2. **Dispose can wait for the whole lock timeout** (1 minute by default), when one transaction handle is inside a call and another waits for its collection. It does not happen when the first handle is disposed right after its call. `R8Drain_Tests`, still there on 09a3d985: 4.7 s with a timeout of 5 s. Idea: end refused handles as soon as their call ends (`HandleOperationRegistry.Drain`).
3. **Dispose in the log callback of an insert hangs beside another thread's Checkpoint or Rebuild.** `R7B_Tests`, S12. Idea: leave the final close to the thread that has the files, as PR 3238 does for nested calls.
4. **Dispose in the log callback of a checkpoint hangs** while a call of a transaction handle waits for that log stream (`R7B_Tests`, S25), or beside a query inside `ReadTransform` (`ZProbeC_Tests`, TransformCallback).

Items 1, 3 and 4 need a caller stream that disposes the database from inside its own methods, which is rare. Item 2 needs only transaction handles.

### Low to medium, only with `EngineSettings.LogStream` together with `Filename`

5. **A rebuild goes on after a failed close checkpoint**, and the result cannot be opened with that log, because its old header journal stays in it. `ZzLog_Tests`. PR 3247 refuses such a rebuild.
6. **With CHECKPOINT = 0, a rebuild that changes the password** leaves the old log in the stream, and the result cannot be opened with it. PR 3247 refuses it with "Call Checkpoint() first".

### Low

7. A one-file Shared open right after a failed rebuild whose marker stayed can throw error 139 once; about 200 ms later it works. Documented in PR 3238.
