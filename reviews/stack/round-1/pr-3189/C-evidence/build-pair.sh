#!/bin/bash
set -e
flock -o /tmp/litedb-proto/reviews/stack/build-2.lock nice -n 10 dotnet build artifacts_temp/review-C/Probe.csproj -c Release -o artifacts_temp/review-C/legacy-verified -p:LibraryPath=~/.nuget/packages/litedb/5.0.21/lib/netstandard2.0/LiteDB.dll
flock -o /tmp/litedb-proto/reviews/stack/build-2.lock nice -n 10 dotnet build artifacts_temp/review-C/Probe.csproj -c Release -o artifacts_temp/review-C/head-verified -p:LibraryPath=~/.t3/worktrees/LiteDB/t3-da29766f-ab034b3025d0fb83/LiteDB/bin/Release/net8.0/LiteDB.dll
