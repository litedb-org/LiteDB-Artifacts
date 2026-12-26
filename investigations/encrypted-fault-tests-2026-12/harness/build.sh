#!/bin/bash
# build.sh /full/path/to/LiteDB.dll: build the checker and the fault injector into $FT (Linux, .NET 10 SDK, gcc)
set -e
: "${FT:?set FT to an empty work folder, best on /dev/shm}"
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$FT/w" "$FT/f"
gcc -shared -fPIC -O2 -o "$FT/shim.so" "$here/shim.c" -ldl -lpthread
dotnet build "$here/h.csproj" -c Release -o "$FT/bin" -p:LiteDBDll="$1"
