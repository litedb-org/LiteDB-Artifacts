# Test tools and repro programs for LiteDB PR 3233 (issue 2826, damaged v3/v4 files)

Throwaway tools that found the open findings in the handoff comment of the pull request. They are not product code and need .NET 10.
`L` is the `LiteDB.dll` to test, built from the pull request or from `dev`:

```
dotnet build LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net10.0 -p:TestingEnabled=true
L=<repository>/LiteDB/bin/Release/net10.0/LiteDB.dll
export LITEDB_ARTIFACTS_DIR=<a checkout of this repository>
```

Build each tool with `dotnet build <folder> -c Release -o <out> -p:L=$L`. To compare two versions, build twice, or exchange `LiteDB.dll` in `<out>`.

| Folder | What it does | How to run it |
|---|---|---|
| `generator` | Writes files with LiteDB 3.1.4 or 4.1.4 (`-p:V=4.1.4`, no `L`), with the known content (`.truth`) and an earlier copy (`.old`) | `dotnet gen.dll <dir> 4.1.4 24` |
| `oracle` | Damages these files in about 24 ways, upgrades them and compares with the known content. `FILES` is the directory of the generator | `FILES=<dir> dotnet chk.dll <from seed> <to seed> <seconds> [v]`. `[v]` also writes the damaged file to `case.db` |
| `cases` | Small hand-made files for the open findings, and every changed bit of 7 index definitions | `dotnet rep.dll` |
| `fuzzer` | Random damage of small files. `r` only reads, `up` runs the whole upgrade, `q...` are further kinds of damage, also in encrypted files | `dotnet LiteDB.Tests.dll r <from seed> <seconds>`, `up <from seed> <seconds>`, `qmin`, `qmin2`, `qmin3` (these write the files in `files`) |
| `files` | Damaged files for the open findings, a program that upgrades a copy of each and prints the result, and a prototype for issue 3258 | `dotnet u.dll *.db` |
| `sector-copy` | A test class: put it into `LiteDB.Tests/Issues`. It copies sectors between pages (`Sector`) and applies random damage (`Random`) | Set `ZZ` to a directory for the results, then `dotnet test` with the filter `Zz_R1` |
| `healthy` | `gen` writes undamaged files with an old version and what that version reads. `up` upgrades them and compares | `dotnet gen.dll <dir> 4.1.4`, then `dotnet ConsoleApp1.dll <dir>`. The files that are not "the same without a row" differ in documented ways; the same number has to come out before and after a change (4.1.4: 23 of 42) |
| `stopped-writes` | `K` writes with LiteDB 4.1.4 until it is killed. `W2` has a disk that fails at a chosen write. Not run again since they were copied here, only built | `dotnet kill.dll <file> <seed>`, then kill it |

`oracle` numbers its files by name, so a seed only gives the same case with the same set of files. The seeds in the handoff comment belong to 24 files of 3.1.4 and 24 of 4.1.4.
The fuzzer has the assembly name `LiteDB.Tests` because it uses internal classes of LiteDB.
