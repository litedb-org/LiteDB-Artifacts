. /work/out3/a/lib.sh; D=$T/s5; rm -rf $D; mkdir -p $D; chmod 755 $D
n() { new s5/$1 $2 $3; }
echo "== member who rebuilt once leaves the group (team dir 2775, db 0660)"
n a 41001:41000 2775; as 41001 41000 dwrite $D/a/t.db; chmod 660 $D/a/t.db; as 41002 41000 rebuild $D/a/t.db; as 41003 41000 rebuild $D/a/t.db; as 41001 41000 rebuild $D/a/t.db; acl $D/a/t.db; echo "41002 is no longer in 41000:"; as 41002 41002 dread $D/a/t.db; as 41002 41002 dwrite $D/a/t.db; echo control 41004 never rebuilt; as 41004 41004 dread $D/a/t.db
echo "== marker L3"
for m in 022 077; do n m$m 41001:41000 2770; as 41001 41000 dwrite $D/m$m/t.db; chmod 660 $D/m$m/t.db; UM=$m as 41002 41000 crashrebuild $D/m$m/t.db; acl $D/m$m/*; as 41001 41000 write $D/m$m/t.db; as 41002 41000 write $D/m$m/t.db; done
echo "== marker, service outside group"; n q 41001:41000 2770; as 41001 41000 dwrite $D/q/t.db; chmod 660 $D/q/t.db;rm -rf $D/q/.lit*; UM=077 as 41002 41000 crashrebuild $D/q/t.db; as 41001 41001 write $D/q/t.db; acl $D/q/*
echo "== marker, read-only account sees it"; n r 41001:41000 2775; as 41001 41000 dwrite $D/r/t.db; UM=077 as 41001 41000 crashrebuild $D/r/t.db; as 41002 41002 read $D/r/t.db;  as 41001 41000 write $D/r/t.db
