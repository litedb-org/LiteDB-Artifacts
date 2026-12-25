# PR #3189 — runtime compatibility review C

Summary: **1 medium finding; 0 critical, high or low.**
Head: `bce0a54311c34aaa993d814577a725a2c11b23b6`.
Supplied stack top checked: `67b60845d4116bdd08e2194ad10d7855cb9fad34`.
Public-API comparisons ran against the actual 5.0.21 package and both source revisions on Linux x64, .NET 8.0.30. No product files changed.

## Findings

### C1 — UInt64 migration advice omits the sign change and changed range results

**Severity: medium. Confidence: reproduced at head and top.**

Where, at both head and top: `docs/migration-v6.md:500`; corresponding incomplete release note `docs/release-notes.md:840`. Mechanism: `LiteDB/Document/BsonValue.cs:374`. The representation change is inherited; this PR introduces the inaccurate migration advice.

The guide says a raw BSON `ulong` changing from Double to Int64 needs “Nothing, unless you test the type.” Above `Int64.MaxValue`, it changes sign, so normal range queries, ordering and JSON consumers change behavior without inspecting the BSON type.

Reproduce the same source against 5.0.21 and v6:

```csharp
ulong value = 1UL << 63;
col.Insert(new BsonDocument { ["_id"] = 1, ["n"] = value });
col.Insert(new BsonDocument { ["_id"] = 2, ["n"] = (double)value });
Console.WriteLine(col.Count(Query.GT("n", 0)));
```

Expected migration guidance: identify that the first row switches from positive to negative and requires a representation/query edit when positive numeric semantics matter. Actual advice says no edit is needed.

Executed results:

| Version | Implicit row, read as Double | `n > 0` count | Explicit-double control remains positive |
|---|---:|---:|---|
| NuGet 5.0.21 | `9.223372036854776E+18` | 2 | True |
| PR head | `-9.223372036854776E+18` | 1 | True |
| Stack top | `-9.223372036854776E+18` | 1 | True |

Evidence: `C-unsigned-legacy.log`, `C-unsigned-head.log`, `C-unsigned-top.log`, and `C-build-unsigned.log` beside this report. Source: `C-evidence/Unsigned/Program.cs`. Both consumer builds completed with zero warnings/errors; copied library hashes matched the package/head binaries. The new implicit conversion explicitly uses `unchecked((Int64)value)`; no range guard preserves the positive value.

Proposed fix: explain the signed-bit representation and affected upper-half values in both migration documents. For applications retaining the 5.x raw-BSON representation, show an explicit `(double)value` for writes/parameters; otherwise require a deliberate, consistent data/query representation migration.

## Already gone at the top

None of the retained findings. Head and top broad-probe transcripts differ only in their random temporary path.

## Validation and coverage

- Read the production-code diff and surrounding Direct/Shared, migration, transaction, mapper and repository paths; reviewed changed tests, compatibility programs, supporting build/CI/registry changes, the decision register and all four requested migration documents.
- Executed the same broad consumer source against 5.0.21, head and top: CRUD, indexed equality, explicit ordering, nullable and enum predicates, StringComparison, decimal-expression advice, SQL, bulk failure rollback, Min on an empty collection, two-thread transactions, pragmas, file-storage bytes, rebuild/reopen, read-only transactions/streams, disposal/missing-file errors, repository collection expressions and NSubstitute forwarding. Documented differences matched the observations.
- Plain/encrypted legacy WAL fixtures, in Direct/default Shared: all 400 rows remained readable; read-only data/WAL bytes stayed identical; writable opens plus an insert reopened with 401 rows. Non-writable plain data/log streams read all 400 rows. Fixture archive hash matches its provenance document.
- Logs: `C-probe-{legacy,head,top}-verified.log`. Source/projects/scripts and executed-library SHA-256 values are in `C-evidence/`. Broad consumers and focused consumers built through the required shared locks. Library builds used Release/net8.0 with `TestingEnabled=true`.
- Discarded hypotheses: NSubstitute 5.3.0 correctly forwards to the configured sequence method (7 on all versions). The broad equality lookup at 2^63 already misses on 5.0.21 and is not reported as a new equality regression.
- An initial nominal baseline loaded a candidate DLL through MSBuild's assembly-candidate search. Its transcript is explicitly marked `C-probe-invalid-candidate.log` and excluded. Corrected builds prioritize HintPath; package/source DLL hashes were checked before the retained runs.

Limits: no full suite, benchmarks, long stress or power-loss campaigns; no Windows/macOS, .NET Framework/netstandard consumer execution, network storage, exhaustive SQL/LINQ combinations or every inherited subsystem. Those platform/fault claims were read, not independently qualified here. No other reviewers' reports were used. All library/probe `bin` and `obj` folders created in this checkout were removed after validation; reproduction sources, transcripts and executable outputs remain.
