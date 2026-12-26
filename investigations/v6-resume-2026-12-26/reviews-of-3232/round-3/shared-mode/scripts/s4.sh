. /work/out3/a/lib.sh; D=$T/s4; rm -rf $D; mkdir -p $D; chmod 755 $D
n() { new s4/$1 $2 $3; }
export -f as; export T H
rons() { unshare -m bash -c "mount --bind $D/a $D/a && mount -o remount,ro,bind $D/a && as $1 $2 $D/a/t.db \"\" ${3:-}"; }
for who in "0 0" "41002 41000" "41001 41000"; do for shm in no yes; do 
echo "== ro mount same path who=$who shm=$shm"; rm -rf $D/a; n a 41001:41000 2775; as 41001 41000 dwrite $D/a/t.db; [ $shm = yes ] && as 41001 41000 write $D/a/t.db >/dev/null;  touch $D/a/t.db-lock;  chown 41001:41000 $D/a/t.db-lock
mkfifo $T/f; (rons "$who" roloop <$T/f >$T/ro.out 2>&1 &) ; exec 9>$T/f; sleep 1.2; as 41001 41000 write $D/a/t.db; echo r1 >&9; sleep .5
as 41001 41000 loop $D/a/t.db "" 3 & sleep 1.2; echo r2 >&9;sleep .5; echo r3 >&9; rons "$who" read; wait %1 ; exec 9>&-; sleep .5; cat $T/ro.out; rm $T/f; acl $D/a/*
done; done
