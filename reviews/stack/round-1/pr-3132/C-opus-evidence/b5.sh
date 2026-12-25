S="$(cd "$(dirname "$0")"; pwd)"; cd $S
P6="dotnet $S/probe6/bin/Release/net8.0/probe.dll"; PN="dotnet $S/probens/bin/Release/net8.0/probe.dll"
d=$S/w/mix2; rm -rf $d; mkdir -p $d; mkfifo $d/ff
t(){ echo "## net8: $1 / netstandard: $2"; $P6 idle "filename=$d/m.db;connection=shared$1" 1 < $d/ff & exec 7>$d/ff; sleep 2; $PN insert "filename=$d/m.db;connection=shared$2" 1; echo >&7; exec 7>&-; wait; }
t "" ""; t ";shared linger=0" ""; t ";shared one file=false" ""
echo "## netstandard open, net8 opens"; $PN idle "filename=$d/m.db;connection=shared" 1 < $d/ff & exec 7>$d/ff; sleep 2; $P6 insert "filename=$d/m.db;connection=shared" 1; $P6 insert "filename=$d/m.db;connection=shared;shared one file=false" 1; echo >&7; exec 7>&-; wait
echo DONE5
