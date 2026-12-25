#!/bin/bash
set -e
dotnet build artifacts_temp/review-C/Unsigned/Unsigned.csproj -c Release -o artifacts_temp/review-C/unsigned-legacy -p:LibraryPath=~/.nuget/packages/litedb/5.0.21/lib/netstandard2.0/LiteDB.dll
dotnet build artifacts_temp/review-C/Unsigned/Unsigned.csproj -c Release -o artifacts_temp/review-C/unsigned-head -p:LibraryPath=~/.t3/worktrees/LiteDB/t3-da29766f-ab034b3025d0fb83/LiteDB/bin/Release/net8.0/LiteDB.dll
