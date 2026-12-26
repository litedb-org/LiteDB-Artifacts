# LiteDB#3243: saved inserts reported as failed

Evidence for [LiteDB#3243](https://github.com/litedb-org/LiteDB/pull/3243) (the rest of
[#2821](https://github.com/litedb-org/LiteDB/issues/2821) on v6). The handoff comment on that pull request says where the work stands.

- **Commits:** the final code is [`3d5269be`](https://github.com/litedb-org/LiteDB/commit/3d5269be603586eea655c7b0c6b3ebacf781873d); later commits only merge
  its base. Each review names the commit that it read.
- **Environment:** Linux x64 container, 4 cores, running as root, .NET 8 and .NET 10. No real power loss and no failing device.

| Folder | What it holds |
|---|---|
| `reviews/` | The reports of the reviewers, `r<round>-<reviewer>.md`. Rounds 12 to 21 are for the code as it is now, on top of #3232. Findings were fixed after each round unless the handoff comment lists them as open. `r3-2-interrupt-hang.md` is a fault of #3232, fixed there. |
| `probes/` | Throwaway tests of the reviewers, with the same names. To run one, copy it into `LiteDB.Tests/` as a `.cs` file on the commit that its report names. They use internals and may not compile on later commits. Some use `/tmp` paths. `r8-4-shim.c.txt` is an `LD_PRELOAD` model of a page cache that loses writes when a sync fails. |
| `power-loss-model/` | A model of a device that forgets unsynced pages. Copy both files into `LiteDB.Tests/` as `.cs`, set `IOUT` to an output file, run the filter `PCDet_Tests` and compare with `expected.txt` (from `3d5269be` merged with #3232 at `8e9ed71e`). No line may show an acknowledged row missing or a refused open. |
| `tools/` | `focused.sh` (build and run a filter), `mutate.py` (remove a guard and see whether a test notices), `suite.py` (the CI partitions without PowerShell), `reviewer-brief.md` (what each reviewer was told; its paths are those of the original machine). |
