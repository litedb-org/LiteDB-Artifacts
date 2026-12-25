for v in old probe; do cd /tmp/scratchpad/open$v; dotnet build -c Release -v q -nologo 2>&1 | grep -E " error |Error"; done
cd /tmp/scratchpad/big; O=/tmp/scratchpad/openold/bin/Release/net8.0/openold.dll; N=/tmp/scratchpad/openprobe/bin/Release/net8.0/openprobe.dll
dotnet $O fill /tmp/scratchpad/big/x.db 600000; ls -la /tmp/scratchpad/big
dotnet $N open /tmp/scratchpad/big/x.db first & sleep 1; dotnet $N open /tmp/scratchpad/big/x.db second; wait
dotnet $N open /tmp/scratchpad/big/x.db again; ls -la /tmp/scratchpad/big
