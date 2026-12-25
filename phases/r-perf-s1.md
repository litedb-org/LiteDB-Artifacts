# Review of slice 1: walk the index without creating node objects

- Reviewed: `v6/wip-perf-s1` = `05b4ca24d`, against its parent `ed0799232`.
- Evidence: `/tmp/litedb-proto/phases/r-perf-s1-evidence/` (`program/` has the comparison programs, `results/` the output).

## Verdict: approve

No blocking finding. I found no input for which the slice and its parent differ in result, order, exception or stored bytes.

| Severity | Count |
|---|--:|
| Blocking | 0 |
| Minor | 1 (missing test coverage; the code is correct) |
| Nit | 1 |
| Existing defect, also on the parent | 1 |

## Findings

### Minor 1: two checks for damaged nodes at the end of the page buffer have no test
- **Where:** `LiteDB/Engine/Structures/IndexNodeCursor.cs`: `CheckLinks()`, called from the constructor, and the last line of `TryGetSimpleKey` (`return start + length <= this.KeyStart + available;`).
- **What:** I removed each check in turn. All 96 tests in the new and changed test classes still passed, both times.
- **Input that shows it:** an index page that is last in its buffer array, with a node whose level count or key length reaches past the end of the array. The tests never damage a node there.
- **Expected and actual:** with the slice as written, the result equals the parent. Without the checks, the error changes:
  - Without `CheckLinks`, 196,264 of 640,000 outcomes differ (`IndexOutOfRangeException` instead of `ArgumentException` or `ArgumentOutOfRangeException`).
  - Without the length check, 2,053 differ (another message). `CheckKey` would then also accept a linked neighbour whose key runs past the buffer. I read that from the code and did not run it.
- **Reproduced with:** `program/Edge.cs` and `program/mut.py`.
- **Suggested fix:** add a test that builds an `IndexPage` on the last 8 KB of an array, damages the level count and key length near the end, and compares `CompareKey` and `GetIndexNode` with `IndexWalkModel.Node`. `Edge.cs` can be used as a start.
- **Related:** the random damage test in the repository covers `Find` only. `AddNode` and delete have fixed cases. The author's wider random run is not in the repository. My version is `program/Damage.cs`, if you want to keep one.

### Nit 1: unclosed doc comment
`LiteDB.Tests/Internals/IndexWalkCorruption_Tests.cs:34` has a lone `/// <summary>` above `First`. Remove it.

### Existing defect, not caused by this slice: a vector in an ordinary index blocks the collection
- **Input:** a scalar index on `$.k`, then insert a document whose `k` is a `BsonVector`.
- **Result, the same on parent and slice:** the insert succeeds. After that, inserting another vector, deleting either document, ordering by `k`, dropping the index and dropping the collection all throw `NotImplementedException`. Reading by `_id` still works.
- **Cause:** `WriteIndexKey` writes type byte 100. `ExtendedLengthHelper.ReadLength` keeps only 6 bits, so it reads type 36, which does not exist.
- **Reproduced with:** `results/vector.txt`.
- **Suggestion:** this deserves its own issue. One quick search of the litedb-org tracker found none. I did not check whether 5.0.21 has the defect.

## Answers to the seven questions

### 1. Key order: identical in every pair I compared
I ran one program against the parent's own comparer and against the slice, and compared the output byte by byte: 4,560,000 pairs per run.

- **Runs:** the .NET 8 and .NET 10 libraries on their own runtimes and the .NET Standard 2.0 library on .NET 8, each with ICU and in invariant globalization mode. All 6 were identical.
- **Collations:** 19, over 10 cultures (including Turkish, Japanese, Thai and Hungarian) with all common compare options.
- **Values:** all the cases you listed. That includes NaN with other bit patterns, numbers around ±2^53 and `long.MaxValue`, decimals of every scale, isolated surrogates, cut UTF-8 sequences, and strings that differ only in case, normalization or ignorable characters.

By reading: numbers go through the same `BsonNumberComparison`, Guid through the same `Guid.CompareTo`, and ObjectId through one shared method.

### 2. Long strings and invalid UTF-8: same result as before
- A key has at most 1,023 bytes and lies within one page, so it never spans two buffers.
- Both versions decode with `Encoding.UTF8`, which puts U+FFFD in place of invalid bytes. That never gives more characters than bytes, so the stack buffer is large enough.
- A string whose stored length runs past the buffer array takes the old decoding path and throws the old error.

### 3. Lifetimes: safe
- **The page stays valid during a walk.** A snapshot keeps every page it has read until `Clear`, which only a safepoint or disposal calls. A write snapshot loads writable copies from the start, so no page is swapped later.
- **`AddNode`:** page allocation and any defragmentation happen before the first cursor is created. The free-list update comes after the last use.
- **`DeleteSingleNode`:** both links of a level are read before either neighbour is written. The node is deleted after the loop.
- **After a `yield` or safepoint,** callers read the key, data block, next node, slot, position and level-0 links. The node owns all of these.
- **Upper links** are now read from the page. Only delete, inside the walk, and the fuzz verifier use them. In a production build nothing would stop a future caller from reading them after a safepoint; test builds do report it.

### 4. Loop and corruption checks: all present, raised at the same point
- I ran 24,000 operations (add, delete, delete list, scan, find) on 6,000 small indexes, most of them with random damage. Results, error types, messages, page bytes and page counters after each operation were identical to the parent.
- The run reached loops, missing pages and slots, bad lengths, missing levels, unknown key types, damaged documents and empty links.
- 640,000 more comparisons on damaged nodes at the end of the buffer were identical, on both the .NET 8 and the .NET Standard 2.0 library.

### 5. `ENSURE` overloads: no call changed meaning
- I had the compiler report the overload chosen at every call, on both commits. Of the 34 calls that used the `params` overload, 21 now use the one-argument and 11 the two-argument version. The 2 calls with three arguments stay on `params`.
- All other calls keep their overload. Two duplicate checks were merged into one, and `Get`'s checks moved to a new file.
- Arguments were always evaluated before the call, and still are. Only the boxing and the array are gone.

### 6. `DiskReader`: no change in behaviour
Streams were already opened on the first read of each file on the parent. The slice only delays creating the `Lazy` object.

A trace of opens, closes, results and errors is identical on both. It covers a file replaced and extended before the first read, a failed open and its cached error, reading past the end, use after disposal, and a closed pool, for readable and writable pages. Encrypted files ran in the end-to-end comparison. I checked read-only files by reading only: the stream factory did not change.

### 7. The three changed tests still check what they claim
- `Add_and_delete_allocate_only_their_nodes` only gets a page with room first. Its limit is unchanged, and it fails on the parent for all six key types.
- `Delete_reports_a_neighbour_without_the_level` now makes sure it has a three-level node. It caught my removal of the level check.
- `Damaged_decimal_key_is_reported` now adds `0m`. The damaged node is first in the index, so level 0 always reaches it.

I repeated the corruption, ownership and allocation classes with changing skip levels: 61,503 runs, 0 failures.

## What else I checked
- **End to end:** random inserts, upserts, updates, deletes, transactions, rollbacks, index and collection drops, checkpoints and queries through the engine.
  - 10 seeds on .NET 8 and .NET 10, covering all three storage modes, 8 collations and encrypted files, plus 5 seeds on all three library builds.
  - All results and errors were identical. In unencrypted files, every page was identical except the header page.
  - In the file I compared byte by byte, the header differed only at positions that also differ between two parent runs.
- **Deliberate breaks:** I broke the code in 19 places. The new tests caught 14. Of the 5 they missed:
  - Two lost dirty flags are caught by existing tests.
  - Two are Minor 1.
  - The last skips validating the key of `last` before it is linked. I consider that one harmless.
- **Claims:** all 23 allocation tests fail on the parent. The 25 corruption and model tests pass there, so the model is a valid oracle. All 148 rows in both allocation tables went down. CI `51207738145` succeeded on the final head (35 passed, 4 skipped).
- **API:** no new public member.

## Not checked
- .NET Framework and Windows (its own string comparison), macOS and ARM64 were not run by me. .NET Framework uses the .NET Standard library, which still decodes strings.
- Shared mode, several processes and several threads: I relied on CI and on reading. The slice adds no shared state.
- Speed: not measured, as the rules require.
- The merge with slice 2.
- My longer end-to-end run was planned for 24 seeds and reached its time limit after 10. Only the finished 10 count.

## Side effect to know about
A stray command of mine copied one file into `/tmp/x`, an existing empty directory that is not mine. I removed that file; nothing was overwritten.
