# PR #3147, focus D (diff in file order, ordinary calls, tests, evidence, CI) - opus

Head 5f71605a3, base d1492819f. Top = bce0a5431. #3210 = 67b60845d.
Findings: 0 critical, 0 high, 1 medium, 5 low.

## 1. TIMEOUT budget of an outer call also limits calls on another database (medium)

Place: `LiteDB/Engine/Services/TransactionWaitBudget.cs:36` (`_budget = _previous?._budget ?? this`), used by
`LiteDB/Engine/Services/LockService.cs:65,99,131`; opened by `LiteDB/Client/Shared/SharedEngine.Calls.cs:71`
(every ordinary Shared call) and `LiteDB/Engine/TransactionContext.cs:55` (every handle call).
Top and #3210: still there. `TransactionWaitBudget.cs:37`, same three `LockService` uses (#3210: 69, 104, 136),
`SharedEngine.Calls.cs:73` (#3210: 75). The new `isolated` flag there is only used by Shared linger.

The budget is one thread-static value with no link to a database. A call on database B made inside the lazy input
(or mapper, or read transform) of a call on database A uses A's TIMEOUT and not its own, and all waits add up.

Steps (copy from or to a second file):
1. `a` is a Shared connection, `a.Timeout = 1 s`. `b` is a Direct database on another file, `b.Timeout = 60 s`.
2. Another thread holds a transaction on `b.rows` for 2.5 s.
3. `a.GetCollection("copy").Insert(Source())`, where `Source()` does `b.GetCollection("rows").Insert(...)`.

Wrong result: the write to B fails after 1 s with error 120 and the whole insert into A is lost.
Expected: B waits up to its own 60 s, as in 5.0.21 and as it does when A is a Direct connection.

Evidence (temporary test at head, net10.0, Linux):
```
direct: 2516 ms, no error                                  (A Direct, control)
shared: 1008 ms, LiteException 120 Collection 'rows' lock timeout ... after 00:00:01
handle: 1008 ms, LiteException 120 Collection 'rows' lock timeout ... after 00:00:01
```
The waits add up as well: five separate waits of 400 ms on B in one insert into A (A TIMEOUT 1 s, B default 60 s):
Direct A finishes all five, Shared A fails with 120. With default settings the same happens when a long copy has
waited 60 s in total, however short each wait was. By the same code a B with a short TIMEOUT waits as long as A allows
(traced, not run). Without contention the budget is not used up (checked: 12 s of nested Shared calls).

`docs/transaction-handles.md` says one budget covers "local admission, native ownership and later nested lock waits";
it does not say that this crosses databases.

Confidence: reproduced at head, traced at the top and in #3210.
Fix: tie the budget to its database (host or Shared engine) and join the outer budget only for the same database;
otherwise start a new one with the inner database's TIMEOUT.

## 2. A collection of a disposed `LiteDatabase` over a caller-owned engine now throws "engine instance already disposed" (low)

Place: `LiteDB/Engine/UnboundEngine.cs:19`. Same line at the top and in #3210.

Steps:
```
using var engine = new LiteEngine(file);
IEnumerable<BsonDocument> rows;
using (var db = new LiteDatabase(engine, disposeOnClose: false)) rows = db.GetCollection("rows").FindAll();
rows.Count();
```
Wrong result: `LiteException` 137 "This engine instance already disposed.", although the engine is open. The same for
writes through a collection that was taken from `db`, and for a caller-owned `SharedEngine`.
Expected: it works, as in 5.0.21, where Dispose with `disposeOnClose:false` did nothing to collections; or the change is
in the release notes and the migration guide with a message that names the database. Neither mentions it at the top;
only `docs/transaction-handles/lifetime.md` says that close refuses ordinary calls. A helper that returns a lazy result
from a short-lived facade compiles without a warning and fails at run time.

Evidence: temporary test at head, Direct and Shared:
`insert: 137 This engine instance already disposed. / FindAll: 137 This engine instance already disposed.`
Confidence: reproduced at head, traced at the top and in #3210.
Fix: with `disposeOnClose:false` refuse only handle calls after close and let ordinary calls through. Otherwise throw
`ObjectDisposedException(nameof(LiteDatabase))` and document it.

## 3. The test for a reentered Dispose never reenters Dispose (low)

Place: `LiteDB.Tests/Engine/EngineDisposeElection_Tests.cs:63`,
`Dispose_reentered_on_the_disposing_thread_returns_without_waiting_for_itself`. Unchanged at the top and in #3210.

The nested `engine.Dispose()` is in the hook `BeforeOwnerTransactionCleanup`, which only runs in
`TransactionMonitor.DisposeOwner` (`TransactionMonitor.cs:85`). `LiteEngine.Dispose` first calls `DrainHandleCalls`,
which rolls back and removes the idle handle, so `DisposeOwner` finds no transaction and the hook is not called.
The test sets `reentered` but does not assert it; it only passes it to `GC.KeepAlive`. So it stays green without the
same-thread check in `DisposeElection.TryEnter`, which is what it claims to test.

Evidence: the same setup with a counter in the hook gives `hits 0`. With a legacy transaction (`BeginTrans` on the
disposing thread) in place of the handle the hook runs once and the nested Dispose returns, so the product guard works.
Confidence: reproduced at head; traced at the top and in #3210 (the drain still comes first).
Fix: use a legacy transaction on the disposing thread and assert `reentered`.

## 4. Safety contracts name tests that cannot prove the claim (low)

Place: `.github/safety/contracts.json:36`, `:58`, `:559`, `:1319` and the entries around them.
Top and #3210: lines 36, 58, 559, 1329.

One sentence was copied to whole groups of tests. The named tests exist, but many do not check what `proves` says:
- `durable-ack` ("Acknowledged durable transactions survive") lists `Every_public_engine_member_is_classified`, with
  "maintenance exclusion and native ownership recovery" under the model `exception`. The test only compares method names
  by reflection; it opens no database. 17 other tests have the same sentence.
- The same sentence ends with "legacy cases execute on fallback runtimes", but most entries name only the `Mapped_...`
  method, which is skipped where one-file mode is not available. The legacy methods are not listed there.
- `durable-ack` and `reader-snapshot` ("Readers retain their admitted snapshot across writes") list
  `Live_database_retains_abandoned_handle_until_explicit_close`,
  `Close_cancels_Direct_begin_behind_exclusive_admission_without_waiting_on_its_owner` and nine more close tests with
  "preserve committed rows, indexed queries, bound-reader lifetime". These two have no reader and no index.
- `shared-one-file` lists `Shared_private_storage_cannot_claim_persistent_handle_commits` for "preserve ownership,
  indexed committed rows and subsequent progress". The test only expects `NotSupportedException`.

Result: the gate counts this evidence, and a reader cannot see which part of the claim is really tested.
Confidence: traced (each named test read against its sentence).
Fix: one accurate sentence per test, and remove the entries that do not belong to the contract.

## 5. The "handoff progress" tests test only their own helper (low)

Place: `LiteDB.Tests/Engine/TransactionHandleHandoffProgress_Tests.cs:7`,
`LiteDB.Tests/Engine/TransactionHandoffProgress.cs:7`. Same at the top and in #3210.

`TransactionHandoffProgress` is a watchdog for a stress test with several workers. No such test uses it here: the only
references are its own four tests, which pass numbers to it and call no LiteDB code. Still,
`docs/transaction-handles/source-inventory.json` (from line 1196) records them as "ported onto logical process-host
ownership", and `.github/safety/coverage-ledger.json:92` (top: 232) counts "ported progress tests" as added qualification.
Expected: a contended handoff test that uses the helper, or no claim.
Confidence: traced (`git grep` at all three commits).
Fix: port the stress test that used the helper, or delete the helper and its tests and correct the two entries.

## 6. Ordinary Shared calls now fail after TIMEOUT behind another writer; the upgrade docs do not say so (low)

Place: `LiteDB/Client/Shared/SharedEngine.Calls.cs:71`; docs at the top: `docs/migration-v6.md` (372, 584) and
`docs/release-notes.md`. Top: `SharedEngine.Calls.cs:73`; #3210: 75.

Steps: one Shared connection keeps a `BeginTrans` transaction open longer than TIMEOUT (default 60 s), for example an
import. Another connection does a plain `Insert`.
Result: error 120 after TIMEOUT. In 5.0.21 and in phase 3 the call waited for the mutex without a limit and succeeded.
The limit itself looks intended (`SharedWaitGuards_Tests` asserts it, and D-37 counts every mutex wait), so this is only
about the docs. The migration guide says that writers wait according to TIMEOUT, but only under handles, and lists 120 in
the error table. Nothing tells a user without handles that Shared calls which used to wait can now fail.

Evidence: temporary test with TIMEOUT 1 s and a 3 s holder:
`oneFile=True: 1002 ms 120 Database lock timeout ...`, `oneFile=False: 1006 ms 120 Database lock timeout ...`
Confidence: reproduced at head; docs read at the top.
Fix: one row in the behaviour changes of the migration guide: Shared calls now obey TIMEOUT; raise it or retry on 120.

## Already gone at the top

- `ILiteTransaction.GetCollectionNames` had no test at all at head, although `.github/safety/markers.json:1116` calls it
  exercised. The top has `ReachabilityGap_Tests` and a fuzz check. It gives the right names at head (checked, Direct and
  Shared).

## Checked without a finding

- Ten rows for Shared that the tests leave out (`shared` is a parameter but only `false` is used) in
  `TransactionHandleBoundDisposeRace_Tests`, `TransactionHandleCommitPrecondition_Tests`,
  `TransactionHandleInclude_Tests` and `TransactionHandle_Tests.Cursors_block_commit...`: I ran them with `true`, all
  passed. The missing rows hide no defect.
- `TransactionHandleGroupCommit_Tests`: the no-op follower does have to wait; the row with a failing second sync would
  fail otherwise.

## What was read

- The complete product diff: `LiteDB/Client/{Database,Direct,Shared,Transactions,Vector}` and `LiteDB/Engine`; also the
  full `DirectProcessHost`, `TransactionMonitor`, `TransactionRegistry`, `TransactionGate` and turnstile.
- All `TransactionHandle*` tests, except the middle of `TransactionHandleBinding_Tests`; the dispose election, lease,
  reconcile, process host and read transform tests; the handle test process and `tools/TransactionHandleValidation`.
- All workflow and script changes. Every `file#method` reference in `contracts.json`, `coverage-ledger.json`,
  `fault-points.json`, `markers.json` and `repro-ci.json` exists (checked with a script).

## Not read, or only in part

- `docs/transaction-handles/source-inventory.*` and `docs/transaction-handle-port-inventory.json`: only searched.
- The small changes in `SharedOneFileDeferredRead_Tests`, `SharedOneFileLockFileSites_Tests` and
  `SharedOneFileWarmRecovery_Tests`.

## Could not be checked

- Windows, macOS and .NET Framework behaviour, for example the impersonation part of
  `TransactionHandleSharedIdentity_Tests`. All runs were on Linux with .NET 10.
- No run at the top or in #3210; the findings were compared there by reading the code.
- 5.0.21 was not run; its behaviour in findings 1, 2 and 6 is from its code.
