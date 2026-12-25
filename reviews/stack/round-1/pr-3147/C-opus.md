# PR #3147, focus C (behaviour for library users) - reviewer C-opus

Head 5f71605a3, top bce0a5431, #3210 at 67b60845d. Counts: critical 0, high 0, medium 2, low 5.

Behaviour was checked on three production builds (net10.0, Release: head, top, #3210) and compared with the NuGet
package 5.0.21. It is the same in all three unless a finding says otherwise. Probe source and raw output:
`/tmp/litedb-proto/reviews/stack/round-1/pr-3147/C-opus-repro/` (`part1-*.txt`, `part2-*.txt`).
Line numbers of `LiteTransaction.cs` are the same at the head and at the top for lines 82, 84, 218 and 393.

## 1. `Rollback()` on a handle throws after a failed statement and replaces the original error

- **Severity:** medium. **Confidence:** reproduced (Direct, Shared, memory; head, top, #3210).
- **Where:** `LiteDB/Client/Transactions/LiteTransaction.cs:393` (`Rollback` calls `Enter()`), `:84` (the throw).
- **Steps:** migrate the usual legacy block as the guide says ("replace the boolean begin ... call its `Commit()` or
  `Rollback()`"):
  ```csharp
  using var tx = db.BeginTransaction();
  try   { tx.GetCollection("o").Insert(duplicateKeyDoc); tx.Commit(); }
  catch { tx.Rollback(); throw; }
  ```
  The failed insert already ends the handle (`State == Failed`). `tx.Rollback()` in the `catch` then throws.
- **Wrong result:** the caller sees `InvalidOperationException: The transaction has completed and its bound objects
  cannot be reused.` The `LiteException` 110 is lost, so `catch (LiteException e) when (e.ErrorCode == 110)` no longer
  matches. Output of the probe, same method with both APIs:
  ```
  legacy: already exists
  handle: !InvalidOperationException: The transaction has completed and its bound objects cannot be reused.
  ```
  In 5.0.21 and in v6 the legacy `db.Rollback()` returns `false` here.
- **Expected:** `Rollback` on a handle that already ended without a commit does nothing. The project states this rule
  itself, in `docs/explicit-transactions.md`: `Rollback` "belongs in `catch`/`finally` blocks, where throwing would
  replace the error being handled". At the top, `docs/transaction-handles.md:170-171` even advises "Check `State`, or
  call `Rollback`, when abandoning the earlier work after such an error" (meant for refusals). I found no page that
  says that `Rollback` throws after the other errors.
- **Fix:** make `Rollback()` return without an error when `State` is `Failed` or `RolledBack`; keep the exception for
  `Committed` and `Indeterminate`. If that is not wanted: say in the XML comment, the handle page and the migration
  guide that a `catch` block must rely on `Dispose`.

## 2. A lazy query of the same handle as input to a write fails and rolls back the whole transaction

- **Severity:** medium. **Confidence:** reproduced (Direct, Shared; head, top, #3210).
- **Where:** `LiteTransaction.cs:82` (refusal), `:218` (the refusal, seen by the outer call, ends the handle);
  reached through `TransactionEnumerable.GetEnumerator` / `MoveNext`, which call `Run` again.
- **Steps:**
  ```csharp
  using var tx = db.BeginTransaction();
  var a = tx.GetCollection<Order>("a"); var b = tx.GetCollection<Order>("b");
  b.Insert(first);
  b.Insert(a.FindAll());                           // or b.Upsert(a.Find(...).Select(...))
  ```
- **Wrong result:** `InvalidOperationException: Overlapping or reentrant transaction handle use is not supported.`,
  `State == Failed`, and the earlier `b.Insert(first)` is rolled back too. One thread, no user callback. The same code
  with `BeginTrans()` and database collections works in 5.0.21 and in v6 (probe: 5 rows inserted, committed). A
  handle query inside a LINQ predicate (`a.Find(x => x.Id == b.FindOne(...).Id)`) also ends the handle, with
  `NotSupportedException: Invalid BsonExpression ...`; 5.0.21 does not support that form either, v6 database
  collections do.
- **Expected:** the copy works, or the message and the docs name the cause. The docs only say "Overlapping and callback
  reentrant calls are rejected"; nothing says that a query result of the handle counts as reentrant, or that the
  refusal discards the transaction. The migration guide ("obtain **every** transactional collection/query from that
  handle") leads straight to this code.
- **Workaround:** `b.Insert(a.FindAll().ToList())` (tested, commits).
- **Fix:** let `TransactionEnumerable` and its enumerator run nested on the thread that already executes a call of the
  same handle (`Dispatch` instead of `Run` in that case). At least: name `ToList()` in the message, and add a row to
  the migration guide.

## 3. A client-side error in a read, such as `First()` with no rows, ends the handle

- **Severity:** low. **Confidence:** reproduced (Direct, Shared; head, top, #3210).
- **Where:** `LiteTransaction.cs:218`: every exception that is not on the short refusal list calls `Abort`.
- **Steps:** insert through a handle; `try { c.Query().Where(x => x.Id == 999).First(); } catch (InvalidOperationException) { }`;
  `tx.Commit()`. `c.FindById(null)` (`ArgumentNullException`) does the same.
- **Wrong result:** the caught "Sequence contains no elements" has rolled back everything; `Commit` then throws "The
  transaction has completed ...", which does not mention the earlier error. With `BeginTrans` (5.0.21 and v6) the
  transaction stays open and commits the insert.
- **Expected:** nothing failed in the engine, so the transaction can go on; or the docs say so. The page speaks of
  "statement errors", which does not suggest an empty `First()`.
- **Fix:** keep the handle active when no write ran in the call and the engine transaction is intact (at least for
  `First`/`Single` and argument checks). Otherwise list these cases in the docs, and let the message for state
  `Failed` say that an earlier error rolled the transaction back.

## 4. After `Dispose` of a `LiteDatabase(engine, disposeOnClose: false)`, its collections no longer work

- **Severity:** low. **Confidence:** reproduced (raw `LiteEngine` and a forwarding custom `ILiteEngine`; head, top, #3210).
- **Where:** `LiteDB/Engine/UnboundEngine.cs:19` (head and top).
- **Steps:** `var db = new LiteDatabase(engine, disposeOnClose: false); var c = db.GetCollection<Order>("a"); db.Dispose(); c.Count();`
- **Wrong result:** `LiteException` 137 "This engine instance already disposed", although the engine is open and a new
  facade on it works. In 5.0.21, `Dispose` of such a facade left it usable: `Count`, `GetCollectionNames`, pragmas and
  SQL kept working. The base of this PR called the engine directly (read in the diff, not run), so the change comes
  from this PR.
- **Expected:** as 5.0.21, or an entry in the migration guide. `lifetime.md` says that close refuses ordinary calls,
  but I found no entry in the migration guide for programs that use no handles. The message is also untrue for a
  caller-owned engine.
- **Fix:** skip the `IsClosed` check for ordinary calls when `_disposeOnClose` is false; or document it, with an
  `ObjectDisposedException` that names `LiteDatabase`.

## 5. Docs: a Shared handle also blocks every ordinary read, not only "other writers"

- **Severity:** low (documentation). **Confidence:** reproduced (head, top, #3210; default Shared, `Shared One File=true` and `=false`).
- **Where:** `docs/transaction-handles.md:106-107` (head and top) and `docs/migration-v6.md:376` (top): "Other
  writers wait according to TIMEOUT".
- **Steps:** Shared; `using var tx = db.BeginTransaction(); tx.GetCollection("o").Count(); db.GetCollection("o").Count();`
- **Result:** the last read waits the whole `TIMEOUT` (60 s by default; the probe used 2 s) and throws 120. So do
  reads of a peer connection, reads on another thread, `db.GetCollectionNames()` and the getter `db.Timeout`. In
  Direct mode the same reads return at once. The exclusion itself is not new (a legacy Shared transaction also blocks
  reads of others), but with `BeginTrans` a read through `db` on the same thread belonged to the transaction. Someone
  who migrates and leaves one `db.GetCollection(...)` read inside the block gets a 60 s stall followed by an error, in
  Shared mode only.
- **Fix:** write "all other work on the file, reads included, waits", and warn about reads through `db` inside the block.

## 6. Docs that are not true

- **Severity:** low. **Confidence:** (a) and (c) by reading, (b) reproduced.
- (a) `docs/explicit-transactions.md:22-23` (head, and still in #3210): "An explicit transaction-handle API and
  non-thread-affine write locks remain separate future work." This PR adds that API. Link to `transaction-handles.md`
  instead.
- (b) `docs/migration-v6.md:448` (top, #3210): "Dispose every handle-bound reader **or enumerate it to its end** before
  `Commit`". A reader from `ExecuteReader()` that was read to the end but not disposed still blocks the commit:
  `while (r.Read()) {}` then `tx.Commit()` gives "Close transaction-bound readers before committing." It must be
  disposed. (`foreach` works because it disposes.)
- (c) `docs/transaction-handles.md:168` (top) names `TransactionCapabilityException` as what the caller gets. The type
  is internal; user code can only catch `NotSupportedException`.

## 7. Error 141 blames another facade when the caller's own database holds the legacy transaction

- **Severity:** low (message). **Confidence:** reproduced (Direct, Shared; head, top, #3210).
- **Where:** `LiteDB/Utils/LiteException.cs:286`; for Shared thrown at `SharedEngine.Handles.cs:46`, for Direct in
  `LiteDB/Engine/Services/TransactionMonitor.cs`.
- **Steps:** one `LiteDatabase`: `db.BeginTrans(); db.BeginTransaction();`
- **Result:** "Another LiteDB facade owns an explicit transaction on this thread. Complete it before writing through
  this facade." There is no other facade. This is a typical state halfway through a migration, and the text sends the
  user to look for a second connection.
- **Fix:** a separate text for this case: "This database has an open BeginTrans on this thread; complete it before
  BeginTransaction()."

## Already gone at the top

- Head only: `BeginTrans` on a read-only connection throws `IOException` (5.0.21: works). The top returns `true` as 5.0.21 did (D-37c).

## Checked, no defect found

- 74 typed operations (insert, upsert, update, delete, indexes, `Include` in five forms, `Find*`, aggregates, ordering,
  grouping, projections, `Into`, readers, plans, reused queries, auto id) and 12 BsonDocument operations (vector index,
  `WhereNear`, `TopKNear`, `FindNearest`, `WithScore`, generated ids), each through the database and through a handle,
  in Direct and Shared. Compared: result, exception, data and indexes after commit. The differences were (a) the
  order of rows with equal index keys, which also changes between plain databases and in 5.0.21, and (b)
  `MoveNext()` after `Dispose()` of an enumerator, which throws instead of returning false. Neither is reported.
- Legacy behaviour against 5.0.21 in Direct and Shared: nested begin, commit and rollback without a transaction,
  statement errors, lazy inputs, `foreach` with updates, commit inside a `foreach`, SQL `BEGIN`/`COMMIT`/`ROLLBACK`
  mixed with the API, file storage, `LiteRepository`, foreign thread, `Dispose` with an open transaction. At the top I
  saw no regression apart from finding 4. Other differences are cases that failed in 5.0.21 and work now, clearer
  exceptions, and the documented rule that a foreign `Commit` throws.
- Custom engines: a forwarding engine works, and `BeginTransaction()` on it throws `NotSupportedException`.
- Mapper settings, auto id after a handle rollback, read-only handles, memory, temporary and stream databases,
  caller-owned engine, state after commit, rollback, dispose and database close.
- #3210: `BeginTransaction()` after `Dispose` of a Direct database gives 137 instead of `ObjectDisposedException`, as its docs say.

## Read
The production diff of `LiteDB/Client/Transactions`, `Client/Database`, `Client/Vector`, `Engine/Engine`,
`UnboundEngine.cs` and `TransactionContext.cs`, and how the client files change up to the top and #3210;
`transaction-handles.md`, `lifetime.md`, `engine-port-disposition.md`, `explicit-transactions.md`, the release notes
diff, the transaction parts and tables of `migration-v6.md`, `v6-decisions.md` (searched for handles), the
compatibility tool README, main script and workflow.

## Not read or only skimmed
Shared internals (turnstile, pin, mutex owner), `TransactionWaitBudget`, `CollectionLock`, WAL and commit group, the
new test files, the inventory files, `.github/safety`, `ci-partition-capacity.md`, fuzzers.

## Could not check
- `netstandard2.0` on .NET Framework, `net8.0`, Windows, macOS, ARM64, Native AOT: only `net10.0` on Linux x64 was run.
- A custom `ILiteDatabase` implementation was not compiled or run here; `ILiteDatabase` has no new member in the diff.
- The compatibility scripts were read, not run. No repository tests were run.
