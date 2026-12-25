O="dotnet old/bin/Release/net10.0/old.dll"; C="dotnet cur/bin/Release/net10.0/cur.dll"
mkdir -p mp; rm -f mp/*; $O big mp/big0.db 400000; ls -la mp
for m in "" ";shared one file=false"; do echo "=== two processes, mode [$m]"; rm -f mp/big.db*; cp mp/big0.db mp/big.db
 $C hold "filename=mp/big.db;connection=shared$m" count > mp/a.log 2>&1 &
 sleep 1.5; $C hold "filename=mp/big.db;connection=shared$m" count ins > mp/b.log 2>&1; wait; echo A; cat mp/a.log; echo B; cat mp/b.log; done
