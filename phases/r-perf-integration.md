# Review of the performance integration, step 1 (slices 1, 2, 3)

- **Reviewed:** `v6/perf-sourcegen` at `6e4acc71a`, base `ed0799232`; slice 2's changes from `f6aa66317` to `0fc4d7c98`.
- **Evidence:** `/tmp/litedb-proto/phases/r-perf-integration-evidence/` (README lists the files).

## Verdict: changes needed, in tests only

I found no defect in the library code. One new test fails on every 32-bit job that has finished in Full CI, so the branch cannot become green as it is.

| Severity | Count |
|---|--:|
| Blocking | 1 (a test limit) |
| Minor | 1 (missing test; the code is correct) |
| Nit | 2 |

## Blocking

### 1. `A_started_sequence_allocates_only_the_id` fails on 32-bit
- **Where:** `LiteDB.Tests/Engine/WritePathAllocation_Tests.cs:73`, limit on line 76. From slice 3.
- **Input:** the test in an x86 process.
- **Expected:** less than 3,200 bytes for 200 calls of `SetSequence`. **Actual:** 5,600 bytes, 28 per call.
- **Seen in:** Full CI `51258419708`, Windows 2022 x86 on .NET 8, 9 and 10. It is the only failed test in those three jobs. The three x86 jobs on `windows-latest` were still running when I wrote this.
- **Cause:** a 32-bit process cannot write a `long` atomically, so `ConcurrentDictionary<string, long>.TryUpdate` creates a new node each time. By my count such a node is 28 bytes on x86. This is my explanation: I have no x86 runtime here. On x64 I could only show the same mechanism with a value type that is too large to be atomic (`trydictionary.log`).
- **Why nobody saw it:** slice 3's own CI run had no x86 jobs, because the default tier leaves them out.
- **Impact:** results are correct. The base used the same dictionary, so I expect it to pay for the node too.
- **Fix:** allow for the node when `IntPtr.Size == 4`, with a comment, for example 48 bytes per call instead of 16. Keep 16 on 64-bit. Check that the new limit still fails on the base in an x86 process. The second limit in this test (line 82) has not been reached on x86 yet, because the first one fails before it.

## Minor

### 2. No test notices when the pooled element arrays are not cleared or not returned
- **Where:** `LiteDB/Engine/Services/Snapshot.CompactPrecheck.cs:39` (new in the integration) and `LiteDB/Engine/Storage/CompactDocumentWriter.cs:63` (slice 2).
- **The code is correct.** These broken versions still pass all 514 tests of the affected areas:

  | Broken on purpose | What it would do |
  |---|---|
  | precheck returns its array uncleared | names and values of user documents stay in the process-wide pool |
  | encoder returns its array uncleared | the same |
  | precheck never returns its array | 432 bytes per attempt instead of 152; the limit is 500 |

- The last row also means that the saving the integrator added by renting the array has no test of its own.
- **Fix:** add `RevPool_Tests.cs` from the evidence folder (one theory, two cases). It passes on `6e4acc71a` and catches all three on net8.0 and net10.0.

## Nits
- **`BufferReader.Compact.cs:19`:** a damaged decimal in a compact document now reports "Invalid decimal flags in BSON value." The document is not BSON. "Invalid decimal flags." would fit both callers, but changes the existing text for BSON documents.
- **`CompactDocumentReader.cs`, `Open`:** without `_schemaId = 0`, an error could name the schema of an earlier document. No test notices when that line is removed.

## 1. Slice 2 after its review
Every finding is fixed, apart from one test that cannot exist. I found nothing new that is wrong.

| Finding in `r-perf-s2.md` | Result |
|---|---|
| 1. Allocation test fails alone | Fixed. The class passes alone, 3 runs on each framework. |
| 2. 135 MB for a damaged document | Fixed: 2.0 MB for the same payload. Removing the cap makes the new test fail, for whole and for projected reads. |
| 3. Cursor misuse is silent | Fixed. All misuses in the review's table are refused, in every build. I removed four of the checks one at a time, and tests failed each time. |
| 4. Three checks without a test | Two have a test now, and it catches the removal. The third cannot be tested, as the author says: both encodings are the same strict UTF-8. |
| Nits | Both fixed, and tests notice when either is undone. |

- **Damage is never reported as misuse:** the new exception did not appear in 60,000 reads of damaged payloads or in my 1,500 damaged files.
- **Misuse is not reported as damage:** making the engine treat it as damage fails 32 tests.
- **Still true for slice 6:** user code must not run inside a consumer, because its exceptions would be reported as a corrupt document. The author documents this.

## 2. The combination

### Precheck
- **Ownership:** correct on every path.
  - The schema catalog is loaded before the array is rented, so a damaged catalog cannot leak an array.
  - Everything after the rent is inside `try`/`finally`.
  - The callback only updates a table under a lock. It does not call back into the precheck or the encoder.
- **No document data left behind:** 6 threads made about 36,000 writes with rollbacks and failures. I inspected 200 pooled arrays after every 50 writes: none contained data and none was handed out twice. The same check finds thousands on a build that does not clear.
- **Same decision as the encoder:** 400,000 random scalar documents, a third of them against a wider stored schema. The precheck refused 202,173, and the encoder would have accepted none of them. The closest was one byte short of being accepted, so the rule is exact. Same result with the .NET Standard 2.0 library.

### `DataService.cs`
- **Checks:** all checks of the base are still there. Slice 1 reads the block through `ReadBlock`, slice 2 disposes the write plan on every path. The two do not touch the same lines.
- **Damaged files, reads and writes:** 1,500 files with damaged slots, block lengths, block links (also to themselves), payloads and schema pages. On each file I ran 5 queries, 40 inserts, updates, deletes, upserts and lookups, 3 more queries and a checkpoint, partly in one transaction and partly with an 8-page limit.
  - 72,509 results, 24,372 of them errors. Rows, exception types, error codes and the pages written afterwards are identical to the base.
  - 668 lines differ only in message text or inner exception.
  - The .NET Standard 2.0 library gives the same counts.
- **Rebuild:** 250 damaged files, identical contents and identical recorded errors.

### The 71 messages
The claim is right: 71 differ from the base, and none differs from slice 2 alone. My own 72,509 results also show no difference from slice 2 alone.

| Change | Count | Judgement |
|---|--:|---|
| The message names the real schema instead of "schema 0" | 51 | Better. The base failed before it had read the schema number. |
| Decimal text | 20 | Slightly misleading, see the first nit |

In my own run, 12 results (from 2 of the 1,500 files) now report another cause, for example "Missing schema or fingerprint mismatch: 5888" for a block that links to itself. The reader decodes the wrong bytes before it reaches the broken block. The document address in the message is still right, so I would leave it.

### Allocation tests
The integrator's claim is right. With one slice removed, exactly that slice's tests fail, on net8.0 and net10.0: 23 for slice 1, 10 for slice 2, 6 for slice 3. The measured 152 bytes are right too. The exceptions are findings 1 and 2.

### Other checks
- 11,200 random queries are identical to the base, and 108 paused queries during writes were all correct.
- Slices 1 and 2 are in the branch as claimed. Slice 3 differs from its own branch only where the log says so.

## Existing gap, not caused by the slices
Removing the loop check in `DataService.TryRead` fails none of the tests I ran. My damaged files did not reach it either, because reading stops at the document's length.

## Not checked
- **Full CI was still running.** At my last look, three x86 jobs had failed (finding 1) and others were open. Fuzz smoke had passed. I did not look at the numbers of the allocation report or the speed comparison.
- .NET Framework, macOS and ARM64 beyond hosted CI.
- Damage inside encrypted files, several processes in Shared mode, and crash recovery.
- Slices 1 and 3 on their own, as instructed.
