# LiteDB #2823 / PR 3244: patches and test programs of the review rounds

Scratch programs, kept so that the work on https://github.com/litedb-org/LiteDB/pull/3244 can be resumed. They are not
polished. Paths such as `/tmp/v1`, `/tmp/v4x/r20` or `/home/user/LiteDB-Artifacts` are those of the old machine: change them
first. `/tmp/v1` to `/tmp/v4` were worktrees of LiteDB at the head of the PR, `/tmp/base3233` one of PR 3233 alone. The
state of the work and the next steps are in the handoff comment on the PR.

## patches

Prototypes of three reviewers for the open findings of round 20. Each applies alone to LiteDB commit `5e49700c7` with
`git apply`. They touch the same lines, so they do not all apply on top of each other: use them as a guide. None is reviewed.

- `round20-reader-late-block-and-lost-start.patch`: findings 1 and 3. Not finished: in 39 of 30,000 random files it adds one
  unneeded report row (probably `Return` adds a loss and returns null, and `ReadUnnamed` adds a second one).
- `round20-memory-of-index-entries.patch`: findings 1 and 2. 876 tests of #2823 and #2826 pass with it.
- `round20-second-date-and-search.patch`: findings 4 and 5.

## Programs

| Folder | What it does |
| --- | --- |
| `reader-fuzz` | xunit files: copy them into `LiteDB.Tests` of a worktree, build, run with `R18OUT` or `R20OUT` (output file), `R18N` (number of files) and `R19FROM` (first seed), see `run.sh`. `R18_Tests.Fuzz`, `Fuzz2` and `R19_Tests.Fuzz` damage random files and look for documents that vanish without a row. `R20_Tests.Retyped` and `Steal` reproduce findings 1 and 3. `cmp.py` and `named.py` compare two versions |
| `differential` | the same random damaged files through several versions (this PR, an older commit, PR 3233 alone), and scripts that classify each difference. `gen.cs` writes real v3/v4 files |
| `cost` | time and memory with hostile files: `t.sh <shape> <n> <m>`, shapes in `P.cs`, `B.cs`, `G.cs`. `flip_z 50 0` reproduces finding 1, `one_R_w 800000 0` finding 2 |
| `upgrade-compare` | `gen-a` writes random real 4.1.4 files, `gen-b` large ones, `up` upgrades and measures, `random-reader` is a quick random test of the reader, `cmp.py` and `cmprun.sh` compare the results of two versions. The 657 damaged files of the old comparison were not kept (3 GB) |
| `startup-calls` | `w` (4.1.4), `v3` and `v3n` write files, `r` runs the `EnsureIndex` calls of a normal program after the upgrade. `report-ids` reproduces finding 6 (v5 rebuild) |

They reference LiteDB 4.1.4 and 3.1.x from NuGet, or a built `LiteDB.dll` by path. Some projects compile
`LiteDB.Tests/Utils/V7Builder.cs` of the PR, which writes v7 files.
