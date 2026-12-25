# PR #3189 — focus A

## Summary

- Head reviewed: `bce0a54311c34aaa993d814577a725a2c11b23b6`, against `aab7f42c2cb33361a8d618f31e0b362bd06e3e5c`.
- Stack tip compared: `67b60845d` (#3210).
- Confirmed findings: **0 critical, 0 high, 0 medium, 0 low**.
- This is a bounded reliability review, not a release safety qualification.

## Findings

None confirmed. No conjectural defects included.

## Already gone at the top

None identified in focus A.

## Examination

Read the reviewer brief, supplied agent rules, repository development/workflow/validation/data-safety/compatibility/safety-evidence guidance, and v6 decisions including D-35 and D-37. Examined the PR diff, concentrating on production storage and migration changes and their tests; mapper, repository, signing and documentation changes received less depth.

Traced:

- Default `LegacyIndexScan`, explicit refusal, cloning into Shared snapshots, Direct host compatibility checks, mapped-participant compatibility and linger snapshots.
- Migration preflight, capacity and unique-key validation, linked traversal of old indexes, stale-key repair, member-path reorder and computed-index rebuild.
- Complete legacy WAL drain before replacement; process exclusivity versus local reader registrations; structural exclusion; turn-by-turn reopening, exception-identity retry and shared TIMEOUT accounting.
- Read-result cleanup, legacy-log detection, encrypted empty-log/preamble handling and read-only transaction/FOR UPDATE changes.
- Header backup/publication/recovery ordering, file-format promotion before migration WAL publication, and existing repeated recovery and physical tear models. Inspected old-engine rejection checks in `tools/VectorCompatibility/Legacy/Program.cs` (read, write, rebuild, upgrade with byte comparisons); did not execute that external package harness.
- Native admission lock transfer from a read-only descriptor to a writable one and associated process-lock tests.

Compared affected production paths with #3210. `IndexMigration`, `ConversionWait`, reader-version selection and the read-only migration policy retain this PR's implementation at the tip. Reviewed the subsequent Shared writer/teardown and query-lifetime changes where they touch these paths. No independent tip build/test was performed.

## Local validation

Head, Linux x64, .NET 8, Release, testing hooks enabled. Command:

```sh
flock /tmp/litedb-proto/reviews/stack/build-$((RANDOM % 3)).lock nice -n 10 \
  dotnet test LiteDB.Tests -c Release -f net8.0 -p:TestingEnabled=true \
  --settings tests.runsettings \
  --filter 'FullyQualifiedName~LegacyConversion|FullyQualifiedName~IndexMigration|FullyQualifiedName~ConversionIntentRecovery|FullyQualifiedName~ConversionJournalCrash|FullyQualifiedName~LegacyIndexScan'
```

**Passed: 167; failed: 0; skipped: 0. Test duration: 4 min 33 sec.** This includes the genuine 5.0.21 read-only/Shared reader cases and migration power-loss/repeated-recovery families selected above. Build emitted existing compiler/analyzer warnings. Full output: `/tmp/litedb-proto/reviews/stack/round-1/pr-3189/A-sol-tests.log`.

## Limits

No exhaustive audit of the unchanged storage engine, mapper/AOT internals, or every platform-specific admission implementation. No full suite, benchmark, new stress campaign, hosted CI dispatch or remote mutation. No Windows/NLS, macOS, 32-bit or .NET Framework execution; no physical power interruption. Existing model tests do not establish arbitrary-device guarantees. Not every culture/collation or index expression was independently generated with 5.0.21 in this review. Did not rerun public-package differential/old-engine rejection scripts. No source changes or new regression tests were needed because no concrete new defect was isolated.

Cleanup: removed the bin/obj outputs created in LiteDB, LiteDB.Tests, LiteDB.Tests.HandleHarness and LiteDB.Tests.SharedMutexHarness. Tracked worktree remained unchanged at the reviewed head.
