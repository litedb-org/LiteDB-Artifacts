#!/bin/bash
# Complete LiteDB suite on Linux, two shards in parallel, about 25 minutes per framework on 4 cores.
# Run as a NON-ROOT user from the root of a LiteDB checkout: read-only tests fail as root.
# Usage: LITEDB_ARTIFACTS_DIR=<LiteDB-Artifacts checkout> run-suite.sh net8.0 8 <runtime dir>
#        LITEDB_ARTIFACTS_DIR=<LiteDB-Artifacts checkout> run-suite.sh net10.0 10 <runtime dir>
# <runtime dir> is a dotnet folder that holds ONLY the wanted runtime. With both in it, the net8.0
# tests run on .NET 10, and TestHost_Tests fails.
# LITEDB_ARTIFACTS_DIR is checked out at the revision in LiteDB.Tests/Resources/artifacts.json.
set -e
framework=$1 major=$2 runtime=$3
dotnet build LiteDB.sln -c Release /p:TestingEnabled=true
for shard in 1 2; do
  pwsh scripts/run-ci-tests.ps1 -RuntimeMajor "$major" -Framework "$framework" -PartitionSuite \
    -PartitionShard "$shard/2" -RuntimeDirectory "$runtime" -ResultFile "r-$framework-$shard.trx" \
    > "suite-$framework-$shard.log" 2>&1 & pids+=($!)
done
status=0; for pid in "${pids[@]}"; do wait "$pid" || status=1; done
grep -hE "Passed!|Failed!" suite-"$framework"-*.log
exit $status
