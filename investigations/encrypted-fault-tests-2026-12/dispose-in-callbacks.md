# Older faults found beside #1958

Found by the reviews of PR 3238 on 2026-12-25. All are also in its base (PR 3232, f0060321a). None loses a confirmed document. None is fixed in PR 3238. The test files in `dispose-tests/` run in `LiteDB.Tests/Engine/`; most print results instead of asserting.

## Medium
1. **Dispose in a stream callback of the thread's own checkpoint hangs** when both data and log are caller streams, or when an insert starts the checkpoint. `R8Self_Tests.cs`. Idea: skip the close checkpoint when this thread is already in one.
2. **Dispose can wait for the whole lock timeout (1 minute by default)** when one transaction handle is inside a call and another waits for its collection. `R8Drain_Tests.cs`. Idea: end refused handles as soon as their call ends (`HandleOperationRegistry.Drain`).
3. **Dispose in the log callback of an insert hangs beside another thread's Checkpoint or Rebuild.** `r7-b-R7B_Tests.cs`, S12. Idea: leave the final close to the thread that has the files, as PR 3238 does for nested calls.
4. **Dispose in the log callback of a checkpoint hangs** while a transaction handle's call waits for that log stream (`r7-b-R7B_Tests.cs`, S25), or beside a query inside `ReadTransform` (`ZProbeC_Tests.cs`, TransformCallback).

Items 1, 3 and 4 need a caller stream that disposes the database from inside its own methods, which is rare. Item 2 needs only transaction handles.

## Low to medium, only with `EngineSettings.LogStream` together with `Filename`
5. **A rebuild goes on after a failed close checkpoint**, and the result cannot be opened with that log (its old header journal stays in it). `ZzLog_Tests.cs`. **Covered by PR 3247**, which refuses such a rebuild (checked with this test).
6. **With CHECKPOINT = 0, a rebuild that changes the password** leaves the old log in the stream, and the result cannot be opened with it. `ZzPw_Tests.cs`. **Covered by PR 3247**, which refuses it with "Call Checkpoint() first".

## Low
7. A one-file Shared open right after a failed rebuild whose marker stayed can throw error 139 once; about 200 ms later it works. Documented in PR 3238.
