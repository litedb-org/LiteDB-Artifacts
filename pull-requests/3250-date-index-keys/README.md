# LiteDB#3250: exact dates in queries and indexes, and its unpublished follow-up

Handoff files for [LiteDB#3250](https://github.com/litedb-org/LiteDB/pull/3250), paused on 2026-12-26.

- LiteDB commits: #3250 at `afb33308b164c45aeb45fc4a864bc86c748368ab`; the patch applies to exactly that commit.
- Environment: Linux x64, .NET SDK 10 with the .NET 8 and .NET 10 runtimes, tests run as a normal user (not root).

## `date-extremes.patch`: the follow-up

**Moved (2027-01-01): the follow-up is now [LiteDB#3288](https://github.com/litedb-org/LiteDB/pull/3288), joined with today's dev,
reviewed, and fixed in two places. Use that pull request, not this patch.** The randomized tests and tools below still apply to it.

`DateTime.MinValue` and `DateTime.MaxValue` mean "no date". Their index keys are local times of the machine that wrote them. After
moving a file to a machine in another time zone an index, or the primary key, does not find them, and dates within one UTC offset
of an end of the range can sort beyond them. The patch makes them the first and the last date in every zone.

    git checkout afb33308b164c45aeb45fc4a864bc86c748368ab
    git am <this folder>/date-extremes.patch

What it does:

- `EnginePragmas.INDEX_ORDER_VERSION` goes from 2 to 3. The first writable open of a file of revision 1 or 2 (6.0 prereleases)
  compares date keys in the primary key and in indexes on plain members with their documents and corrects them and their order.
  Files of 5.x get this with the migration that they need anyway. Do not raise the revision a second time for one release.
- While the correction is pending (read-only open, no room, colliding keys), `IndexDateKeys` finds out which indexes are wrong. The
  planner does not use those, and an `_id` is found under any key.
- JSON and CSV name the two values the same way in every zone.

Rules that a successor must keep:

- Every write path finds an `_id` with `IndexDateKeys.FindPrimary` and calls `IndexDateKeys.Examine` before it removes keys of a
  collection. Otherwise a rollback can bring back wrong keys that nobody saw.
- The planner must not use an index that `IndexDateKeys` calls outdated.
- Documents and an `_id` of a caller can have any depth: no unguarded recursion (`ContainerWalk`, or readers with
  `AllowDeeperNesting`).

State:

- Seven review rounds on an older base; the last found nothing above low. Moving it onto `afb33308` was **not reviewed**. Look at
  `Insert.cs`, `BasePipe.cs`, `IndexMigrationStaleKeys.cs`, `QueryOptimization*.cs` and `IndexDateKeys.HasDate`, where the two met.
- Full suite on .NET 8: 8,007 of 8,010 passed, 0 failed, 3 skipped. **Not run** on this version: .NET 10, .NET Framework 4.8.1,
  Windows, macOS, the policy scripts in `.github/scripts`, and hosted CI.
- No regression proof (`.github/safety`) has been written for it yet.
- The merge of this follow-up is not approved by a maintainer.

Next steps: wait until #3250 is in `dev`, make a branch from `dev`, apply the patch (`git am -3`), run the full suites and policy scripts,
have the join reviewed, add a regression proof and a release note file, open a draft pull request.

Limit that stays: keys of date parts such as `HOUR($.t)` still belong to the time zone that wrote them.

## `randomized-tests/`: not part of CI

`X3Fuzz_Tests.cs` compares a database with a model in memory, in 7 time zones, with outdated files, rollbacks, Shared mode and older
readers. `V3_Tests.cs` has helpers for it and tests of power loss and damaged keys. They need the patch. Copy both into
`LiteDB.Tests/Engine/`, build with `-p:TestingEnabled=true`, and run:

    X3_FROM=1 X3_SECS=60 dotnet test LiteDB.Tests -c Release -f net8.0 --no-build -p:TestingEnabled=true \
      --settings tests.runsettings --filter "FullyQualifiedName~X3Fuzz|FullyQualifiedName~V3_Tests"

`X3_FROM` is the first seed, `X3_SECS` the time, `X3_OUT` the log. Last run with the patch: seeds 900000 to 900307, no failure.

`windows_zones.py`, run in a LiteDB checkout, replaces four time zones in the test helper `LocalZone` by ones with the fixed rules that
Windows uses, to find Windows-only failures on Linux. Do not commit what it changes.

## `index-vs-scan/`: random conditions with and without an index

    dotnet build -c Release -p:LiteDBSource=<LiteDB checkout>
    TZ=Europe/Vienna dotnet bin/Release/net10.0/LiteDB.Tests.dll fuzz <first seed> <utc|loc> <seconds>

`utc` sets `UtcDate`. With the patch: `utc`, Vienna, 6,354 conditions, no difference. `loc`, 4,000 conditions each in UTC, Vienna and
Lord Howe: one difference each, which has nothing to do with dates and exists on `dev` (950e3b65) as well: an index on
`MAP($.d[*] => ...)` is also used for `MAP($.d => ...)`, and then misses documents whose `d` is not a list.
