. /work/out3/a/lib.sh; D=$T/s6; rm -rf $D; mkdir -p $D; chmod 755 $D
n() { new s6/$1 $2 $3; }
echo "== sticky world-writable directory"; n a 0:0 1777; as 41001 41001 dwrite $D/a/t.db; chmod 666 $D/a/t.db; as 41002 41002 write $D/a/t.db; as 41001 41001 write $D/a/t.db; as 41003 41003 dwrite $D/a/u.db; as 41001 41001 write $D/a/u.db; as 41001 41001 read $D/a/u.db; as 41003 41003 write $D/a/u.db; acl $D/a/* $D/a/.litedb-admission
echo "== docs: log not writable for this account: readonly still reads"; n b 41001:41000 2770; as 41001 41000 dwrite $D/b/t.db; chmod 660 $D/b/t.db; UM=022 as 41001 41000 kill $D/b/t.db "shared one file=false" 3; for m in 640 600; do chmod $m $D/b/t-log.db; acl $D/b/t-log.db; as 41002 41000 write $D/b/t.db;  as 41002 41000 dwrite $D/b/t.db; as 41002 41000 read $D/b/t.db; as 41002 41000 dread $D/b/t.db; done
echo "== -shm removed, recovery by other account"; n c 41001:41000 2770; as 41001 41000 dwrite $D/c/t.db; chmod 660 $D/c/t.db; UM=022 as 41002 41000 crashrebuild $D/c/t.db 2>/dev/null; rm $D/c/t.db-shm $D/c/t.db-lock; as 41002 41000 write $D/c/t.db; acl $D/c/*; as 41001 41000 write $D/c/t.db
echo "== read-only account cannot read log"; 
