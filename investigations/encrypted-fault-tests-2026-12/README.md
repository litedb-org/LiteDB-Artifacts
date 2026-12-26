# Fault tests of encrypted LiteDB v6 files, December 2026

Evidence and tools behind [LiteDB PR 3247](https://github.com/litedb-org/LiteDB/pull/3247). Everything uses generated data.

| Path | What it is |
|---|---|
| `findings.md` | The report: findings E1 to E11 and what was run. Written before the fixes. |
| `repro/` | One program that shows E1 to E8 and the known #2777 |
| `harness/` | Crash, power loss and I/O error checker for Linux |
| `dispose-in-callbacks.md` | Older faults of Dispose and rebuild found by the reviews of PR 3238 |
| `dispose-tests/` | Their programs, written as test classes |

## Provenance

- Findings: LiteDB `9fb89093f` (PR 3232), Release, Linux x64, .NET 10, Direct mode, compared with 5.0.21.
- Repro run again on 2026-12-26 with `e19dd1f5` (PR 3247) and, for E1, `feceb398b` (PR 3252).
- Harness run again with `e19dd1f5` after its paths were made configurable: about 2,000 kill states in seven scenarios (two of them sampled), 48 power-loss states and 2 injected errors, nothing lost. `ZzLog_Tests` and `ZzPw_Tests` too: no `LOST`, no `cold FAIL`.

## State after the fixes

| Finding | State |
|---|---|
| E1 | Not fixed in PR 3247 (checked: still loses the log). Fixed by PR 3252 (checked: the open is refused and says the log was not changed). |
| E2, E5, E6, E7, E10 | Fixed in PR 3247. For E6 the message now names the log. |
| E4 | Solved by PR 3232. The repro stops with "No such file" there, because the sort file no longer has a name on disk to copy. |
| E11 | Solved by PRs 3238 and 3247: a marker that could not be written is removed again. |
| E3 | Left on purpose and documented. Belongs with #2450. |
| E8, E9 | Left and documented: LiteDB cannot tell a half-written new file from a damaged one, nor whether a `data-temp*.db` is its own. |

In the repro output for fixed versions, E5 "rebuild 2" reports `Invalid password`. That is right: the first rebuild already changed the password to `second`, and the program opens with the old one.

## Run the repro

```sh
dotnet build <LiteDB>/LiteDB/LiteDB.csproj -c Release -f net10.0 -o /tmp/lib
dotnet run --project repro -p:LiteDBDll=/tmp/lib/LiteDB.dll -- E1    # leave out E1 for all; ECB for #2777
```

It also runs against the 5.0.21 package's DLL.

## Run the harness

Linux, .NET 10 SDK, gcc. Use a non-root user for anything about file rights.

```sh
export FT=/dev/shm/ft
harness/build.sh /tmp/lib/LiteDB.dll
harness/rec.sh rebuild-change                          # record all file operations
dotnet $FT/bin/h.dll ops  $FT/w/rebuild-change.trace   # list them
dotnet $FT/bin/h.dll scan $FT/w/rebuild-change.trace   # readable content in any file?
dotnet $FT/bin/h.dll crash $FT/w/rebuild-change.trace rebuild-change $FT/k kill 1    # kill after every operation
dotnet $FT/bin/h.dll crash $FT/w/rebuild-change.trace rebuild-change $FT/p power 8   # power loss, 8 seeds per point
harness/fault.sh rebuild-change EIO 60 once            # one injected error (ENOSPC, SHORT, EIO, SYNC)
```

- Scenarios: `commit`, `commit-set` (starts without a password), `mvcc`, `rebuild`, `rebuild-change`, `rebuild-set`, `rebuild-remove`.
- `fine/ok` means opened with every acknowledged transaction. `fine/guarded` means error 139 and then the documented manual restore, with all data. `fine/` is the empty state before creation. Anything else is a finding, and its files stay in the work folder.
- Environment: `STEP=9` checks every ninth state, `N` sets the number of transactions, `TPL` the transaction page limit, `SHARED=1` uses Shared mode, `MUTANT=1` ignores syncs as a control and must report losses.
- Other checks (`Q.cs`): `h.dll sort`, `templog`, `wrong`, `trunc`, `edge`, `temp`, `pre`, `logpre`, `repair`, `damage <password or -> <count> <mode>`.

## Run the test classes

Copy a file from `dispose-tests/` to `LiteDB.Tests/Engine/`, build the test project with `-p:TestingEnabled=true` and run it with a filter on the class name. Most print results instead of asserting. `ZzLog_Tests` and `ZzPw_Tests` write to the file named by `ZZ_OUT` and `ZZ_OUT2` and need `/dev/shm`; `LOST` or `cold FAIL` in the output is a finding. Do not commit them to LiteDB.
