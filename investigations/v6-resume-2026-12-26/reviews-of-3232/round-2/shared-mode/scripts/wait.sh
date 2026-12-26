# A hung owner of the bootstrap mutex. TIMEOUT = 3 s. Control: attached peer is idle. Then: attached peer writes every 200 ms.
D="dotnet /work/out/a/harness/bin/Release/net10.0/harness.dll"
rm -rf /tmp/rvw; mkdir -p /tmp/rvw; F=/tmp/rvw/t.db
$D timeout $F "" 3; $D write $F
echo "control: peer attached and idle"
mkfifo /tmp/rvw/in; $D hold $F < /tmp/rvw/in & P=$!; exec 7>/tmp/rvw/in; sleep 2
$D holdboot $F "" 12 & sleep 1.5
timeout 60 $D open $F; exec 7>&-; wait
echo "peer writes every 200 ms for 32 s, bootstrap owner hangs for 25 s"
$D loop $F "" 32 & sleep 2
$D holdboot $F "" 25 & sleep 1.5
timeout 60 $D open $F
wait
