# PR #3189, focus D (whole diff, file by file): reviewer D-opus

Head bce0a5431, base aab7f42c2, top 67b60845d (#3210).
Result: 0 critical, 0 high, 0 medium, 1 low.

## Findings

### 1. The migration guide says a missing file opened read-only throws `LiteException` 101; in Shared mode it still throws `FileNotFoundException`

- **Severity:** low (documentation; easy workaround)
- **Place:** `docs/migration-v6.md:503` and `docs/release-notes.md:844-846`, at the head and at the top. Code: `LiteDB/Client/Shared/DatabaseFileIdentity.cs:36` (unchanged by this PR). Both sentences are new in this PR.
- **Steps:** `new LiteDatabase("filename=missing.db;connection=shared;readonly=true")`, then read. The same with `connection=direct`.
- **Result:** Direct throws `LiteException` 101. Shared throws `FileNotFoundException: Database does not exist.`, as 5.0.21 does.
- **Expected:** what the guide says, or a guide that limits the sentence to Direct. The guide tells the reader to "Change the `catch`". A Shared application that replaces `catch (FileNotFoundException)` by a catch of `LiteException` 101 no longer handles the case it handled before.
- **Evidence:** console program, same source compiled against the 5.0.21 package and against the Release build of the top (net8.0, Linux):

  | | 5.0.21 | top |
  |---|---|---|
  | Direct | `FileNotFoundException` | `LiteException` 101 |
  | Shared (default) | `FileNotFoundException` | `FileNotFoundException` |

  The Release build of the head prints the same as the top.
- **Confidence:** reproduced.
- **Fix:** say "in Direct mode" in both places (Shared keeps `FileNotFoundException`), or let the Shared open throw `LiteException` 101 too.

## Already gone at the top

Nothing.

## Notes, not findings

- `LiteDB.Tests/Resources/LegacyWalLarge_5_0_21.zip` (88 KB) is committed. `docs/rules/validation.md:66` says new `.zip` fixtures go to LiteDB-Artifacts and `artifacts.json`. No effect on behaviour or proof.
- `EnsureIndex` on a read-only connection throws `NotSupportedException`, also in a transaction. The guide says "a write" there throws `IOException` (`migration-v6.md:504`). Insert, Update and Delete do. The PR's own test asserts both types.
- `SharedEngine.Query.cs` (`QueryCore`, open of the writable engine for a read): the catch does not call `EndWriterPressure()`, as `OpenDatabase` does. A refused conversion leaves the writer hint behind; it expires after 100 ms and only makes cached readers yield. No effect worth a fix on its own.

## What I ran

All through the shared lock, net8.0, Linux x64.

- Head, new and changed classes (`LegacyConversionOpenReader`, `ReadOnlyThenRebuild`, `ReadOnlyTransaction`, `SameThreadTransaction`, `LegacyIndexScan*`, `LateGlobalMapper`, `AssemblyIdentity`, `RepositoryImplementation`): 160 passed, 0 failed, 0 skipped, on a machine that was busy with other builds.
- Do the tests fail when the fix is removed? Checked in a copy of the head:

  | Fix disabled | Tests that failed |
  |---|---|
  | `NativeAdmission.NeedsWritableLock` | 5 of 12 `ReadOnlyThenRebuild` cases, including both `Another_process_finds_every_native_lock…` cases |
  | repeated open in `SharedEngine.Call` | 20 of 66 `LegacyConversionOpenReader` cases: ends during the wait, reads again, five waiting writers, starts during a turn |
  | structural fence in `PrepareMigration` | both two-file cases of `A_read_that_starts_during_a_turn_is_answered_after_it` |
  | `ReadsLegacyLog` check after the last reader | 3 of the 5 `A_finished_read_does_not_fail…` cases. The two others (salt page only, one byte) pass without it, so they do not guard this check |
  | `LocalReaders` returns nothing | the four default Shared cases of `A_writable_open_is_refused…` and at least four of `A_reader_that_ends_during_the_wait…`. I stopped the run there, because each further failure waits a minute |
  | `FOR UPDATE` on a read-only connection | 4 of the 6 `For_update_in_a_read_only…` cases: no log in all three modes, and with a log in one-file Shared. Direct and two-file with a log pass without the fix |
  | same-thread refusal in `EnterOwner` | `Legacy_shared_peer_read_fails_immediately…` (`count`, the only case I ran): the read took 60 s |

  The last two were disabled together in one run; their tests do not overlap.

- Probe in Direct, one-file and two-file Shared, on a v6 file and on a 5.0.21 file with a log: 16 changing calls (drop, rename, pragma, `SELECT INTO`, `DeleteMany`, upload, checkpoint, rebuild and others) on a read-only connection, with and without `BeginTrans`. After each one all 400 rows were readable, `Commit` returned true, and no byte of data or log had changed.
- Probe: `Dispose` of a writable connection while its first write waits for an open reader, in both Shared protocols. The writer ended, the reader got all 400 rows, and a later write converted the file.
- Public API of the 5.0.21 package against the top (netstandard2.0, Mono.Cecil): every removed public member is in the guide's list. The only others are two protected fields of `LiteQueryable<T>`.
- About 20 statements of the "For most apps" table and the API table, run on 5.0.21 and on the top: disposed use, unique index, `Min`/`Max`, `ulong`, `StringComparison`, nullable and enum ranges, decimal against double, mapping errors, inherited id and its workaround. All are as documented, except finding 1.
- Every `file#test` name that this PR adds to `.github/safety` exists.

## What I read

- The whole diff in file order: product code, tests, Fuzz, ReproRunner, harnesses, AOT, scripts, tools, workflow, `.github/safety`, docs.
- Beyond the diff at the head: the SharedEngine parts that the wait passes through, native admission and its locks, the WAL drain and checkpoint, the structural fence, the wait budget, and the reader table (first 330 lines).
- At the top: the changes in `Client/Shared`. They do not change the wait, the fence or the lock move.

Traced without a defect: turn arithmetic and stale thread-static values in `ConversionTurns`; fence and generation after a refusal; the refusal of a nested call that must not repeat the outer call; `MoveLocks` when it fails half way and with a bound coordination file; the shared budget with `TIMEOUT`.

Timing: `Short_reads_do_not_refuse_the_first_write`, `A_reader_that_reads_again…` and the 300 ms probe in `A_read_that_starts_during_a_turn…` depend on speed, but I have no failure to show. `Endless_loops…` and `Waiting_writers…` accept a refusal by design and check the result in both cases.

## What I did not read or could not check

- At the top I did not read the reworked transaction services; other reviews cover #3210.
- Windows, macOS, .NET Framework, x86, ARM and native AOT: not run. That includes `test-strong-name-compatibility.py`, which I only read.
- net10.0 and the netstandard2.0 build: tests not run.
- The new fuzz scenario and the regression proof: read, not run.
- The guide's figures (40 MB download, number of redirects) and its Moq statements: not checked.
- The mutation runs were done at the head, not at the top.
