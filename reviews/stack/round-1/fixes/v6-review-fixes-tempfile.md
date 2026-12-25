# v6/review-fixes-tempfile

One commit, `274923d7f`, on `15992ab07` (fork). Tests and AOT programs only, no product code.

## Cause
`TempFile.Dispose` deleted the database and its log. The engine also creates `-shm`, `-lock` and `-readers` files, backups and `.litedb-admission` locks beside a database; those stayed (128 GB on one machine).

## Change
- `TempFile` is alone in its own directory `litedb-<guid>/test.db`; `Dispose` removes the directory, also after a failed test.
- A cleanup error still fails a test that passed (it means a leaked handle), but no longer replaces the error of a test that failed.
- Tests with own temp paths use `TempFile`: InvalidFile, LazyChecksumMigration, Issue2211, 2456, 2506, 2820, 2896, MapperDocumentCapacity, UniqueIndexStream, VectorIndexReview2.
- `LiteDB.AotTests` (assembly cleanup), `LiteDB.AotSmokeTests` and `LiteDB.AotBenchmark` remove their directories. Fuzz and ReproRunner tests left nothing and are unchanged.

## Evidence (Linux x64, private temp folder, empty before the run)
- Whole suite, net10.0: 45 of 45 groups, 9,422 passed, 0 failed. Left: 10 files in `litedb-artifacts`, the shared fixture cache, kept on purpose.
- net8.0: whole suite passed with an earlier version of the change (9,422); the tests changed after that passed again (119 in the last run, 0 files left).
- AotTests 99 passed, smoke test passed, Fuzz.Tests 146 passed, ReproRunner.Tests 45 passed: 0 files left each. Guards pass against `15992ab07`.

## Limits
- Windows (run 51677624060): net8.0 and net481 complete, 0 failed. Three net481 tests failed first on HTTP 503 of a fixture download and passed in the repeated job.
  No cleanup failed on an open handle. Left: the fixture cache, and 3 `litedb-coord-*.page` files (4 KB each) in net8.0. The same 3 stay on Linux; the coordinator
  leaves its page when it is killed or a test simulates that (`CoordinatorHost.Stop(crash: true)`), and deletes it on a normal stop. Not an open handle.
- A killed test host still leaves its files.
- `run-ci-tests.ps1` leaves its own `litedb-ci-<guid>` temp directory; not changed.
- `/tmp/.litedb-admission` keeps an empty lock file per database path that needed one there (about 641,000 on this machine); that is product behaviour, not changed.

## Merge notes
`git merge-tree` finds no conflict with af3112b2b (#3210) and with the fork heads of admission 093a53f7b, close 779c696ec, compat 6a06eda79, generator 190ba5b80, handles eb4ce0ddd, interrupts 71bc527a0, shared-open 512fdb481.
