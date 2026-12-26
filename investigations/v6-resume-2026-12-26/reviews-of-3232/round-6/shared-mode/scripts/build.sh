B=/tmp/r6b-build
dotnet build $B/old/LiteDB/LiteDB.csproj -c Release -f net8.0 -v q -nologo -p:UseSharedCompilation=false -o $B/oldlib 2>&1 | tail -3
dotnet build /work/rev-b/LiteDB/LiteDB.csproj -c Release -f net8.0 -v q -nologo -p:UseSharedCompilation=false -o $B/newlib 2>&1 | tail -3
for v in old new; do cp -r /work/out6/b/harness $B/src$v; dotnet build $B/src$v/harness.csproj -c Release -v q -nologo -p:UseSharedCompilation=false -p:Lib=$B/${v}lib/LiteDB.dll -o $B/h$v 2>&1 | tail -3; done
chmod -R a+rX $B
