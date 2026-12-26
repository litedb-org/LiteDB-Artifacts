# Full disk under a database opened from a stream

Tools of the reviews of [LiteDB#3242](https://github.com/litedb-org/LiteDB/pull/3242), which makes a checkpoint reserve its disk space
before it overwrites a caller's stream. Run on Linux x64. The product tests are in the pull request (`StreamFullDisk_Tests`).

`Program.cs` does random work on a database over a stream, refuses space at a random point, gives the space back, and compares
the reopened database with its last complete checkpoint. It covers plain and encrypted databases, with and without a log stream.

```bash
(cd <LiteDB checkout> && dotnet build LiteDB -c Release -f net10.0)
Lib=<LiteDB checkout>/LiteDB/bin/Release/net10.0/LiteDB.dll dotnet build -c Release -o out
dotnet out/t.dll fuzz x 12 0                 # 12 seeds from 0, modelled disk
mkdir m && sudo mount -t tmpfs -o size=1500k tmpfs m
dotnet out/t.dll tmpfs $PWD/m 3 0            # real full disk; also run on ext4 in an image file
dotnet out/t.dll special $PWD/m              # holes, four threads, images of a kill, number of syncs
```

Good output has `diff=0 destroyed=0`. At `a71d77238`: 180 refusals with `fuzz` and 80 with `tmpfs`, none lost. In the reviews about
12,000 refusals on real tmpfs and ext4 disks had no loss, while the version without the fix lost most databases.

`mutate.py <LiteDB checkout> [names]` breaks the fix in 24 ways, one at a time, and tells whether `StreamFullDisk_Tests` notices.
It copies the checkout four times to `/tmp/litedb-mutants` (`MUTATE_WORK`). `NOMATCH` means that the code changed since, so the
replacement text in the script needs an update. One such case since the reviews: `no-sync` matches, but `FailedSyncFiles_Tests` holds
the newer part of that code (the file is written again after the sync of the reserved space failed).
