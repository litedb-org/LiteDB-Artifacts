S=$1; cd ~/.t3/worktrees/LiteDB/t3-53b7d174-a5fc0cb513e8a8ee
dotnet build LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true -v q > $S/mbuild.log 2>&1 || { echo BUILD FAILED > $S/mut.log; tail -5 $S/mbuild.log >> $S/mut.log; exit 1; }
: > $S/mut.log
t(){ echo "### mut=$1 filter=$2 $(date +%T)" >> $S/mut.log; LITEDB_ZMUT=$1 timeout 110 dotnet test LiteDB.Tests/LiteDB.Tests.csproj -c Release -f net8.0 -p:TestingEnabled=true --no-build --settings tests.runsettings --filter "$2" 2>&1 | grep -E "^\s+Failed |Passed!|Failed!|Error Message|Aborted|No test|Assert|Expected" -A1 | cut -c1-260 >> $S/mut.log; }
