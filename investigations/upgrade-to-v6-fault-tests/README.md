# Fault tests of upgrades to LiteDB v6

Crash, torn write, full disk, I/O error and power loss tests of opening LiteDB 4 and 5.x files with v6. `findings.md` has the
results as measured on 2026-12-25; the table below is their state one day later.

- **Tested:** [LiteDB#3232](https://github.com/litedb-org/LiteDB/pull/3232) at `9fb89093f`, and the v4 cases also
  [LiteDB#3233](https://github.com/litedb-org/LiteDB/pull/3233) at `ab60010c7`. Linux x64, .NET 8, Direct mode.
- **Repeated in samples** with the setup below on 2026-12-26, on [LiteDB#3242](https://github.com/litedb-org/LiteDB/pull/3242)
  at `a71d77238`: same results.

| Finding | State on 2026-12-26 |
|---|---|
| U1 dates one hour off | Fixed in dev by #3240 (merged). v6 gets it when dev is merged into v6. |
| U2 half of an unfinished v4 commit is kept | Fixed by #3233 (open, on dev), repeated at `5a7300ad8`: all 21 states right, plain and encrypted. Still in v6 until then. |
| U3 v4 files over 4 GB | Fixed by #3233 (open). Still in v6 until then. |
| U4 index on a field with a dash, U5 refused names | Handled in #3244 (draft, on top of #3233), repeated at `5e49700c7`: every one of these files upgrades, and what changed is in `_rebuild_errors`. |
| U6 copies left by a killed upgrade | Not fixed on purpose: LiteDB cannot know whether such a file is its own. Documented with #3247. |
| U7 lock left when the disk fills at one exact write | Kept as it is, pinned by a test. |
| U8 false reports for a healthy v4 file | Fixed in #3233, repeated at `5a7300ad8`: no report any more. |

## Run it

Linux x64, .NET 8 SDK, gcc, python3, curl, unzip. The programs use fixed paths below `/tmp/litedb-upgrade`.

```bash
(cd <LiteDB checkout> && dotnet build LiteDB -c Release -f net8.0)
LITEDB_V6=<LiteDB checkout> LITEDB_OTHER=<second checkout, optional> ./setup.sh     # about a minute
cd /tmp/litedb-upgrade; chk=tools/chk/bin/Release/net8.0/chk.dll

dotnet $chk all $PWD/db5 '*.db' ''                                  # clean 5.x upgrades: 20 times ok
dotnet $chk all $PWD/db 'v4-*.db' upgrade=true                      # v4 files; for what fails see below
python3 tools/crash.py $PWD/db5/v5-5.0.21-log.db crash "" 40        # modes: crash torn full eio; the number samples
python3 tools/dbl.py   $PWD/db5/v5-5.0.21-log.db crash "" 10 10     # a second crash; after crash.py with the same file and mode
python3 tools/power.py $PWD/db5/v5-5.0.21-clean.db "" 30            # power loss states from a recorded trace
python3 tools/v4crash.py s4 -                                       # kills 4.1.4 at each write (U2); or: s4pw abc
python3 tools/v5crash.py 5.0.9 - crash 20                           # kills 5.0.9 itself; password abc instead of -
```

For encrypted files the third argument of `crash.py` is `password=abc`, for v4 files `upgrade=true`.
In the output `OK` means that every document, stored file and index has the expected content after the next open.

`BAD` needs a look, it is not always a fault:

- A row in `_rebuild_errors` and a renamed collection or index count as differences. #3233 and #3244 report on purpose.
- `v4crash.py` shows 21 `BAD` for v6 without #3233. That is U2.
- `jr3233.py` shows 10 `BAD` (6 encrypted) for #3233. v4 does not notice an unfinished commit there and shows a mix; #3233 undoes it
  and reports it. That is better than what v4 gives, which is what the script compares with.
- `v4-dates.db` and `v4-iddates.db` are `BAD` in UTC because of their expected content: 4.1.4 read it with `TZ=Europe/Vienna`, and
  its own reading has the shifted hour. With that time zone v6 shows U1: the first file agrees with the shifted dates, the second
  one is refused. In UTC v6 brings over the right dates.
- `v4-expr13.db` and `v4-expr14.db` upgrade, but a document without `tags` can then not be inserted: an index on `MIN(...)`, `MAX(...)`
  or `FIRST(...)` of an empty array fails in new databases too (`FIRST`: #3191; `MIN` and `MAX` are refused as index keys).

`jr3233.py` repeats the U2 cases with `LITEDB_OTHER`, after `v4crash.py`. `rb5` and `rb6` (`<file> mk`, then `rb`) show U1 for
`Rebuild` with `TZ=Europe/Vienna`. `big` writes a v4 file over 4 GB (`<file> <large documents> <size to stop at>`).

`tools/shim.c` is preloaded into the tested process. It counts writes, syncs, resizes, renames and deletes below `SH_DIR` and stops
or fails number `SH_AT`.

- `files/`: the repro files named in `findings.md`. All data is synthetic.
- `inputs/`: the v4 files written by 4.1.4 with their expected content. The program that wrote the ones with unusual names and
  values was not kept, so these files are the source.

Not covered: Shared mode, Windows, macOS, .NET Framework, v3 files, files of 5.0.0 to 5.0.5.
