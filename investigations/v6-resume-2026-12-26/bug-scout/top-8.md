# LiteDB bug scout, 2026-12-25

Checked against `dev` d88022ca3 and the joined v6 branch `v6/wip-storage-join` 368bb8f9a (fork JKamsker/LiteDB).
"Reproduced" means I ran it, in Release on Linux x64, .NET 10, Direct mode unless noted. "Likely" means from reading code or the issue.
Not run: Windows, macOS, .NET Framework, Shared mode for picks 1 to 8, encrypted files.

Repro programs and small damaged files are in `repro/`. `Probe.cs` is a console program that references a built `LiteDB.dll`;
run it as `probe <issue number>` (e.g. `probe 3195`), `probe nest`, `probe corrupt repro/a.db 1 250`, `probe full <dir on a 12 MB tmpfs>`,
or `probe open <copy of a file> [upgrade|auto|ro|drop]`. Always open a copy.

## Rules for every fix
- Read `AGENTS.md`, `docs/rules/data-safety.md`, `validation.md`, `safety-evidence.md` and the topic rule named below.
- Red test first on the base branch, then the fix. Prove each listed invariant with a test, and test Direct, Shared and encrypted where storage is touched.
- The maintainer's loop: 4 reviewers, 1 fixer, repeat until nothing above low is left; fix lows too. No merge without the maintainer's go.
- Base: `dev`, except pick 3. The code of the other picks is the same or nearly the same in v6, so the work on #3232 takes them with its update from dev.

## Top 8

### 1. #2981: an accepted insert can make a collection unreadable
- **State:** reproduced on dev and v6. A document with 255 or more nested wrappers is stored and checkpointed. Any read that reaches it throws 999 and stops the engine for everything. `Rebuild()` in the same session fails too. Reopening with `AutoRebuild=true` recovers the other documents (50 of 50 in my test) but drops that one into `_rebuild_errors`.
- **New, not in the issue:** 5.0.21 writes and reads a document with 300 levels. dev and v6 cannot open that 5.0.21 file at all, not even with `AutoRebuild=true` (`repro/deep.db`). So this also blocks upgrades.
- **Cause and code:** the reader limits depth (`BufferReader.MAX_BSON_NESTING_DEPTH` = 256, `BorrowedDocumentReader`); the writers do not (`BufferWriter`, `CompactDocumentWriter`, insert and update paths).
- **Invariants:** what is acknowledged can be read back; a refused document changes nothing and leaves the engine and transaction usable; a refusal is not error 999; 5.0.21 files stay readable or are salvaged; insert, update, upsert, bulk and SQL agree on one limit; 200 wrappers keep working.
- **Open design point:** how to read deeper 5.0.21 documents without a stack overflow. Refusing new writes alone does not fix the upgrade.
- **Base:** dev. **Overlap:** pick 8 (same "validate before writing" step). #3209 changes `CompactDocumentWriter` and `BufferReader`.

### 2. #3195: deleting later rows inside a loop stops the engine or skips rows
- **State:** both programs of the issue reproduced on dev and v6. The first ends in 999 and loses the transaction; the second returns `1 2 3 100` and silently skips rows 5 to 10. #3196 and #3200 (merged) did not fix it.
- **Cause and code:** a query in a transaction that already wrote uses the live write snapshot and remembers only the address of the next node. `TransactionService.CreateSnapshot`, `IndexService.FindAll`, `IndexRange`, `QueryExecutor`, `BasePipe.OrderBy`.
- **Invariants:** each row that existed at the start and still exists is returned once; no engine stop and no damage mark; same answer with and without a transaction, sorted, descending, by index range, INCLUDE, `ForUpdate`; loops end; bounded memory for loops that do not write; the fixes of #3194, #3197 and #2480 keep holding.
- **Base:** dev; `QueryExecutor` differs in v6 (128 lines added), so expect a manual join. **Rules:** storage-ownership, query-execution. **Overlap:** none in the top 8; #3209 rewrites parts of the query pipeline.

### 3. #2821 (remaining part): a committed insert is reported as failed
- **State:** reproduced on dev and v6 with a really full disk. The insert that triggers the automatic checkpoint throws `IOException`; after reopening, that document is there. A retry creates a duplicate.
- **Cause and code:** the automatic checkpoint runs inside the write call after the commit is durable. dev: `Engine/Transaction.cs:169`. v6: `CheckpointAfterCommit` in the same file, and `WalIndexService.Checkpoint.cs`.
- **Invariants:** a commit that is durable is reported as committed; a commit that is not durable is never reported as committed; the WAL stays complete until a checkpoint succeeded; no write or sync goes through failed handles; the failure stays visible (next call or diagnostics); explicit `Checkpoint()` still throws; disk full, I/O error and failed sync, Direct, Shared and grouped commit.
- **Base:** `v6/review-fixes` (fork), because v6 rewrote this code (Transaction.cs +149, checkpoint +173 lines) and already treats an interrupted checkpoint as a successful commit. A dev version would be written twice. Coordinate with the work on #3232 before pushing. `CheckpointDataWriteFailure_Tests` pins that the engine stops; read it first.
- **Overlap:** none in the top 8. #3062 and #3063 (open, September) touch the failure policy.

### 4. #3198: a filter with nested OR and AND kills the process
- **State:** reproduced on dev and v6 (stack overflow, cannot be caught). 5.0.21 answers 2, so it is a regression.
- **Cause and code:** a predicate rebuilt by the optimizer is compiled under the text of its operand and finds itself in the cache. `BsonExpression.CompileScalarWhenNeeded`, `QueryOptimization*`.
- **Existing fix:** commit `760c2b7a` in draft #3209 fixes it (I ran it: the count is 2), but #3209 is a large performance PR that comes last in the stack. Carry over only the part where a rebuilt predicate takes over its operands' functions.
- **Invariants:** no expression can call itself; rebuilt filter equals the original for every shape (compare with an independent evaluation); parameters of one caller never leak into another; cached and uncached agree.
- **Base:** dev. **Rules:** query-expressions. **Overlap:** #3209, #3192/#3199 (same cache, different bug).

### 5. #2953: damaged 5.x files throw raw .NET exceptions, so AutoRebuild never starts
- **State:** reproduced on dev and v6. I flipped one bit in 250 copies of a 5.0.21 file: 65 copies did not open. 48 of them failed with a proper LiteDB error and `AutoRebuild` opened all 48. 17 failed with `DecoderFallbackException`, `NotImplementedException`, `InvalidCastException` or `NotSupportedException`, and `AutoRebuild` opened none of them.
- **Cause and code:** decoders without type, bounds or text checks: `BufferSliceExtensions.ReadIndexKey`, BSON string and element readers, page casts in `IndexService` and `Snapshot`. Only error 999 starts recovery.
- **Include #2854:** a circular page list makes `DropCollection` fail with `InvalidCastException` (reproduced on both, `repro/cyc.db`). Same classification problem, in `SnapShot.cs` and `Snapshot.Storage.cs`.
- **Invariants:** damage gives one stable corruption error; every walk is bounded; the source file is not changed by a refused open; AutoRebuild keeps every readable document and reports the rest; a healthy file is never called damaged; an I/O error or caller mistake is not classified as damage.
- **Base:** dev. **Rules:** data-safety, compatibility. **Overlap:** #3204 changes `ReadIndexKey`; #3057 (open) changes opening recovery. Shares the error class with pick 6.

### 6. #2826: upgrading a v3/v4 file with a broken page link crashes or eats all memory
- **State:** reproduced on dev and v6 with files made by 4.1.4 and one patched link. A link past the end gives `NullReferenceException`; a link to itself gives `OutOfMemoryException` (heap capped at 3 GB).
- **Cause and code:** `FileReaderV7.ReadExtendData` has no cycle or length limit; `ReadPage` returns null past the end and callers do not check.
- **Invariants:** bounded time and memory for any input; one bad document does not end the upgrade; every readable document arrives and each loss is reported; the source file stays byte for byte; a failed upgrade leaves no temp files and can be repeated; encrypted v4 files too.
- **Base:** dev; `FileReaderV7.cs` is identical in v6. **Rules:** compatibility, data-safety. **Overlap:** strong with pick 7.

### 7. #2823: one duplicate key makes a v4 file impossible to upgrade
- **State:** reproduced on dev and v6 with keys that differ only in case (`azAZ09`, `azaz09`). Exact duplicates, as in the file of #2405, not run by me; the issue reports them on dev.
- **Cause and code:** `LiteEngine.RebuildContent` (`Engine/Rebuild.cs`) inserts every document and stops at the first duplicate; `RebuildService` gives `FileReaderV7` no place to report errors.
- **Invariants:** no document disappears silently: the rejected copy is kept or reported in `_rebuild_errors`; which copy wins is fixed and documented; file chunks (`_chunks`) stay consistent; unique secondary indexes handled the same way; the source stays intact; the normal v5 rebuild behaves as before.
- **Base:** dev. **Overlap:** pick 6 uses the same error reporting. Let 6 add the reporting to the v7 reader and stack 7 on it, or run them one after the other. #2919 (open) contains a parked test for this issue.

### 8. #3193: one oversized vector stops the engine
- **State:** reproduced on dev and v6, as a direct field and in an array. The insert is refused with 999, then every valid insert fails until reopening. Committed data is intact.
- **Cause and code:** the length is checked with `ENSURE` while writing: `BufferWriter.cs:305`, `CompactDocumentWriter.cs:120`.
- **Invariants:** the document is refused before the engine writes, at any depth, for insert, update, upsert and bulk; engine and open transaction behave as after any other invalid document; no damage mark; 65,535 values still work and read back.
- **Base:** dev. **Rules:** mapping-serialization. **Overlap:** pick 1, same place. Whoever is second should reuse the first one's check. #3204 is about vectors in ordinary indexes, a different fault.

## Next in line
- **#3191** (reproduced on both): an index on `FIRST(...)`/`LAST(...)` throws `NullReferenceException` for an empty list. Small fix in `Aggregate.cs`. First reserve.
- **#3192/#3199:** two `ALL` filters share one cache entry. The shared text is visible on both branches; I did not confirm a wrong result there. Needs a decision about stored index texts.
- **#2815**, **#2803**, **#3047**, **#3042:** still open by their latest notes; not run by me.

## Left out because an open PR of somebody else covers them
| Issue | PR | What I saw |
|---|---|---|
| #3190 vector key in an ordinary index | #3204 | still blocks the collection on dev and v6, so this review matters before 6.0 |
| #3050 sort scratch file error stops the engine | #3171 | still on dev and v6 |
| #3101 FOR UPDATE reader disposed on another thread | #3168 | on dev only; v6 already works |
| #3113 / #3100 / #3096 / #3097 / #3150 | #3167 / #3169 / #3170 / #3122 / #3151 | not run |

None of these is in the top 8. #3112 (Windows, scratch file kept) is mentioned in #3122, but whether it is covered was not checked.

## Look fixed
**Already on dev (and v6), by my runs**
- #2922: the `GROUP BY` projection no longer changes the caller's parameters. `HAVING` not run.
- #2785, main case: a foreign 5.0.21 log is refused with error 103 instead of replayed. The part about keeping a mismatching v6 log was not checked.
- #3022, partly: a 5.0.21 file with one index key out of order opens writable and all 600 documents are read. dev still refuses it read-only with code 0; v6 opens it. The original file of #1603 was not run, and the maintainer's #3057 is still open for it.

**Only in v6, still broken on dev**
- By my runs: #3205 (`$dump`), #3218 (interrupted waiter), #3093 (Dispose during Rebuild), #3073 (now refused with error 141), #3101, #3010 (150 disposals under load: no internal errors in v6, 21 on dev).
- By commit or PR text only: #3212, #3223, #3011.

No issue was closed or commented on.
