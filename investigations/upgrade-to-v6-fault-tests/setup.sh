#!/bin/bash
# Prepares /tmp/litedb-upgrade: packages, programs and input files. Linux x64, .NET 8 SDK, gcc, python3, unzip.
# usage: LITEDB_V6=<checkout of the version under test> [LITEDB_OTHER=<a second checkout>] ./setup.sh
# LITEDB_V6 must be built first: dotnet build LiteDB -c Release -f net8.0
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd); W=/tmp/litedb-upgrade
: "${LITEDB_V6:?set it to a LiteDB checkout}"; export LITEDB_V6; export LITEDB_OTHER=${LITEDB_OTHER:-$LITEDB_V6}
[ -e "$W" ] && { echo "$W exists; look at it and move it away first"; exit 1; }
mkdir -p $W/{pk,db,db5,w5bin,c,m,p,k}; cp -r "$here/tools" $W/tools
for v in 4.1.4 5.0.6 5.0.9 5.0.12 5.0.17 5.0.21; do
  curl -fsSL "https://www.nuget.org/api/v2/package/LiteDB/$v" -o $W/pk/$v.zip; mkdir $W/pk/$v; unzip -q $W/pk/$v.zip -d $W/pk/$v
done
gcc -O2 -shared -fPIC -o $W/tools/shim.so $W/tools/shim.c -ldl -lpthread; cp $W/tools/shim.so $W/tools/shim2.so
export LITEDB5=5.0.21
for d in $W/tools/*/*.csproj; do dotnet build "$d" -c Release -v q -nologo -nodeReuse:false | grep -E " error " | sort -u || true; done
for v in 5.0.6 5.0.9 5.0.12 5.0.17 5.0.21; do
  LITEDB5=$v dotnet build $W/tools/w5c -c Release -v q -nologo -nodeReuse:false --no-incremental -o $W/w5bin/$v | grep -E " error " || true
  for pw in - abc; do s=$([ $pw = - ] || echo pw)
    dotnet $W/w5bin/$v/w5c.dll make $W/db5/v5-$v-clean$s.db $pw clean
    f=$W/db5/v5-$v-log$s; dotnet $W/w5bin/$v/w5c.dll make $f.db $pw log 5000
    # 5.0.x writes its log in the background, so the copy can lack the last commits: expect what the old version reads.
    r=$W/c/read-$v$s; mkdir -p $r; cp $f.db $r/x.db; cp $f-log.db $r/x-log.db
    dotnet $W/w5bin/$v/w5c.dll dump $r/x.db $pw $f.db.exp; done
done
rm -f $W/db5/*.w.db $W/db5/*.w-log.db
tar xzf "$here/inputs/v4-inputs.tar.gz" -C $W/db
# what v4crash.py needs: the number of writes of the v4 commit
for p in "s4 -" "s4pw abc"; do set -- $p; mkdir -p $W/c/n$1; cp $W/db/$1.db $W/c/n$1/x.db
  LD_PRELOAD=$W/tools/shim.so SH_DIR=$W/c/n$1/ SH_MODE=count SH_LOG=$W/c/n$1.log dotnet $W/tools/w4c/bin/Release/net8.0/w4c.dll tx $W/c/n$1/x.db $2; done
echo ready
