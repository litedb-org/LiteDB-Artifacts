O="dotnet old/bin/Release/net10.0/old.dll"; C="dotnet cur/bin/Release/net10.0/cur.dll"
for k in plainL encC encL; do pw=""; [[ $k == enc* ]] && pw=pw
 rm -rf s3; cp -r st_$k s3; echo "== $k: 5.0.21 write+kill"; $O states s3 "$pw" w; echo "-- v6 after"; $C after s3 "$pw" sm/$k.db.txt
 done
