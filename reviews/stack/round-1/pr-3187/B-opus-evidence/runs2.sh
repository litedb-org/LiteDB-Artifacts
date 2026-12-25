cd ~/.t3/worktrees/LiteDB/t3-0d24b648-deda22d0053e3ec9
export REVIEW_REPO=~/.t3/worktrees/LiteDB/t3-0d24b648-deda22d0053e3ec9
b() { timeout 300 dotnet build LiteDB.Tests/LiteDB.Tests.csproj -f net8.0 -c Release -v q -nologo; }
t() { timeout 100 dotnet test LiteDB.Tests/LiteDB.Tests.csproj -f net8.0 -c Release --no-build --filter "$1" --logger "console;verbosity=detailed"; }
A="FullyQualifiedName~ZzReviewB_Tests.AutoRebuild"
b > /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-opus-evidence/build-head.txt 2>&1
t "$A" > /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-opus-evidence/run5-autorebuild-head.txt 2>&1
LITEDB_TEST_ADMISSION=unsafe-shared-storage t "$A" > /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-opus-evidence/run6-autorebuild-control.txt 2>&1
git checkout -q --detach 15992ab07
b > /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-opus-evidence/build-top.txt 2>&1
t "FullyQualifiedName~ZzReviewB_Tests&FullyQualifiedName!~Warning_under" > /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-opus-evidence/run7-top-15992ab07.txt 2>&1
t "FullyQualifiedName~ZzReviewB_Tests.Warning_under" > /tmp/litedb-proto/reviews/stack/round-1/pr-3187/B-opus-evidence/run8-top-15992ab07-deadlock.txt 2>&1
git checkout -q --detach bb3e305e0b527af61bfda39fa0da8baf7c16f63c
