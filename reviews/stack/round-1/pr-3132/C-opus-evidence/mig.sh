S="$(cd "$(dirname "$0")"; pwd)"; cd $S
P5="dotnet $S/probe5/bin/Release/net8.0/probe.dll"; P6="dotnet $S/probe6/bin/Release/net8.0/probe.dll"
rm -rf w/mig; mkdir -p w/mig; $P5 big "filename=$S/w/mig/a.db" 600000; ls -la w/mig
$P6 count "filename=$S/w/mig/a.db;connection=shared" & sleep 0.5; $P6 count "filename=$S/w/mig/a.db;connection=shared" & sleep 0.3; $P6 count "filename=$S/w/mig/a.db;connection=shared;readonly=true" & wait
rm -rf w/mig; echo MIGDONE
