#!/bin/bash
set -eu
cd /tmp/litedb-proto/reviews/stack/round-1/pr-3187/C-sol-evidence
repo=~/.t3/worktrees/LiteDB/t3-271a2f14-f47e7c7a08993827
dotnet build "$repo/LiteDB/LiteDB.csproj" -c Release -f netstandard2.0 -p:TestingEnabled=true > netstandard-library-build.log 2>&1
dotnet build Repro.csproj -c Release > netstandard-consumer-build.log 2>&1
dotnet bin/Release/net8.0/LiteDB.Tests.dll > netstandard-results.log 2>&1
dotnet build "$repo/LiteDB/LiteDB.csproj" -c Release -f net8.0 -p:TestingEnabled=true > modern-library-build.log 2>&1
dotnet build modern/Repro.csproj -c Release > modern-build.log 2>&1
dotnet modern/bin/Release/net8.0/LiteDB.Tests.dll > modern-results.log 2>&1
