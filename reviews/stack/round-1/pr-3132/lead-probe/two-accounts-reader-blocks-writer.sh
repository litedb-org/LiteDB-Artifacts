cd /h; ln -s usr/lib lib; ln -s usr/lib64 lib64; ln -s usr/bin bin; mkdir -p tmp proc; chmod 1777 tmp; mount -t proc proc proc
export DOTNET_ROOT=/dotnet DOTNET_EnableDiagnostics=0 HOME=/tmp DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 PATH=/usr/bin:/bin:$PATH
run() { u=$1; shift; chroot /h /usr/bin/setpriv --reuid $u --regid 100 --clear-groups /usr/bin/bash -c 'umask 022; echo "uid $(id -u) $2 $3:"; /dotnet/dotnet "$@" 2>&1' x "$@"; }
for v in bold bprobe; do echo "=== $v: uid 1002 (read only) has it open; uid 1001 (owner) opens and writes"; mkdir -m 2777 /h/data/$v; run 1001 /$v/$v.dll write /data/$v/x; run 1002 /$v/$v.dll late /data/$v/x 5 readonly=true 2>&1 | cut -c1-120 | head -3 & sleep 2; run 1001 /$v/$v.dll write /data/$v/x | cut -c1-330;  wait; done
rm -r /h/data/bold /h/data/bprobe
