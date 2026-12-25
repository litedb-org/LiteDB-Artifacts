S="$(cd "$(dirname "$0")"; pwd)"; cd $S; P6="dotnet $S/probe6/bin/Release/net8.0/probe.dll"
$P6 count "filename=$S/w/none.db;readonly=true"; $P6 count "filename=$S/w/none.db;readonly=true;connection=shared"; $P6 count "filename=$S/w/none.db;connection=shared;shared process capacity=0"; echo DONE6
