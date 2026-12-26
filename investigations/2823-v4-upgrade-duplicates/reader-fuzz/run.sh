export PATH=/root/.dotnet:$PATH LITEDB_ARTIFACTS_DIR=/home/user/LiteDB-Artifacts
# filter dir out
cp /tmp/v1x/r20/R20_Tests.cs $2/LiteDB.Tests/; cd $2
dotnet build LiteDB.Tests -c Release -f net10.0 -p:TestingEnabled=true 2>&1 | grep -E " error |rror\(s\)" | sort -u | head -8
rm -f /tmp/v1x/r20/$3.txt; R20OUT=/tmp/v1x/r20/$3.txt timeout 500 dotnet test LiteDB.Tests -c Release -f net10.0 --no-build -p:TestingEnabled=true --settings tests.runsettings --filter "$1" 2>&1 | grep -E "Passed!|Failed|rror"
