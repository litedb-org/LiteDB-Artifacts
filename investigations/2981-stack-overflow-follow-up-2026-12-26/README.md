# Follow-up of LiteDB #2981 / #3234: stack overflow on Windows

Files needed to resume the draft pull request "Keep deep documents from overflowing the stack on Windows"
(branch `claude/project-thread-khootj` in litedb-org/LiteDB). Its handoff comment explains the state.

- `windows-probe/`: program and workflow that measure how much stack is left on Windows. Copy the program to
  `tools/StackProbe/` and the workflow to `.github/workflows/temp-stack-probe.yml` on a branch of your own, change the
  branch name in the workflow, push. Remove both before a merge. Both are also in commit `3941195af` of the branch.
- `windows-results/`: filtered output of the runs, named by run id. `min` is the least stack in KB that was never
  touched, `ref` the same when the operation was refused, `CRASH ... exit` an overflow (exit 124 is a timeout of the
  probe). `reserve-sweep.txt` compares sizes of the reserve (`LowStackBytes`).
- `round-4-tests/`: the two test classes with extra tests of the last review, named `ZZ_*`. They need proper names and
  assertions instead of console output before they go into the repository. `mut.py` is the mutation script (its paths
  are those of the machine it ran on).
- `linux-harnesses/`: sweeps over free stack for the engine and the mapper, and the thread abort program.
