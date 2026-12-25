# Review of PR #3147, focus D

Base: `d1492819fb35e01df38422fbe9a15b3159decb63`
Head: `5f71605a3b3be6efafde14a59b419d86af685556`
Top checked: `bce0a54311c34aaa993d814577a725a2c11b23b6`

## Findings

### The file-replacement safety test passes for reasons unrelated to the active transaction handle

- **Severity:** medium (safety-proof gap)
- **Location:** `LiteDB.Tests/Internals/TransactionHandleSharedProcess_Tests.cs:99` at the PR head and unchanged at the top of the stack.
- **Steps / wrong result:** `Open_handle_excludes_file_replacement_and_rekey_without_mutation` starts a separate `HandleProcess` that already owns the Shared file, then calls `new LiteDatabase(file)` and `Rebuild` and accepts `Assert.ThrowsAny<Exception>`. The assertion does not require the exception to be the handle's admission refusal (or even a timeout), and the test never establishes a control where the same rebuild succeeds after the holder releases the handle. A direct open can fail solely because a Shared process is present, so the test still passes if handle lifetime no longer excludes replacement, or if the rebuild fails for an unrelated protocol/open reason. The unchanged bytes assertion only shows that this particular failed call did not mutate the file.
- **Expected:** The test should demonstrate the handle-specific contract: an already-open ordinary facade's rebuild must fail with the documented refusal/timeout while the handle is active, then the same rebuild must succeed after commit/disposal and leave the expected rekeyed file. A control without an active handle would also distinguish mixed-protocol refusal from handle exclusion.
- **Evidence:** Source inspection of the test; no product behavior is asserted beyond `Exception` and unchanged bytes. The exact test could not be executed because this worktree lacks restored `net8.0` assets; the build command waited for the shared lock and then failed before compilation when run with `--no-restore`.
- **Confidence:** traced.
- **Proposed fix:** Use an existing Shared facade (or otherwise isolate the handle from the ordinary open) and assert the exact documented error code/reason for the active-handle rebuild. After completing the handle, run the rebuild and verify the password/file replacement succeeds; retain a no-handle control to prove the failure was caused by the active handle.

## Already gone at the top

None found in the focus area.

## Read and checks

Read the reviewer brief, `AGENT-RULES-sol.md`, the complete PR diff in product-file order, the transaction-handle client and engine code, Direct host and Shared mutex/ownership/turnstile/registry/disposal code, all added transaction-handle tests, the changed CI workflows/scripts, `docs/transaction-handles*.md`, and the top-stack changes relevant to transaction handles. Ran `python3 .github/scripts/test_compose_repro_matrix.py` (24 tests passed), `python3 .github/scripts/test_ci_partition_capacity.py` (3 tests passed), `python3 scripts/check-handle-inventory.py` (PASS), and `git diff --check` (one trailing-whitespace line in added `TransactionHandleRawEngine_Tests.cs:84`). The focused `dotnet test` attempt was blocked by the shared build lock and then failed before compilation because this worktree has no restored assets and the SDK has no .NET Framework 4.6.2/4.8.1 targeting packs. No full suite, stress run, benchmark, push, or PR operation was performed.
