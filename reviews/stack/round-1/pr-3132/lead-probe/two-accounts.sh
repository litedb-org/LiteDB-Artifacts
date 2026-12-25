cd /h; ln -s usr/lib lib; ln -s usr/lib64 lib64; ln -s usr/bin bin; mkdir -p tmp proc; chmod 1777 tmp; mount -t proc proc proc
export DOTNET_ROOT=/dotnet DOTNET_EnableDiagnostics=0 HOME=/tmp DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 PATH=/usr/bin:/bin:$PATH
run() { u=$1; shift; chroot /h /usr/bin/setpriv --reuid $u --regid 100 --clear-groups /usr/bin/bash -c 'umask 022; echo "uid $(id -u):"; /dotnet/dotnet "$@"' x "$@"; }
for v in old probe; do mkdir -m 2777 /h/data/$v; echo "=== $v"; run 1001 /$v/$v.dll write /data/$v/x.db; chmod 666 /h/data/$v/x.db; ls -lan /h/data/$v /h/tmp/.dotnet/shm; run 1002 /$v/$v.dll write /data/$v/x.db; run 1002 /$v/$v.dll write /data/$v/x.db;  run 1001 /$v/$v.dll write /data/$v/x.db; done
rm -r /h/data/old /h/data/probe
