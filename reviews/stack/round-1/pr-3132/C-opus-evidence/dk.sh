S="$(cd "$(dirname "$0")"; pwd)"; cd $S
R(){ # ver uid mount cmd conn n
 docker run --rm --network none -u $2 -v $3 -v $S/probe$1/bin/Release/net8.0:/p:ro -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 mcr.microsoft.com/dotnet/runtime:8.0 dotnet /p/probe.dll "$4" "$5" $6 2>&1 | head -12; }
for v in 5 6; do
 d=$S/dw$v; mkdir -p $d; chmod 777 $d
 echo "#### v$v root first, then uid 1654 (dir 0777, db 0666)"
 R $v 0 $d:/data insert "filename=/data/a.db;connection=shared" 3
 docker run --rm --network none -v $d:/data mcr.microsoft.com/dotnet/runtime:8.0 sh -c 'chmod 666 /data/a.db; ls -lan /data'
 R $v 1654 $d:/data insert "filename=/data/a.db;connection=shared" 1
 R $v 1654 $d:/data count "filename=/data/a.db;connection=shared;readonly=true"
 R $v 1654 $d:/data count "filename=/data/a.db"
 echo "#### v$v other mount path"
 R $v 0 $d:/app/db insert "filename=/app/db/a.db;connection=shared" 1
 R $v 0 $d:/app/db count "filename=/app/db/a.db;connection=shared"
 echo "#### v$v container-local overlay"
 docker run --rm --network none -v $S/probe$v/bin/Release/net8.0:/p:ro -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 mcr.microsoft.com/dotnet/runtime:8.0 sh -c 'mkdir /x; for i in 1 2; do dotnet /p/probe.dll insert "filename=/x/a.db;connection=shared" 3; done; ls -la /x'
 docker run --rm --network none -v $d:/data mcr.microsoft.com/dotnet/runtime:8.0 sh -c 'rm -rf /data/* /data/.l*'
done
echo ALLDONE
