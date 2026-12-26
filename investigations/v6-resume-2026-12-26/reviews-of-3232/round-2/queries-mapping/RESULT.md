# PR #3232, review round 2: queries, LINQ, mapping, generator, AOT, public API, docs, CI

Reviewed head `9fb89093f` against base `af3112b2b`. The two newer commits (up to `0fcac9cf8`) change only `docs/migration-v6.md`.
Four independent Opus 5.6 reviewers (LINQ; mapping, generator and AOT; compatibility, API and docs; CI and test proof). No gpt reviewers: not available here.
The same program was run on 5.0.21, base and head (net10.0, Linux x64). Programs: `repro/`. "Reproduced" = run again by the lead, not only by the reviewer.

## Verdict
**1 high, 5 medium, 8 low. 0 critical.** Not yet "nothing above low".

| # | Severity | Finding | Origin |
|---|---|---|---|
| H1 | high | Optional enum filter with a null value throws | in the base, worked in 5.0.21 |
| M1 | medium | Null guard no longer protects `c.Value`, `(short)d.Value`, `Convert.ToInt32(l.Value)` ... | **new in this PR** (fix of #3189 H1) |
| M2 | medium | Optional date filter with `.Date` throws when the filter is null | in the base, worked in 5.0.21 |
| M3 | medium | `utcValue.Date` still picks wrong documents when dates come from or are searched in a list | incomplete fix of #3189 H2 |
| M4 | medium | `Thread.Interrupt` can still stop the open database for ever | incomplete fix (D-39) |
| M5 | medium | A new test always fails as Native AOT on Unix, so the parity gate stays red | **new in this PR** |
| K1 | medium, owner's or lead's call | `(int)span.TotalDays` of a captured value rounds, `DeleteMany` deletes one document too many | same in 5.0.21; release notes of this PR claim otherwise |

(K1 is counted apart from the 5: 5.0.21 gives the same wrong answer.)

## High

### H1 Optional enum filter with a null value throws
- `LinqExpressionTranslator.cs:279` and `:281`: `Enum.ToObject(type, Evaluate(...))` with null.
- `St? f = null; col.Count(x => f == null || x.Status == f)`, enum stored by name (the default). Also `x.NullableStatus == f`.
- 5.0.21: all rows. Base and head: `NotSupportedException ... Value cannot be null. (Parameter 'value')`. With `f` set it works.
- High because it is an ordinary search form, it fails every time, it worked in 5.0.21, and no document mentions it. The reviewer said medium.
- Reproduced: `repro/enum-filter.cs`. Fix: bind null as null when the captured value is null.

## Medium

### M1 A null guard no longer protects some captured values
- `EvaluateOrRefuse` (`LinqExpressionTranslator.Unsupported.cs:16-21`) and `CharConstant` compute the value when the query is translated.
- With the captured value null, these returned the right rows in 5.0.21 and base, and now throw `NotSupportedException ... target of an invocation`:
  `c == null || x.C == c.Value` (char), `c != null && x.C == c.Value`, `d == null || x.I > (short)d.Value`,
  `to == null || x.Sp > to.Value - st`, `n == null || x.B == Convert.ToBoolean(n.Value)`, `l == null || x.I == Convert.ToInt32(l.Value)`,
  `n == null || x.I == (n.Value & 3)`.
- Reproduced: `repro/linq-guards-dates.cs`.

### M2 An optional date filter throws when the filter is null
- `LinqExpressionTranslator.cs:112-114` (closed `.Date`) and the `ContainsClosedElement` branch (`Max`).
- `to == null || x.At.Date <= to.Value.Date`, `to == null || x.At < to.Value.Date.AddDays(1)`, `s == null || x.At.Date >= DateTime.Parse(s).Date`,
  `ids == null || x.I <= ids.Max()`. 5.0.21: all rows. Base and head throw.
- `docs/migration-v6.md:41` recommends `text == null || x.At > DateTime.Parse(text)`; adding `.Date` to that breaks it.
- Reproduced, same program.
- One fix for H1, M1 and M2: a captured part whose evaluation fails must not fail the translation. Bind it so that the error comes only when a document reaches it, as `PARSED` does.
  Test: every shape that is evaluated early x value null x guard `== null ||`, `!= null &&`, `HasValue`, first and cached translation.

### M3 `utcValue.Date` against dates in lists, outside UTC
- `IsWallClock` in `LinqExpressionTranslator.Dates.cs` knows neither `Enumerable` calls nor lambda parameters; `Contains` (`EnumerableResolver.cs`) and `Quantifier` bind without `CompareDates`.
- `TZ=Europe/Vienna`, `utc` = 2024-03-12 05:00 UTC:

  | Query | 5.0.21 | base | head |
  |---|---|---|---|
  | `DeleteMany(x => x.K.Max(y => y.At.Date) < utc.Date)` | 2 deleted | 3 | **3** |
  | `x.K.Select(y => y.At.Date).Any(d => d == utc.Date)` | doc 3 | none | **none** |
  | `x.K.Select(y => y.At.Date).Contains(utc.Date)` | doc 3 | none | **none** |
  | `Enumerable.Contains(new[] { utc.Date }, x.At.Date)` | doc 3 | none | **none** |
- Reproduced, same program. Medium: it can delete the wrong rows, but the shape is uncommon. Direct comparisons are fixed, also reversed, negated and nullable.

### M4 `Thread.Interrupt` can still stop the open database for ever
- `UninterruptedLock.cs:39-62` repeats `EnterReadLock`/`EnterWriteLock` of a `ReaderWriterLockSlim` after an interrupt; used by `WalIndexService._indexLock`.
- An interrupted wait can leave the runtime's lock with a waiting writer that does not exist (`_owners=0x40000000`, `_numWriteWaiters=1`, no owner, `WriteWaiterSignaled`). Retrying cannot repair that. From then on every reader waits, also threads that nobody interrupted.
- Reproduced with the public API only, one Direct database, 8 threads, one interrupting thread: **2 of 12 rounds of 3 s hang**, and a new, never interrupted `Count()` does not return within 5 s (`repro/interrupt-hang.cs`).
  The same retry loop around a bare `ReaderWriterLockSlim`: 4 of 4 rounds; without interrupts 0 of 2 (`repro/interrupt-slim-lock-only.cs`). The reviewer: 15 of 15 on net8.0 and on net10.0.
- 5.0.21 and base do not hang in this program: the engine closes itself with errors. So the PR is better in total, but D-39 is not kept.
- `InterruptStress_Tests.Direct` met it too: 1 of 22 local runs. It can make CI red at random.
- Fix: do not wait in `ReaderWriterLockSlim` on a thread that can be interrupted. Use a monitor-based lock for `_indexLock`; its waits can be repeated. Also look at the other slim lock, `SharedMemoryMap._wakeLifetime`. The effect on speed has to be measured.
- Belongs to the storage or concurrency area; they may report it too.

### M5 A new test always fails as Native AOT on Unix
- `LiteDB.Tests/Engine/AdmissionGate_Tests.cs:175-201`, `Two_opens_of_one_new_file_create_one_database`, both Shared cases. Native AOT on Unix refuses Shared before the hook runs, so `classifying.Wait` fails with "Expected boolean to be True" and the gate does not recognise a platform refusal. The cases are not in `known-aot-differences.tsv`.
- Full CI run 51772433075 (`9fb89093f`): red in shard 2/2 on macOS net8.0, Alpine net10.0, Linux ARM64 net8.0 and net10.0; the logs of all four name these two cases, also after the retry. The run was not finished.
- Test defect only. Fix: let the task's own error surface when the hook does not fire, or list the cases as platform refusals.

### K1 Casts of captured fractions round
- `span.TotalDays` = 10.75: `col.DeleteMany(x => x.Day < (int)span.TotalDays)` deletes 8, 9 and 10; C# matches 8 and 9. The expression is `$.Day < INT32(@p0)`, and `INT32` rounds. `(long)` is the same.
  `LinqExpressionTranslator.cs:404-405`. Other captured casts are dropped (`:407`): `x["user"] == (double)id` finds nothing, `x.Day == (int)big` finds nothing.
- Same answer in 5.0.21 and base. But `docs/release-notes.md:832-833` (new) says "Without a member of it, the client computes the value", which is false here. The fix log leaves open only the document side, `(int)x.Price`.
- Reproduced: `repro/captured-cast.cs`. Fix: evaluate a closed conversion on the client. Recommended, because it deletes data without an error.

## Low

| | Finding | Where | Checked by |
|---|---|---|---|
| L1 | On `BsonDocument` collections `x["At"] < (BsonValue)DateTime.Now` throws; 5.0.21 answers. In the base too | LINQ translator | reviewer, run |
| L2 | `x.At >= utcValue.Date` against a plain member gives other rows than 5.0.21 outside UTC (Vienna: 4,5 instead of 3,4,5). Kept on purpose, but in neither the guide nor the release notes | docs | lead, run: `repro/date-plain-member.cs` |
| L3 | The `ulong` section is wrong about `Query.EQ("user", id)`: 5.0.21 returns 0 too. What breaks is `col.Count("user = @0", id)` (1, now 0). And `x["user"] == (double)id` with a captured `ulong` finds nothing in both (K1); compute the double outside the lambda | `migration-v6.md:43`, `:563` | lead, run: `repro/ulong-docs.cs` |
| L4 | "Reading from one reader is unchanged" is false for escapes: `new JsonReader(...)` on `{a:"it\'s"}` and `Deserialize(TextReader)` on `{a:"C:\data"}` now throw 203 | `release-notes.md:980-990` | lead, run: `repro/captured-cast.cs`, line "reader" |
| L5 | "nothing is cut" is false: a stored 2.5 is read into a `byte` as 2, 1e300 into a `float` as Infinity. Reflection does the same | `docs/AOT.md:136` | reviewer's output read |
| L6 | "the reflection mapper still stores the hidden property" is true only if the types differ | `docs/AOT.md:113`, comment in `BsonModelAnalyzer.cs:143` | reviewer's output read |
| L7 | Generated code now needs C# 9 (`static value =>`): CS8400 with `LangVersion` 8. New in this PR; #3209 does not have it | `GeneratedExecutionEmitter.cs:168` | lead, run: `repro/generator-lang8.cs` |
| L8 | No test fails when the refusal of `??` with a user-defined conversion is removed | `Unsupported.cs:206`, second half | reviewer's mutation run |

## The four generator gaps from the review of #2766
All four are round 1 lows of #3184 (its L1, L2, L4) and already listed in #3226; I ran them again.

| Gap | #3232 | #3209 (`4c3e3c34b`) |
|---|---|---|
| Override with only a getter: property not saved, no diagnostic (reflection saves it) | open | **open** |
| `required` property: CS9035 | open | closed |
| `file` class: CS0400 | open | **open** |
| Warnings CS8619/CS8620, CS0612 | open | closed for the shapes tried (nullable list items, obsolete property) |

The getter gap was low in round 1 and medium in the #2766 review. I agree with **medium**: data is lost without any message, and #3209 does not close it. It is not in the count above because it is not new.
Fix: look for a setter in the override chain, or report a diagnostic. Programs: `repro/generator-*.cs`.

## Round 1 findings in this area
- **Fixed:** #3184 H1, H2, H3, M1 to M12; #3189 H1, H3 (docs), M1, M4, M5, M6, M7. #3189 L3 is fixed too and can be ticked in #3226.
- **Partly:** #3189 H2 (M3 above).
- With the fix taken out, at least one test fails for #3184 H1, H3, M1 to M7, M9, M10 and #3189 H1, H2, M4 to M7. Not tried for #3184 H2 and M8.
- #3184 H3 was checked by source search and by the reference test, not on a real .NET Framework 4.6.2.

## Checked without a finding
Public and protected API of 5.0.21 against the head on all three target frameworks; about 600 predicates and 8,512 comparisons of cached and fresh translations; about 40 ID shapes; 35 members x 38 stored values;
two Native AOT publishes (Linux x64, net10.0); first mapping from 8 threads; all 263 script tests; the policy guards; made-up result files for the AOT gate.

## Not checked
.NET Framework, Windows and macOS locally, iOS, Unity; the complete suite; the generator as a NuGet package; base classes from another assembly; speed. The publish workflow was read only (there was a separate dry run).
One observation without proof: `SynchronizationLockException` from `TransactionGate.TryEnterReadLock` in `InterruptStress_Tests.Direct`, Native AOT on Linux ARM64 net10.0, once (job 160052771668).

## Running a program
Put a `.cs` file in an empty folder as `p.cs`, with `probe.csproj.txt` as `probe.csproj`; adjust the `HintPath`s; `dotnet build -p:V=v5` (or `base`, `head`), then `dotnet out/<V>/probe.dll`.
For the date cases set `TZ=Europe/Vienna`. The generator programs need the generator DLL as an `Analyzer`.
