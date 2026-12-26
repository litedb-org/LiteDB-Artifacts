B=/tmp/r5c-build
dotnet build $B/old/LiteDB/LiteDB.csproj -c Release -f net8.0 -v q -nologo -p:UseSharedCompilation=false -o $B/oldlib 2>&1 | tail -3
dotnet build /work/rev-c/LiteDB/LiteDB.csproj -c Release -f net8.0 -v q -nologo -p:UseSharedCompilation=false -o $B/newlib 2>&1 | tail -3
