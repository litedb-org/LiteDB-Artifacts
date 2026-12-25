# PR #3147 focus C review

**Result: 1 medium finding; 0 critical, 0 high, 0 low.** Reproduced in Direct and Shared mode at all three revisions.

Head 5f71605a3b3be6efafde14a59b419d86af685556; base d1492819fb35e01df38422fbe9a15b3159decb63. Findings are checked against bce0a54311c34aaa993d814577a725a2c11b23b6 and 67b60845d4116bdd08e2194ad10d7855cb9fad34.

## Finding 1: Handle metadata queries omit collections and indexes created by the same handle

Severity: medium. Confidence: reproduced on the PR head and both later heads (.NET 8, Linux), in Direct and Shared mode (six revision/mode cases).

Where at head: `LiteDB/Client/Transactions/LiteTransaction.cs:290` (advertises/supports `$cols` and `$indexes`), `LiteDB/Engine/SystemCollections/SysCols.cs:13`, `LiteDB/Engine/SystemCollections/SysIndexes.cs:16`. At top bce0a543 the same locations remain; at #3210 67b60845, `SysCols.cs:13` and `SysIndexes.cs:13` retain the header-only enumeration (SysIndexes takes an explicit transaction there). The enabling handle dispatch is `LiteTransaction.cs:289` at all three revisions; the documentation promise is `docs/transaction-handles.md:161` at the PR head.

Steps: begin a handle, insert into a previously nonexistent `brandnew` collection and create its `value` index. `transaction.GetCollectionNames()` includes `brandnew`, and its bound ordinary reads see the row. But `transaction.GetCollection("$cols").Count("name = 'brandnew'")` and `transaction.GetCollection("$indexes").Count("collection = 'brandnew' AND name = 'value'")` return zero. After commit the index appears. Expected: supported transaction-bound metadata sees this transaction's own collection and index, consistent with the new collection-name API and documented bound collection metadata.

Trace: collection creation registers `_transPages.Commit += h => h.InsertCollection(...)` (`CollectionService.cs:69`), so the header lacks the collection until commit. Both system inputs enumerate `_header.GetCollections()` exclusively; SysIndexes therefore never reaches its transaction-aware snapshot lookup for the new collection. `GetTransactionCollectionNames` already unions header names with transaction snapshots, but the system inputs do not use it.

Evidence: `flock -o /tmp/litedb-proto/reviews/stack/build-1.lock nice -n 10 dotnet run --project artifacts_temp/review-c/review-c.csproj -c Release -p:TargetFrameworks=net8.0 -p:TestingEnabled=true`, exit 0. This is a diagnostic program, not a passing regression assertion. [Raw head output](/tmp/litedb-proto/reviews/stack/round-1/pr-3147/C-sol-head.log), [source](/tmp/litedb-proto/reviews/stack/round-1/pr-3147/C-sol-repro.cs). For **each** mode it prints:

```text
names=brandnew
cols=0
indexes=0
into=1
copied=1
committedIndexes=1
```

The same command was rerun after detached checkout of bce0a54311c34aaa993d814577a725a2c11b23b6 and 67b60845d4116bdd08e2194ad10d7855cb9fad34, under a single shared-lock batch; both runs exited 0 with identical output: [top log](/tmp/litedb-proto/reviews/stack/round-1/pr-3147/C-sol-bce0a54311c34aaa993d814577a725a2c11b23b6.log), [#3210 log](/tmp/litedb-proto/reviews/stack/round-1/pr-3147/C-sol-67b60845d4116bdd08e2194ad10d7855cb9fad34.log). The worktree was restored to the assigned PR head.

The latter three lines are positive controls: handle-bound `Into` reads the new collection and writes another collection successfully, and committed index metadata is observable.

Proposed fix: enumerate a transaction-aware union of committed collection names and this transaction's created collections for both supported system inputs. Add coverage for newly created collections as well as the existing-collection case in `TransactionHandleFeatureCoverage_Tests`.

## Already gone at the top

- The head rejects legacy `BeginTrans()` on a read-only filename connection (`Engine/Engine/Transaction.cs:29`); the top and #3210 remove that guard and restore read-only legacy transactions (D-37).
- Pre-existing source-compatibility breaks at this head for v5.0.21 `ILiteRepository` implementations (required bulk overloads and `SingleOrDefaultById`) are corrected at both later heads by optional/default members and extensions (D-35).
- The head clones `BsonMapper.Global` on open, ignoring later global registrations; both later heads use Global itself (D-35).

## Coverage and limits

Read the reviewer brief and agent rules; development/workflow/validation rules; the PR file list and production changes around the public database API, transaction wrappers, dispatch, context, completion, logical locks, Direct host lifecycle and Shared ownership/admission; compatibility fixtures/scripts/workflow and selected binding, feature, Include, dispatch and legacy tests. Read transaction handle docs, lifetime and source-port disposition, related release notes, and the later-head migration guide and v6 decisions. Checked retained finding paths at both later commits using the object store. The bulk safety registries, generated inventory JSON and all added test bodies were not individually audited; this is a focus-C review, not independent power-loss/corruption qualification. No hosted CI, full suite, other OS, CLR Framework, netstandard2.0 runtime consumer or net10.0 execution was performed. No external actions were taken.

All build `bin`/`obj` directories created for this review were removed after execution. Reproduction source is retained under `artifacts_temp/review-c/Program.cs` in this worktree and copied beside this report. Build execution is serialized with the required shared flock and `nice -n 10`. The initial slot was blocked by a different task's nested acquisition of the same lock (lslocks showed holder 2176280 and its waiting child 2176393); only this review's own queued flock process was cancelled, and the run was requeued on slot 1.
