# LiteDB bug scout, second round: picks 9 to 14 (2026-12-25)

Same method and same rules for the fixs as in `top-8.md`; read "Rules for every fix" there first.
Run on `dev` d88022ca3 and the joined v6 branch 368bb8f9a, Linux x64, .NET 10, Direct mode. All six picks reproduce on both.
Shared mode, encrypted files, Windows and macOS were not run. "Cause" is from reading the code.
Only six bugs passed: the rest is fixed in v6, covered by somebody else's PR, or needs a decision first (see the end).

**v6 base** below means the branch of draft PR #3232 (`claude/project-thread-ju68lm`, head 9fb89093f when checked). It contains `v6/review-fixes`.
Coordinate with the work on #3232 before pushing onto anything there.

### 9. #2785 (remaining part): a log that does not match is deleted without a trace
- **State:** reproduced. 500 committed documents existed only in a v6 log. I put that log next to another data file and opened it: the open succeeds, the log is gone, and no copy is left. Someone who restores an older `.db` or loses the data file destroys the only copy of those commits this way.
- **Cause and code:** recovery treats a log with another salt as an invalid tail and cuts it off. `DiskService.Checksums.cs` (`FinishWalRecovery`, `DiscardWalTail`), `WalRecovery.cs`. Only a byte count in `$database` tells about it.
- **Invariants:** foreign frames are never replayed; committed frames of another generation are kept under a clear name or the open is refused; an ordinary torn tail after a crash is still cut and leaves no extra files; opening twice does not pile up copies; a crash or a full disk while keeping the copy loses neither file; read-only opens change nothing; encrypted logs stay encrypted and keep the file rights.
- **Test:** `probe 2785b`. **Base:** v6 base, because one-file Shared recovery exists only there. **Rules:** data-safety, storage-ownership.
- **Overlap:** #3230 (rights of new files). the maintainer's old draft #2923 and open #3062 work on log identity and recovery.

### 10. #1958 (remaining part): a failed Rebuild leaves the open database unusable
- **State:** reproduced with a really full disk. `Rebuild()` throws; after that `Count`, `Insert` and a second `Rebuild()` all fail with "already disposed" until the program reopens the database. The data is intact (1,600 of 1,600 after reopening).
- **Cause and code:** `Engine/Rebuild.cs` closes the engine, runs the rebuild and reopens only on success.
- **Invariants:** after a failed rebuild that kept or restored the original, the same `LiteDatabase` works again; the original error reaches the caller; it never reopens over a half-installed file (`LiveStateDataKey`, the recovery marker); if reopening fails too, both errors are visible; password and collation match the file that is live; other facades on the same file recover as well; a Dispose during the rebuild stays final (#3093); no leaked locks or temp files.
- **Test:** `probe rbfull <dir on a 19 MB tmpfs>`. **Base:** v6 base: there the call also goes through `DirectProcessHost.Maintain`. **Rules:** data-safety, storage-ownership.
- **Overlap:** #3167 (somebody else's, #3113) changes the lines right before it in the same file. Picks 5 and 7 touch `Rebuild.cs` further down.

### 11. #3047: Dispose hides a failed final checkpoint
- **State:** reproduced with an injected write error. `Dispose()` returns normally, all 3,000 documents are only in the log, and a copy of the `.db` file alone has 0 of 3,000. Nothing is lost if both files are kept.
- **Cause and code:** `LiteEngine.Close` returns its errors as a list and `Dispose` ignores it. Shared and coordinated connections drop it too; in v6 also check `DirectProcessHost` and `DirectFacadeLifetime`.
- **Decision needed from the maintainer:** the issue lists three ways: throw from `Dispose`, report elsewhere, or throw only when the files are not what a clean close promises. My advice is to report it without throwing by default, because an exception from `Dispose` hides the original one in a `using` block and breaks 5.0.21 code. Ask with a decision card before building.
- **Invariants:** every close step still runs; the failure is observable; the log is kept; a second Dispose does nothing; a normal close reports nothing; finalizer paths never throw.
- **Test:** `probe 3047` (needs a build with `-p:TestingEnabled=true`). **Base:** v6 base. **Overlap:** pick 3 (reporting of a failed checkpoint; use one way for both), #3167, #3170.

### 12. #3192 and #3199 (the same bug): one filter decides the result of another
- **State:** wrong result reproduced on dev, v6 and #3209. For a document without `Tags`, `$.Tags ALL > 1` gives false when it runs first and true when `$.Tags[*] ALL > 1` ran before it, and the other way round. The same query can return different rows depending on what ran earlier in the process.
- **Cause and code:** `BsonExpressionFactory.ConvertToEnumerable` gives both the same source text, and that text is the key in `_compiledCache` (`BsonExpression.DeferredCompilation.cs`).
- **Invariants:** the result of an expression does not depend on history; cached equals uncached; indexes store expression text, so an existing index keeps its meaning after reopening, also one made by 5.0.21; `Source` stays parseable to the same meaning; check other conversions through the same function.
- **Advice:** keep `Source` and make the cache key tell them apart. The stored index text then needs its own test.
- **Test:** `probe 3192o` and `probe 3192o x`. **Base:** dev, on top of pick 4's PR #3231 or after it, since both change the expression code. **Rules:** query-expressions, compatibility.

### 13. #3191: an index on FIRST(...) or LAST(...) rejects documents with an empty list
- **State:** reproduced for an empty and a missing list: `NullReferenceException` on insert.
- **Cause and code:** `Methods/Aggregate.cs` lines 70 and 78 return a C# null instead of `BsonValue.Null`; `IndexService.AddNode` then fails.
- **Invariants:** no expression function returns a C# null (check them all, not only these two); insert, update, upsert, creating the index and Rebuild work with such documents; the index, a full scan and `SELECT` give the same answer; unique indexes treat null as documented.
- **Test:** `probe 3191`. **Base:** dev; the file is identical in v6. **Overlap:** none. This is the smallest pick.

### 14. #2803 (remaining part): a failed rollback hides the real error
- **State:** reproduced with an injected log write error. `EnsureIndex` on duplicate values should report the duplicate key. If the rollback then fails too, the caller sees only "injected disk failure"; the duplicate key error is gone, also from inner exceptions and `Data`.
- **Cause and code:** `ExecuteInTransaction` in `Engine/Transaction.cs`. v6 already attaches the rollback error for transaction handles, but not for ordinary calls.
- **Invariants:** the first error is always reachable; the storage failure is not hidden either; the engine still stops after a storage failure; nothing of the failed statement is visible after reopening; locks are released; no change when the rollback succeeds.
- **Test:** `probe 2803` (testing build). `Issue2848_Tests` is said to pin today's behaviour; read it first. **Base:** v6 base (this method is new there).
- **Overlap:** pick 3 changes the same file. Run it after pick 3, or stack on it.

## Suggested order
9, 10, 12 and 13 can start now (12 on top of #3231). 11 needs the maintainer's decision. 14 should wait for pick 3.

## Real, but not a fix yet
- **#3043, needs a decision, serious:** I took a 5.0.21 log without a header page and put it next to another database of the same shape. dev and v6 open it without any error, and all 200 documents of that database are replaced by the other one's (`repro/foreign-headerless*.db`). 5.0.21 logs carry nothing that proves which file they belong to, and the v6 release notes list this as a known limit. Refusing every such log would also refuse real crash files, so this is a choice, not a plain fix.
- **#2450, needs a decision:** three rebuilds leave three full backup copies. Deleting backups by default would be a new behaviour.
- **#3156:** in 500 random vectors with 256 dimensions, a search for a stored vector missed it 16 times on dev and 17 on v6 (2 and 3 times with 32 dimensions). This is tuning of an approximate index, with a cost in speed.
- **#2846:** dropping a 200 MB collection takes about 0.28 s in 5.0.21, 0.52 s on dev and 0.36 s on v6 (two runs each). The 2.7 GB case was not measured.
- **#2855:** a v4 stream with `Upgrade=true` fails with a misleading checksum error. #1969 by somebody else is about this feature.
- **#2549:** `Rebuild()` on a stream does nothing, and the v6 code says that is intended.

## Look fixed
- **#3042:** by reading: cleanup now runs before the lock is released, on dev and v6. No race test run.
- **#2815, v6 only:** a read-only process next to a writing one is refused instead of reading torn pages. On dev about 6% of the reads failed (405 of 6,801).
- **#3095, v6 only:** a second Dispose returned early in 2 of 20 tries on dev and 0 of 20 on v6. The count is small, so this is an indication.
- **#3164:** both reported seeds pass 400 vector steps on dev and v6.

No issue was closed or commented on.
