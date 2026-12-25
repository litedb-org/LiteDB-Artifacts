# PR #3147 (phase 4, transaction handles), round 1: result

Base `d1492819f`, head `5f71605a3`, top `bce0a5431`, #3210 `67b60845d`.

## 1. Verdict

**Highest valid severity: high. Not clean: 1 high, 5 medium, 9 low** (critical 0).
All of them are present at the top of the stack and in #3210; #3210 changes none of them.

All eight reviewers delivered. I found no lost acknowledged commit, no write in the wrong transaction, no isolation error and no
hang; reviewer A-opus' kill runs in Direct and Shared were clean too.

Unless a finding says otherwise, I ran the evidence myself at both the top and #3210 (.NET 10, Linux x64):
- `lead/Review3147_Tests.cs` (logs `tests-top.log`, `tests-p3210.log`): 8 failed, 1 control passed.
- `lead/Review3147Api_Tests.cs` (logs `tests-api-*.log`): 7 failed, 2 controls passed.
- `lead/probe-Program.cs`: the same probes, also run on the 5.0.21 package where the API allows it.

Every non-control test in the two files states the expected behaviour and must pass after the fix.

## 2. Valid findings

### H1. HIGH: a checkpoint tried inside a handle's callback stops the whole Direct engine
- **Where:** `LiteDB/Engine/Services/TransactionGate.cs:140` (throws), reached from `LockService.TryEnterExclusive`
  (`LockService.cs:161`, #3210 `:166`); `WalIndexService.Checkpoint.cs:122` treats the refusal as a failed checkpoint and stops the engine.
- **Steps:** Direct. `handle.GetCollection("orders").Insert(lazy)`, where the lazy input (or a mapper) writes through the ordinary
  database or a second handle, for example an audit row. The nested commit that takes the log over `CHECKPOINT` starts the
  automatic checkpoint. The executing handle's read lease is in the gate, so the bounded *try* throws instead of returning false.
- **Wrong:** the nested insert throws although its row is durable (a retry writes twice); a nested handle's `Commit()` throws with
  `State == Committed`; the outer handle fails; **every later call of every `LiteDatabase` on that file in the process gets 137**
  until all are closed and reopened. It also happens with default settings (my run: at the 348th nested insert). An explicit
  `db.Checkpoint()` in the callback does the same at once.
- **Expected:** the automatic checkpoint is skipped, as it is when the thread's own `BeginTrans` holds the lease (control passes in
  v6 and 5.0.21). An explicit one is refused without stopping the engine.
- **Not affected:** Shared refuses the nested call cleanly; `Rebuild` in the callback is refused cleanly.
- **Evidence:** tests `Nested_ordinary_write_in_a_handle_call_survives_the_automatic_checkpoint`,
  `Refused_checkpoint_in_a_handle_call_leaves_the_engine_open`.
- **Fix:** in `TryEnterExclusive`, return false when an owner executing on this thread holds a read lease (next to the
  `IsReadLockHeld` check). Second barrier: do not send `TransactionWaitRefusedException` to `StopAfterCheckpointFailure`; nothing was written.
- **Found by:** A-opus, B-opus.

### M1. MEDIUM: an ordinary read inside a handle's callback fails at random while another thread queues for exclusive access
- **Where:** `TransactionGate.cs:67` (new readers queue behind a waiting writer) and `:140`.
- **Steps:** Direct. A handle's lazy input or mapper reads another collection through the database while another thread's
  checkpoint waits (10 to 100 ms), or a rebuild waits.
- **Wrong:** `TransactionWaitRefusedException`; the handle ends and its work is rolled back. My run with `CHECKPOINT` 20: 36 of 186
  handles (top) and 48 of 172 (#3210) failed; the same load with `BeginTrans` had 0 of 140. At the default 1000 it is rare.
- **Expected:** the read is admitted; the waiting writer cannot enter before the outer handle ends anyway.
- **Evidence:** `Nested_ordinary_read_in_a_handle_call_is_admitted_past_a_queued_exclusive_waiter` (deterministic).
- **Fix:** in `TryEnterReadLock`, pass a *waiting* (not an active) writer when an owner executing on this thread holds a read lease.
- **Found by:** A-opus, B-opus.

### M2. MEDIUM: the wait budget of a call on one database also limits nested calls on another database
- **Where:** `LiteDB/Engine/Services/TransactionWaitBudget.cs:37`; opened by every ordinary Shared call
  (`SharedEngine.Calls.cs:73`, #3210 `:75`) and every handle call.
- **Steps:** A Shared with `Timeout` 1 s, B Direct with `Timeout` 60 s. `a.Insert(source)`, where `source` writes to B while B's
  collection is busy for 2.5 s.
- **Wrong:** 120 on B after A's 1 s; the insert into A is lost too. All waits on B add up against A's one budget, so with defaults a
  long copy fails after 60 s of waiting in total. 5.0.21 finishes; so does v6 with A Direct and no handle. No handle is needed for this.
- **Expected:** B uses its own `TIMEOUT`.
- **Evidence:** `A_nested_call_on_another_database_uses_its_own_timeout` (the Direct row is a control); probe `d1`, also on 5.0.21.
  The adding-up part is D-opus' run at the head.
- **Fix:** tie the budget to its database and join the outer one only for the same database.
- **Found by:** D-opus.

### M3. MEDIUM: `Rollback()` in a `catch` block replaces the original error
- **Where:** `LiteDB/Client/Transactions/LiteTransaction.cs:393` (`Rollback` calls `Enter()`), throw at `:84`.
- **Steps:** `try { tx.GetCollection("o").Insert(duplicate); tx.Commit(); } catch { tx.Rollback(); throw; }`.
- **Wrong:** the failed statement already ended the handle, so `Rollback` throws `InvalidOperationException` ("has completed ...") and
  the caller never sees error 110. The legacy pattern keeps 110 (control). `docs/explicit-transactions.md` gives the opposite rule
  for `Rollback`, and `transaction-handles.md` advises calling `Rollback` after an error.
- **Fix:** return quietly when `State` is `Failed` or `RolledBack`; keep throwing for `Committed` and `Indeterminate`.
  `TransactionHandleBinding_Tests.cs:41` and similar assertions must be checked against that rule.
- **Evidence:** `Rollback_in_a_catch_block_keeps_the_original_error` (Direct, Shared).
- **Found by:** C-opus.

### M4. MEDIUM: a lazy query of the handle as input to its own write fails and discards the transaction
- **Where:** `LiteTransaction.cs:82` (refusal) and `:218` (ends the handle); `TransactionEnumerable` calls `Run` for each step.
- **Steps:** `tx.GetCollection("b").Insert(tx.GetCollection("a").FindAll())`.
- **Wrong:** "Overlapping or reentrant transaction handle use is not supported", `State == Failed`, earlier writes gone. One thread,
  no user callback. With `BeginTrans` it works (control). The docs reject "callback reentrant calls", but do not say that a query
  result counts, and the migration guide tells users to get every query from the handle.
- **Fix:** let the handle's own enumerators run nested on the thread that already executes its call (`Dispatch` instead of `Run`).
  At least: name `ToList()` in the message and the guide, and do not end the handle for it.
- **Evidence:** `A_lazy_query_of_the_handle_is_a_valid_input_of_its_write` (Direct, Shared).
- **Found by:** C-opus.

### M5. MEDIUM: ordinary Shared calls now fail with 120 after `TIMEOUT` where 5.0.21 waited, and the migration guide does not say so
- **Where:** `SharedEngine.Calls.cs:73` (#3210 `:75`), `SharedMutexOwner`; missing in `docs/migration-v6.md` and `docs/release-notes.md`.
- **Steps:** 5.0.21 API only. Connection X holds `BeginTrans` for 5 s; connection Y, `Timeout` 2 s, inserts.
- **Wrong:** v6: 120 after 2 s, row not written. 5.0.21: waits 5 s, row written (probe `f4` on all three). With the default this needs a
  holder of more than 60 s, such as an import. This PR introduced the limit (diff of `SharedMutexOwner.cs`).
- **Expected:** the limit itself looks intended; it needs a row under the behaviour changes and a release note.
- **Severity:** B-opus said medium, D-opus low. I keep medium: unchanged code loses a write that used to succeed, which is what the
  migration guide exists for.
- **Fix:** document it: Shared calls wait at most `TIMEOUT`, then 120; raise `Timeout` or retry.
- **Found by:** B-opus, D-opus.

### L1. LOW: collections of a disposed `LiteDatabase(engine, disposeOnClose: false)` throw 137
- `LiteDB/Engine/UnboundEngine.cs:19`. A lazy `FindAll()` returned from a short-lived facade, or a kept collection, says "This engine
  instance already disposed" although the engine is open. 5.0.21 works (probe `d2`). Not in the migration guide.
- Fix: refuse only handle calls when the engine is caller-owned; otherwise document it and throw an error that names the database.
- Evidence: `Collection_of_a_disposed_facade_over_a_caller_owned_engine_still_works`. Found by: C-opus, D-opus.

### L2. LOW: Shared `BeginTransaction()` inside a running call of the same connection waits the full `TIMEOUT` for itself
- `LiteDB/Client/Shared/SharedEngine.Handles.cs:47`. In a lazy input it blocks (60 s by default), then 120, and other writers wait
  meanwhile. Direct refuses at once with 141. The docs say callbacks cannot wait for ownership they depend on.
- Fix: refuse at once in `BeginHandle` when `RetainsOwnershipOnCurrentThread()` is true.
- Evidence: `Shared_begin_inside_a_running_call_of_the_same_connection_is_refused_at_once`. Found by: B-opus.

### L3. LOW: `$cols` and `$indexes` of a handle leave out collections and indexes that the handle created
- `LiteDB/Engine/SystemCollections/SysCols.cs:13`, `SysIndexes.cs:16` (#3210 `:13`) list only the committed header, while
  `tx.GetCollectionNames()` shows the new collection.
- Both reviewers said medium. I set low: 5.0.21 has the same code for `BeginTrans`, only these two diagnostic queries are affected, and
  the handle's own API gives the right names.
- Fix: use the union that `GetTransactionCollectionNames` already builds.
- Evidence: `Handle_metadata_shows_its_own_new_collection` (Direct), probe `meta` (Direct, Shared). Found by: A-sol, C-sol.

### L4. LOW: a client-side error in a read, such as `First()` with no rows, ends the handle and drops its writes
- `LiteTransaction.cs:218`. With `BeginTrans` the transaction stays open. The docs speak only of "statement errors".
- Fix: keep the handle when the call wrote nothing and the engine transaction is intact, or document it and let the later message
  name the cause.
- Evidence: `An_empty_First_does_not_end_the_handle`; `FindById(null)` is C-opus' run. Found by: C-opus.

### L5. LOW (docs): four statements to correct
- `docs/transaction-handles.md:106`, `docs/migration-v6.md:376`: "Other writers wait". In Shared **every** ordinary call waits,
  reads included, also `db.GetCollection(...)` on the handle's own thread: 60 s, then 120 (probe `f3`; Direct returns at once).
  B-opus said medium; I set low, because the exclusion is decision Q2 and only the text is wrong. Worth a warning in the guide: a
  forgotten `db` read inside a migrated block stalls for a minute.
- `docs/migration-v6.md:448`: "or enumerate it to its end". A reader read to its end still blocks `Commit`
  (`A_reader_read_to_its_end_does_not_block_commit`); it must be disposed.
- `docs/explicit-transactions.md:22-23`: the handle API is still called "future work".
- `docs/transaction-handles.md:168`: names `TransactionCapabilityException`, which is internal; users can catch `NotSupportedException`.
- Found by: A-opus, B-opus, C-opus.

### L6. LOW: error 141 blames "another LiteDB facade" when the same database holds the `BeginTrans`
- `LiteDB/Utils/LiteException.cs:286`. Typical halfway through a migration. Fix: a separate text for this case.
- Evidence: `Begin_behind_the_own_legacy_transaction_does_not_blame_another_facade`. Found by: C-opus.

### L7. LOW (test): the test for a reentered Dispose never reenters Dispose
- `LiteDB.Tests/Engine/EngineDisposeElection_Tests.cs:63`. `LiteEngine.Dispose` first runs `DrainHandleCalls`, which ends the idle
  handle, so the hook in `DisposeOwner` has no transaction to run for; `reentered` is only passed to `GC.KeepAlive`.
- I traced it at the top and #3210; D-opus counted 0 hook calls at the head and saw the guard itself work with `BeginTrans`.
- Fix: use a legacy transaction on the disposing thread and assert `reentered`. Found by: D-opus.

### L8. LOW (evidence): safety contracts carry sentences that the named tests do not prove
- `.github/safety/contracts.json:36`, `:58` and the groups around them. Two samples read: `Every_public_engine_member_is_classified`
  (compares member names) is listed for "native ownership recovery"; `Live_database_retains_abandoned_handle_until_explicit_close`
  for "process-kill schedules ... indexed queries, bound-reader lifetime" and has none of these. I did not recheck D-opus' other examples.
- Fix: one true sentence per test; remove entries that do not belong. Found by: D-opus.

### L9. LOW (test): the "handoff progress" tests test only their own helper
- `LiteDB.Tests/Engine/TransactionHandoffProgress.cs` is used only by `TransactionHandleHandoffProgress_Tests`, which calls no LiteDB
  code, but the inventory and coverage ledger count it as qualification.
- Fix: port the contended handoff test that needs it, or delete both and correct the entries. Found by: D-opus.

## 3. Already gone at the top
- `BeginTrans` on a read-only connection threw at the head; the top returns true, as 5.0.21 did (D-37).
- 5.0.21 `ILiteRepository` implementations needed new members, and `BsonMapper.Global` was cloned on open; both fixed (D-35).
- `ILiteTransaction.GetCollectionNames` had no test at the head; the top has one.

## Known
None of the findings matches or adds to an item on the known list.

## Rejected (2)
- B-sol, high, "undisposed `LiteDatabase` never releases an engine without native admission": at the top every file database gets a
  process host with a finalizer, also without admission (`DirectProcessHost.Attach`). At the head the unreachable engine's
  file handles are released by their own finalizers, as in 5.0.21, whose `LiteDatabase` finalizer did nothing either.
- D-sol, medium, "file-replacement test passes for unrelated reasons": the proof it asks for exists in
  `TransactionHandleReviewSafety_Tests.Actual_shared_maintenance_waits_for_handle_then_rekeys_successfully`: open facades, error 120
  while the handle is active, successful rekey after commit. The criticised test claims only that admission is refused.

## 4. Not read, not checked
- Platforms: everything ran on Linux x64, .NET 10 (some reviewer runs on .NET 8). No Windows, macOS, ARM64, .NET Framework,
  `netstandard2.0` consumer or Native AOT run.
- Power loss, disk full and I/O errors during a handle's commit: only read. The kill runs were A-opus' own, at the top and #3210, not
  the head; I did not repeat them. No encrypted files, rebuild or drop during them.
- `docs/transaction-handles/source-inventory.*` and `transaction-handle-port-inventory.json` were only searched.
- B-sol and D-sol ran no .NET test (locks busy, or packages not restored); those areas rest mainly on B-opus and D-opus.
- The stack above this PR was checked only for these findings, not reviewed as a whole.
