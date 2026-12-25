cd ~/.t3/worktrees/LiteDB/t3-0d24b648-deda22d0053e3ec9
export REVIEW_REPO=~/.t3/worktrees/LiteDB/t3-0d24b648-deda22d0053e3ec9
t() { timeout 120 dotnet test LiteDB.Tests/LiteDB.Tests.csproj -f net8.0 -c Release --no-build --filter "$1" --logger "console;verbosity=detailed"; }
t "FullyQualifiedName~ZzReviewB_Tests&FullyQualifiedName!~Warning_under" > /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-opus-evidence/run2-all-but-deadlock.txt 2>&1
t "FullyQualifiedName~ZzReviewB_Tests.Warning_under" > /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-opus-evidence/run3-deadlock-alone.txt 2>&1
LITEDB_TEST_ADMISSION=unsafe-shared-storage t "FullyQualifiedName~ZzReviewB_Tests.Rebuild|FullyQualifiedName~ZzReviewB_Tests.Upgrade|FullyQualifiedName~ZzReviewB_Tests.AutoRebuild" > /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-opus-evidence/run4-control-ci-variable.txt 2>&1
