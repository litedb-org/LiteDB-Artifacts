# usage: focused.sh <worktree> <test filter> [lines]
cd $1
dotnet build LiteDB.Tests -c Release -f net8.0 -p:TestingEnabled=true 2>&1 | grep -E " error |Elapsed" | sort -u | head -5
dotnet test LiteDB.Tests -c Release -f net8.0 --no-build -p:TestingEnabled=true --settings tests.runsettings --filter "$2" 2>&1 | grep -vE "xunit|^\s+at (System|Fluent|Invoke)" | grep -A14 -E "^  Failed|Failed!|Passed!" | head -${3:-120}
