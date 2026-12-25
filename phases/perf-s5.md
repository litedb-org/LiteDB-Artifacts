# Slice 5: LINQ translation cache for generated collections

Branch `v6/wip-perf-s5`, one commit `ff058226185d43957704663c181489d28445043f` on slice 4 (`5abf878b9`).

## What changed and why it is safe

- Each mapper gets a second `LinqExpressionCache` for generated collections, created by its first generated query
  (`BsonMapper.GeneratedLinq.cs`, new). It uses the same shape keys, member checks and 256-entry limit as the runtime one.
- **Isolation.** The cache belongs to one mapper and one way of mapping, so two mappers, two maps, or a runtime and a
  generated query on the same mapper cannot share an entry. Mapper clones start with an empty cache.
- **Captured values.** Entries hold types, members and positions, never values or closures. Values are read on every call.
- **Same conversion and refusals.** Translation and cached binding both call one new method,
  `LinqExpressionTranslator.SerializeCaptured`. Captured strings keep their exact text whatever `TrimWhitespace` says, as before.
- **Same exceptions.** A direct translation lets `InvalidOperationException` through unwrapped; a cached generated query
  now does too.
- **Member checks** compare with the generated map's own field name. The runtime rule for abstract ids would have
  consulted runtime maps.
- **Shapes that cannot be reused** (enum stored by name, `StringComparison.Ordinal`, captured indexes) are remembered as
  such. Without that, each repeat cost about 320 B more than before the slice.
- **A lambda's parameter list is no longer read on a hit**, in either cache. Reading it allocates 56 B on every new tree.
  Whether captured values may use model mapping is now stored in the cache entry, whose key includes the root type.
- The trim suppression for captured values now sits on that one method, and its justification is correct again.

Small edits outside the plan's two files: `LinqMemberGuard.cs`, `LinqExpressionTranslator.Bind.cs`, `.Mapping.cs`.

## Tests

- `GeneratedLinqCacheFuzz_Tests`: 400 random shapes x 3 value sets x 2 calls, for both enum settings and both orders,
  compared with direct translation: source, metadata, parameters, exception type and exception text.
- `GeneratedLinqCache_Tests` (14): A/B/A values, 32 captured values under each trimming setting, settings changed between
  calls, refusal after cached native values, unregistered members, throwing converters and getters, mapper isolation,
  changed member metadata, abstract ids, concurrency, and no captured object kept alive.
  On slice 4 the 12 that describe behaviour pass and the 2 that need the cache fail.
- `GeneratedLinqCache_Tests.Allocation.cs`: 5 cases that fail on slice 4 and pass here, plus 3 showing that shapes the
  cache cannot serve cost no more than a translation, and 2 showing that a hit does not expand a new tree (both fail on
  slice 4).
- AOT smoke app: new step [3.21] repeats queries with new captured values and ends with a refusal.

Bytes per translation of an existing lambda, slice 4 -> slice 5 (net8.0; net10.0 is the same after, slightly lower before):

| Query | Before | After |
|---|---:|---:|
| `x.Score == low` | 4,026 | 696 |
| `x.Name.StartsWith(name)` | 4,926 | 888 |
| `x.Score >= low && x.Score < high` | 8,282 | 1,256 |
| `x => x.Name` | 1,714 | 240 |
| `x.Score == source.Values.First()` | 5,127 | 864 |

## Checks

- Release build of the solution: 0 errors, the same warnings as the parent.
- Focused tests: 1,647 passed on net8.0 and on net10.0. `LiteDB.AotTests`: 96 passed.
- As a Native AOT binary (local test host, net8.0 and net10.0): the 28 new tests passed.
- `scripts/validate-aot-feature-parity.sh` locally on net8.0 and net10.0: passed, no trim or AOT warnings, identical
  output from the regular, trimmed, Native AOT and whole-library builds.
- Coverage, fault points, reachability, contracts, size, regression proof and net proof: passed.

## Public API

None added or removed.

## Decisions (mine, not the owner's)

- A separate cache per mapper instead of one cache with the mode in its key.
- Only the generated cache remembers shapes it cannot reuse. In the runtime cache only the 56 B read above changed.

## Findings, not changed

- On runtime-mapped collections a cached query wraps an `InvalidOperationException` from a converter or getter in
  `NotSupportedException`, while the first call throws it unwrapped. This was so before.
- Enum comparisons with enums stored by name (the default) are translated on every call, for runtime and generated
  collections alike. They were before.

## Allocation report

- First run, `JKamsker/LiteDB` 51202850834, on the first version of this commit (`349dbf48f`): it showed a real +56 B on
  runtime-mapped `projection_range` and `order_by_top10`. That version read the lambda's parameter list on every hit.
  Fixed as described above, and the commit was amended.
- Final run, `JKamsker/LiteDB` 51225084254 (success): baseline `3280856ad`, candidate `be6bf2805`.
  The final commits differ from these in tests, the test host and the publish-time check described below. A cache hit runs the
  same code, so the report was not repeated.

Bytes per operation:

| Row | net8.0 | net10.0 |
|---|---:|---:|
| generated small query_index_eq | 26,431 -> 23,247 | 26,413 -> 23,191 |
| generated small exists_index_eq | 24,944 -> 21,759 | 24,925 -> 21,704 |
| generated small projection_range | 145,062 -> 136,480 | 144,385 -> 135,708 |
| generated small count_filter | 7,378,978 -> 7,375,494 | 7,379,320 -> 7,375,533 |
| generated small order_by_top10 | 9,415,374 -> 9,413,726 | 9,050,866 -> 9,049,187 |
| mapped small query_index_eq | 23,351 -> 23,295 | 23,223 -> 23,167 |

Rows with a higher median, of 148 per framework (net8.0: 41 lower, 106 equal; net10.0: 30 lower, 111 equal):
- net8.0: `doc/heavy/query_index_eq` +8 B.
- net10.0: six `doc` rows by 17 to 375 B (at most 0.25%). For these and the net8.0 row, the ranges of baseline and candidate overlap.
- net10.0: `mapped/heavy/projection_range` +40 B on 1,227,043 (0.003%). Its two candidate processes measured +24 and +56, so
  the ranges do not overlap. I take it for process-to-process variation: slice 4 alone differs by 112 B between two processes
  on `mapped/small/projection_range`, and the same row is 56 B lower here on net8.0. I did not trace it further.

## Hosted CI (covers slices 4 and 5)

- 51202791966 on `349dbf48f`: cancelled by me when the allocation report showed the +56 B; 31 jobs had passed.
- 51225079949 on `be6bf2805`: one real failure, `Native AOT parity (ubuntu-24.04-arm, net8.0, shard 1/2)`, after which I
  cancelled the rest. My test `Cached_queries_do_not_expand_new_expression_trees` found 72 B where the JIT gives 0. A probe
  without LiteDB shows the same 72 B: Native AOT sets up an accessor when a new `FieldInfo` is first read. The test now
  checks directly that a translation leaves the parameter list unread, and still fails on slice 4.
- 51232420945 on `695665da5` (the reviewed head): **green at the first attempt**, 35 jobs passed, none failed. 4 were skipped because
  a dispatch at this tier does not run them: macOS build, macOS tests, Linux ARM64 tests and repro-runner. The Native AOT jobs
  on macOS and Linux ARM64 did run.

- 51261978171 on `ff0582261` (the final head), attempt 1: one failed job, `Native AOT parity (ubuntu-24.04-arm, net8.0, shard 2/2)`.
  `Issue2814_Tests.Finite_concurrent_readers_do_not_allow_WAL_growth_far_beyond_checkpoint_budget` reached a WAL peak of 2,550 pages
  (limit 800), and 2,342 on the script's own retry. The JIT run in the same job passed. What I found:
  - **No sign that these slices cause it.** I ran the test as a Native AOT binary (net8.0, linux-x64, 4 cores, temp folder in RAM) with 8, 12 or 24
    busy loops on the same cores, alternating parent `ed0799232` and `ff0582261`. Over 800 pages: parent 2 of 169 runs (max 1,004),
    slices 2 of 169 (max 905). Medians per load: 246/319/347 on the parent, 212/305/345 on the slices. Without load, both stay
    at 101 pages in nearly all runs and never exceed 800.
  - **First explanation, wrong for this failure** (see the next section)**.** The test needs a checkpoint to get in between four readers that never pause. When threads do not get CPU time, the
    attempts fail and back off to one per second. This is the mechanism in `f-issue2814-macos.md`; its longer wait is in this base and
    makes the failure rarer, not impossible.
  - **Not shown.** I did not reproduce peaks as high as 2,550, and I had no ARM64 machine. All my excursions needed CPU load, while the
    script's own retry failed with no other test running.
  - **My decision, on a reason that did not hold:** I re-ran the failed job once, taking the runner for starved because the suite took 609 s
    against 347 and 338 in the green runs. That comparison is wrong: shards take every n-th class by name, and the new class
    `LinqCacheUnloading_Tests` moved others between shards (shard 1/2 went from 550 to 267 s). Publishing was 1.6 to 1.8 times
    slower, but green jobs were as slow. An infrastructure fault is therefore **not proven**, and the brief allows a re-run only for one.
- 51261978171, attempt 2 (only that job, same commit): **green**; the run now has 35 jobs passed and the usual 4 skipped. The test passed
  the first time, on a runner that published as slowly as the one in attempt 1. So the failure is intermittent.
- **Answered:** how often this test fails on ARM64, and why. See the next section.

## Issue2814 on ARM64: a product defect, older than the slices

**A read lease is sometimes never returned on ARM64. After that no checkpoint can empty the WAL until the database is closed.**

### Rates (run `JKamsker/LiteDB` 51337061383, one ubuntu-24.04-arm job, 4 cores, net8.0, sides alternating)

The original, unchanged test; failures are peaks over 800 pages:

| | parent `ed0799232` | slices `ff0582261` |
|---|---|---|
| Native AOT, alone | 3 of 175 | 2 of 175 |
| Native AOT, the failed job's test shard beside it | 13 of 200 | 9 of 200 |
| JIT, alone | 0 of 90 | 0 of 90 |
| JIT, test shard beside it | 0 of 100 | 0 of 100 |

- The difference between the sides is within chance (16 against 11 of 375). JIT uses LSE atomics on this processor; see below.
- In CI nothing ran beside the test: the Native AOT host runs tests one after another, and the retry ran alone.
- A probe copy of the workload counted attempts through the existing `CheckpointOutcome` and `CheckpointStage` hooks. No library code was changed.
  Every probe run over 800 pages, on every ARM64 build, ended with a leaked lease; CPU steal was 0% throughout.

### Can the log grow without limit? Yes

- After a leak every attempt fails and the log grows with each write. With 16,000 instead of 1,000 inserts one run reached 32,936 pages
  (257 MiB); its log was not emptied again for the last 164 s, to the end. Without a leak the same workload stays at 101 pages.
- Leaks add up. By the code, 100 of them exhaust the transaction slots, and every new transaction then fails with "Maximum number of
  transactions reached". The registry logic alone did reach that; LiteDB itself was not run that far.
- By the code, anything that needs exclusive access, such as Rebuild, also waits for the leaked lease and times out.
- No data was lost: every failing run had read all documents back after a reopen before it failed on the peak.

### Cause

- `TransactionMonitor.ReleaseTransaction` returns the lease only if `TransactionRegistry.Remove` returns true. `Remove` compares the reference
  returned by `Interlocked.CompareExchange` with the transaction. On ARM64 the swap sometimes succeeds and the comparison is still false.
- Shown without LiteDB (`probe/cas`), 4 threads, removals wrongly reported as failed; in every case the entry was gone:

| | .NET 8 | .NET 10 |
|---|---|---|
| Linux ARM64, Native AOT | 10 of 253 M | 4 of 219 M |
| Windows ARM64, Native AOT | 12 of 307 M | 2 of 250 M |
| Linux ARM64, JIT with `DOTNET_EnableArm64Atomics=0` | 4 of 264 M | 4 of 242 M |
| Linux ARM64, JIT | 0 of 723 M | 0 of 716 M |
| Linux ARM64, Native AOT built with `IlcInstructionSet=lse` | 0 of 757 M | 0 of 343 M |
| Linux x64, Native AOT | 0 of 926 M | 0 of 665 M |

- With 16 threads on Linux ARM64, and in one of two runs on Windows ARM64, Native AOT on .NET 8 leaked all 100 slots and stopped.
- Objects that the garbage collector never moves: no misses in any run. Deciding by an `int` instead: no misses in any run.
- This is the instruction sequence of the open .NET bug dotnet/runtime#135525 (milestone 12.0): without LSE atomics the collector loses track of the compared
  reference. That report describes a swap that did not happen; here it did, so it may be a second symptom rather than the same one.
- LiteDB itself, run 51337259866: JIT with LSE switched off leaked in 65 of 368 probe runs and failed the original test 1 of 147 times on each side.
  Native AOT with LSE leaked in 0 of 96 of the heavy runs (2 cores, 16 readers).

### Who is affected

- Native AOT on Linux and Windows ARM64 with the default settings. Ordinary JIT on ARM64 processors without LSE, for example the Cortex-A72 of a Raspberry Pi 4;
  that is concluded from the switched-off test, not measured on such a device. Not x64.
- **macOS was not measured:** both jobs were cancelled without output.
- `dev` has the same `Remove`. 5.0.21 used a lock here, so this is a regression from 5.x.

### Smallest fix (not built)

- Let an `int` on the transaction decide who removes it: `Add` sets it to 1 before publishing; `Remove` starts with
  `if (Interlocked.Exchange(ref transaction._registered, 0) != 1) return false;`, then clears the slot that holds the transaction and lowers the count.
  `Close` has to claim the same way. The standalone version of `Remove` had no misses in any run.
- Two more places need the same care, found by reading only: the push loops in `DirectFacadeLifetime` (finalizer) and `SharedReaderCleanup.Abandon`. A false
  failure there links an entry to itself; `DirectFacadeLifetime.Drain` would then loop forever. The compare in `LinqExpressionCache.Publish` and
  `AsyncManualResetEvent.Reset` only repeats and does no harm.
- Regression test: this workload as Native AOT on ARM64 with 16 readers, checking that no lease is left once the readers have stopped.
  It leaked in 25 of 26 runs of about 35 s.

### Corrections and leftovers

- Not a starved runner and not a slow machine. The peaks I produced earlier on x64 under CPU load are a different, temporary effect: the log is emptied again.
- Raw data, summaries and probe sources: `perf-s5-2814-evidence/`. The branches `v6/wip-probe-2814-arm64`, `-lse` and `-platforms` on the fork are deleted.

## After the review (`r-perf-s4-s5.md`): unloadable assemblies

- **Fix.** Neither LINQ cache publishes a shape that names a type or member of a collectible assembly (`LinqQueryShape.IsCollectible`).
  It runs only just before publishing, for templates and for the "cannot be reused" mark. On netstandard2.0 nothing changes.
- **Only types are asked** (node type, declaring type, generic method arguments), not `MemberInfo.IsCollectible`. Under Native AOT
  on .NET 8 that property is true for every member, which would have switched the cache off there. Measured with a small program.
- **Cost.** Queries from an unloadable plugin are translated on every call. For runtime-mapped collections that is new: until now
  they were cached and kept the assembly loaded.
- **Tests** (`LinqCacheUnloading_Tests`, 12 cases, net8.0 and net10.0): a second copy of the test assembly in a collectible context
  queries an application's collection; the context must unload while the mapper stays in use. On `695665da5` they fail for
  both kinds of collection (10 of 12 cases), apart from the two shapes the runtime cache never stored. Removing any part of the check fails a case.
- **Runtime-mapped collections unload now too** for these queries.
- **Remaining, not LiteDB's.** If a captured value calls a method of the plugin, or a method with a plugin type as generic argument,
  the assembly still does not unload. This is the same on slice 4, and with `System.Linq.Expressions` alone without LiteDB:
  .NET's expression interpreter keeps it. For this case the test only checks that nothing is cached.
- **Native AOT.** These 12 cases need an assembly file, so they are listed in `known-aot-differences.tsv` under the existing category
  `test-loads-assemblies`. The other 67 LINQ cache tests pass there, on net8.0 and net10.0, so caching still works.

Local proof on the final heads: 1,663 focused tests on net8.0 and on net10.0, `LiteDB.AotTests` 96, the AOT feature-parity script on
both frameworks, a Release build with 0 errors and the same warnings, and the guard scripts against each commit's parent.
