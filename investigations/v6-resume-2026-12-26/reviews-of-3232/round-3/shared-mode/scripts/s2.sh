. /work/out3/a/lib.sh; D=$T/s2; umount $T/ro 2>/dev/null; rm -rf $D $T/ro; mkdir -p $D $T/ro; chmod 755 $D
n() { new s2/$1 $2 $3; }
ro() { mount --bind $1 $T/ro && mount -o remount,ro,bind $T/ro; }
for who in "0 0" "41002 41000" "41001 41000"; do for shm in no yes; do for lock in yes no; do
echo "== ro mount who=$who shm=$shm lock=$lock"; rm -rf $D/a; n a 41001:41000 2775; as 41001 41000 dwrite $D/a/t.db; [ $shm = yes ] && as 41001 41000 write $D/a/t.db >/dev/null;  rm -f $D/a/t.db-lock; [ $lock = yes ] && { touch $D/a/t.db-lock; chown 41001:41000 $D/a/t.db-lock; }
ro $D/a; as $who read $T/ro/t.db | cut -c1-150; 
if [ $lock = yes ]; then as 41001 41000 loop $D/a/t.db "" 3 & sleep 1; as $who read $T/ro/t.db| cut -c1-250; wait; fi
umount $T/ro; done; done; done
