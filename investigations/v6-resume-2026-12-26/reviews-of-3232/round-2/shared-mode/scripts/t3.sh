# T3: crash leaves Ready map; Direct changes the file; a read-only Shared opener comes first, then a writer.
source <(sed -n '/^H=/,/^new()/p' /work/out/a/rights.sh)
rm -rf /tmp/rvb; mkdir -p /tmp/rvb; D="dotnet $H"
$D kill /tmp/rvb/t.db "" 7; ls -l /tmp/rvb
$D read /tmp/rvb/t.db
$D kill /tmp/rvb/t.db "" 7
$D dwrite /tmp/rvb/t.db "" 5
$D read /tmp/rvb/t.db
$D write /tmp/rvb/t.db
echo "T4 read-only mount"
mkdir -p /tmp/rvm; mount -t tmpfs none /tmp/rvm 2>&1 && umount /tmp/rvm
rm -rf /tmp/rvc /tmp/rvro; mkdir -p /tmp/rvc /tmp/rvro; $D dwrite /tmp/rvc/t.db; touch /tmp/rvc/t.db-lock
mount --bind /tmp/rvc /tmp/rvro && mount -o remount,ro,bind /tmp/rvro && $D read /tmp/rvro/t.db; $D read /tmp/rvro/t.db "shared one file=false"; umount /tmp/rvro
$D write /tmp/rvc/t.db;  ls -l /tmp/rvc
mount --bind /tmp/rvc /tmp/rvro && mount -o remount,ro,bind /tmp/rvro && $D read /tmp/rvro/t.db;  umount /tmp/rvro
