cd /work/rev-c; F='FullyQualifiedName~DatabaseFileRights_Tests|FullyQualifiedName~SecondAccountRights_Tests|FullyQualifiedName~SharedLockFile|FullyQualifiedName~AdmissionDirectory|FullyQualifiedName~PathFence'
R=/tmp/r5c/run-41001; mkdir -p $R/tr; chown -R 41001:41001 $R; chmod -R a+rX LiteDB.Tests/bin
/work/build-lock.sh setpriv --reuid=41001 --regid=41001 --clear-groups env HOME=$R TMPDIR=$R DOTNET_CLI_HOME=$R timeout 150 dotnet vstest LiteDB.Tests/bin/Release/net10.0/LiteDB.Tests.dll --TestCaseFilter:"$F" --ResultsDirectory:$R/tr 2>&1 | grep -vE "^\s+at " | tail -${1:-12}
