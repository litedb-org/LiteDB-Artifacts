S="$(cd "$(dirname "$0")"; pwd)"; cd $S
P5="dotnet $S/probe5/bin/Release/net8.0/probe.dll"; P6="dotnet $S/probe6/bin/Release/net8.0/probe.dll"; PN="dotnet $S/probens/bin/Release/net8.0/probe.dll"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
rm -rf $S/w /dev/shm/lrc7396535; mkdir -p $S/w /dev/shm/lrc7396535
echo "##### cs 5"; $P5 cs cs.txt; echo "##### cs 6"; $P6 cs cs.txt
echo "##### inproc 5"; timeout 100 $P5 inproc $S/w/in5 2>&1
echo "##### inproc 6"; timeout 100 $P6 inproc $S/w/in6 2>&1
echo "##### inproc 6 tmpfs"; timeout 100 $P6 inproc /dev/shm/lrc7396535/in6 2>&1
for v in 5 6; do eval P=\$P$v; echo "##### move $v"; d=$S/w/mv$v; mkdir -p $d/a
 $P insert "filename=$d/a/app.db;connection=shared" 5; ls -la $d/a; cp -a $d/a $d/b; mv $d/a $d/c
 for x in b c; do echo " $x shared"; $P count "filename=$d/$x/app.db;connection=shared"; echo " $x shared ro"; $P count "filename=$d/$x/app.db;connection=shared;readonly=true"; echo " $x direct"; $P count "filename=$d/$x/app.db"; echo " $x shared again"; $P insert "filename=$d/$x/app.db;connection=shared" 1; done
 rm -f $d/b/app.db-shm; echo " b without -shm"; $P count "filename=$d/b/app.db;connection=shared"
 echo "##### holdtx $v"; $P holdtx "filename=$d/h.db;connection=shared" 9 & sleep 1.5
 $P count "filename=$d/h.db;connection=shared" & $P count "filename=$d/h.db;connection=shared;readonly=true" & $P insert "filename=$d/h.db;connection=shared" 1 ; wait
 echo "##### idle backup $v"; mkfifo $d/ff; $P idle "filename=$d/i.db;connection=shared" 20 < $d/ff & exec 7>$d/ff; sleep 2; ls -la $d | grep i[.-]; cp $d/i.db $d/ibak.db; echo " copy of .db alone:"; $P count "filename=$d/ibak.db"
 echo " peer count"; $P count "filename=$d/i.db;connection=shared"; echo " direct peer"; $P count "filename=$d/i.db"; echo >&7; exec 7>&-; wait
 echo "##### ro $v"; mkdir $d/ro; $P insert "filename=$d/ro/app.db;connection=shared" 3; chmod 444 $d/ro/app.db; echo " file 0444, rw conn"; $P count "filename=$d/ro/app.db;connection=shared"; $P insert "filename=$d/ro/app.db;connection=shared" 1
 chmod 555 $d/ro; echo " dir 0555, ro conn, sidecars present"; $P count "filename=$d/ro/app.db;connection=shared;readonly=true"; echo " dir 0555, rw conn"; $P count "filename=$d/ro/app.db;connection=shared"
 chmod 755 $d/ro; rm -rf $d/ro/app.db-* $d/ro/.litedb*; chmod 555 $d/ro;  echo " dir 0555, ro conn, only .db"; $P count "filename=$d/ro/app.db;connection=shared;readonly=true"; chmod 755 $d/ro
done
echo "##### mix netstandard/net8"; d=$S/w/mix; mkdir -p $d; for i in 1 2; do $P6 insert "filename=$d/m.db;connection=shared" 2; $PN insert "filename=$d/m.db;connection=shared" 2; ls -A $d; done
mkfifo $d/ff; $P6 idle "filename=$d/m.db;connection=shared" 1 < $d/ff & exec 7>$d/ff; sleep 2; $PN count "filename=$d/m.db;connection=shared"; echo >&7; exec 7>&-; wait
echo "##### 5 file to 6"; $P5 insert "filename=$d/u.db;connection=shared" 5; $P6 insert "filename=$d/u.db;connection=shared" 1;  $P5 count "filename=$d/u.db;connection=shared"
rm -rf /dev/shm/lrc7396535
echo ALLDONE
