O="dotnet old/bin/Release/net10.0/old.dll"; C="dotnet cur/bin/Release/net10.0/cur.dll"
for k in plainL encC encL; do pw=""; [[ $k == enc* ]] && pw=pw
 rm -rf s4; cp -r st_$k s4; echo "== $k: 5.0.21 open+dispose"; $O states s4 "$pw"; echo "-- v6 after"; timeout 60 $C after s4 "$pw" sm/$k.db.txt
 done
