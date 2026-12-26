# Review tools for LiteDB#3252 (a log whose commits the data file lacks)

One-off programs that reviewers used to attack [LiteDB#3252](https://github.com/litedb-org/LiteDB/pull/3252), the fix for the rest of [LiteDB#2785](https://github.com/litedb-org/LiteDB/issues/2785). They are dense scratch code, not product code. The tests that CI runs are in `LiteDB.Tests/Regressions/ForeignWal_Tests.*.cs`.

- **Commit:** [`feceb398b`](https://github.com/litedb-org/LiteDB/commit/feceb398b0449b55037f443f650514da8a19faa9)
- **Environment:** Linux x64, .NET 10
- **Changes for publication:** only paths, project files and a check for a missing input folder were changed. Each program was built and started briefly afterwards. The long runs were made with the versions before that; their raw output was not kept.

## Setup

```bash
export LITEDB_REPO=/path/to/LiteDB          # checkout of the pull request
(cd $LITEDB_REPO && dotnet build LiteDB.Tests -c Release -f net10.0 -p:TestingEnabled=true)
mkdir -p /tmp/litedb-2785/{m,c,k,ep}        # inputs and outputs go here
cd <tool> && dotnet build -c Release        # add -p:Lib=/other/LiteDB.dll to test another commit
```

The programs use internals of LiteDB. That is why they are signed with the key in the repository and are named `LiteDB.Fuzz` or `ConsoleApp1`, and why the engine must be a TESTING build. Do not put a second `LiteDB.dll` anywhere below a tool's folder: the build silently prefers it to the one that you named.

Run a program as `bin/Release/net10.0/<assembly name> <arguments>`.

## Tools

| Folder | What it does | Example arguments |
|---|---|---|
| `generate-5x-logs` | Writes 5.x databases with logs, the input of `conversions-5x`. Build with `-p:V=5.0.12` for another release. | `/tmp/litedb-2785/d5/5.0.21` |
| `conversions-5x` | 5.x logs beside own, other and v6 data files; damage, conversions, kills. Run `mk` first. Modes: `mk dmg conv wf mix big own2 win hyb imgs rev`. `cmp.py` compares the output for two commits. | `mk`, then `own2 1 2` or `mix 1 2` |
| `power-loss` | Random sessions on a modelled device with kills, failed syncs and power loss. `re` also compares the check with the older one in `Old_ForeignWal*.cs`. | `re 1 30 /tmp/litedb-2785/re 42` (part, seconds, folder, seed) |
| `failed-syncs` | Two failed syncs in a row, then a power loss | `30 1 1 live` (or `die`) |
| `encrypted-preamble` | First page of encrypted logs: `prep`, then `matrix` or `kill`/`fail` | `prep /tmp/litedb-2785/ep`, then `matrix /tmp/litedb-2785/ep out.txt 200` |
| `swapped-damaged` | Matrix of swapped and damaged logs, with an oracle | `1 1000 "sync2 pw= rand records=1 long=True foot=False"` |
| `cut-records` | The same, for retirement records that are cut off | as above |
| `torn-tail` | Tears each write of a checkpoint in the 4-, 2- and 1-sync modes | `30` (seconds) |
| `truth-table` | Kinds of data file against kinds of log, and read-only opens | none |
| `process-kills` | Kills real processes that write to one database | `drive /tmp/litedb-2785/k direct 2 20 41` |
| `torn-aes-block` | How often a tear inside an AES block looks like another file | `200 1 x` |

## Reading the results

- `cut-records` reports 3 `bad` cases for the example above. This is a documented limit of the experimental two-sync checkpoint: the only retirement record of a copied chain was cut to fewer than 48 bytes, so nothing marks the reclaimed slots any more.
- `torn-aes-block` refuses about 1 in 200 images. Nothing is lost then.
- `process-kills` prints refused opens ("Database admission refused") because its Direct processes compete for one file. Only `LOST` lines and `bad` count.
- `power-loss conv`, `mini` and `files` also need interrupted 5.x conversions named `/tmp/litedb-2785/leg/<n>.db`, `.log` and `.txt`. The program that made them was not kept. `re` works without them.
