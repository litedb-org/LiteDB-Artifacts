#!/bin/bash
set -e
cd '/tmp/litedb-proto/reviews/stack/round-1/pr-3174/C-sol-tests'
dotnet run --project sample-1/Sample.csproj -c Release
dotnet run --project sample-2/Sample.csproj -c Release
dotnet run --project v5-control/Control.csproj -c Release
