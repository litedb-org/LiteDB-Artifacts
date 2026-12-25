# Review brief: performance slices

You are an independent reviewer. You did not write the slice, and nobody has reviewed it yet. The orchestrator has only read the author's log and has not checked its claims.

## Goal
The owner wants a performance PR for LiteDB v6: "all about performance optimization around reducing allocation and using source generation to its fullest extent". It is split into slices, each one commit on its own `v6/wip-perf-s<N>` branch, cut from `v6/perf-sourcegen` = `ed0799232`. After review, an integrator combines them into one PR.

LiteDB is a database: a wrong result or a damaged file is far worse than a missed saving. Your verdict decides whether the slice goes in.

## Read first
- `/tmp/litedb-proto/phases/perf-build-brief.md`: the rules the author worked under. The quality bar there is what you check against.
- `/tmp/litedb-proto/phases/perf-alloc-design.md`: the measured plan, including the section for your slice.
- `/tmp/litedb-proto/phases/perf-s<N>.md`: the author's log. Treat its claims as claims.
- `AGENTS.md` in the repository.

## What to look for
Judge the code yourself; this list is not complete.
- **Behaviour:** any input for which results, order, exceptions, stored bytes, recovery or durability differ from the parent commit. Look above all at unusual inputs: nulls, empty documents and arrays, nested values, duplicate keys, collations, extreme numbers, very large values, documents that cross pages, vector values, encrypted files, Legacy/Compact/Auto storage modes, rollback, and reuse after an exception.
- **Lifetimes:** anything that points into a page or a rented buffer and outlives a `yield`, a safepoint or the page. Buffers returned twice, not returned on failure, or still used after being returned.
- **Concurrency:** caches and shared state used by several threads; Shared mode and several processes.
- **Checks:** any corruption, bounds or checkpoint check that was removed or weakened.
- **User compatibility:** code written for 5.0.21 must keep compiling and behaving the same.
- **Tests:** do the new tests fail when the change is wrong? Break the code on purpose in a few places and see whether a test notices. Is the oracle really independent of the new code?
- **Claims:** are the savings real, and are they measured against the right parent?
- **Simplicity:** code that is more complicated than its saving justifies.

## How to work
- Use your own worktree or clone, detached at the slice's head. Do not change the author's worktree or branch.
- Reproduce every defect you report with a small test or program that fails on the slice and passes on `ed0799232`. If you cannot reproduce it, say so and label it a suspicion.
- If you find a defect that is also on the parent, list it separately as existing. It does not block the slice.
- An approval is a good result if it is earned. Do not pad the report with style remarks.

## Rules
- Never run benchmarks on this machine, including BenchmarkDotNet and the allocation harness: it is the owner's workstation. Ordinary xUnit tests, including allocated-byte tests, are fine. Use filters; do not run the whole suite locally.
- Never stop, kill or remove containers or processes you did not start.
- Do not push, open PRs or issues, or comment anywhere. Do not fix the slice; report.
- Start no subagents. Keep temporary files out of the repository.

## Hand-over
- **Report:** `/tmp/litedb-proto/phases/r-perf-s<N>.md`. Verdict (approve, or changes needed), then findings by severity: blocking, minor, nit. For each: file and line, the input that shows it, expected and actual result, how you reproduced it, and a suggested fix. Then what you checked and found correct, and what you did not check.
- **Evidence:** `/tmp/litedb-proto/phases/r-perf-s<N>-evidence/`.
- **Final message, short:** the verdict, the number of findings per severity, and each blocking or minor finding in one or two sentences.
