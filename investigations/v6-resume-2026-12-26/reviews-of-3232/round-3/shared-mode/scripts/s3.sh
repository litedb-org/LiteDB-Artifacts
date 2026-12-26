. /work/out3/a/lib.sh; D=$T/s3; umount $D/ram 2>/dev/null; rm -rf $D; mkdir -p $D/ram; chmod 755 $D
n() { new s3/$1 $2 $3; }
echo "== no access lists (ramfs)"; mount -t ramfs none $D/ram; chmod 755 $D/ram
n ram/a 41001:41000 2775; as 41001 41000 dwrite $D/ram/a/t.db; as 41002 41000 read $D/ram/a/t.db; acl $D/ram/a/*; as 41001 41000 write $D/ram/a/t.db;as 41002 41000 write $D/ram/a/t.db; acl $D/ram/a/*
echo "-- group writers"; n ram/b 41001:41000 2775; as 41001 41000 dwrite $D/ram/b/t.db; chmod 664 $D/ram/b/t.db; as 41002 41000 write $D/ram/b/t.db;  as 41001 41000 write $D/ram/b/t.db; as 41002 41000 rebuild $D/ram/b/t.db; as 41001 41000 write $D/ram/b/t.db; acl $D/ram/b/*
umount $D/ram
echo "== access by list: developer 41002 named"; 
A="python3 -I $(dirname "$0")/../../../round-2/shared-mode/scripts/acl.py"
n c 41001:41001 770; as 41001 41001 dwrite $D/c/t.db; rm -rf $D/c/.lit*; chmod 660 $D/c/t.db; $A $D/c 41002 7 7 7 0; $A $D/c/t.db 41002 6 6 6 0
as 41002 41002 write $D/c/t.db; as 41001 41001 write $D/c/t.db; as 41002 41002 rebuild $D/c/t.db; as 41001 41001 write $D/c/t.db; as 41002 41002 write $D/c/t.db; as 41001 41001 rebuild $D/c/t.db; as 41002 41002 write $D/c/t.db; acl $D/c $D/c/* $D/c/.lit* $(ls $D/c/.litedb-admission/* 2>/dev/null)
echo "== named read-only account first"; n d 41001:41001 770; as 41001 41001 dwrite $D/d/t.db; rm -rf $D/d/.lit*; chmod 660 $D/d/t.db; $A $D/d 41002 7 7 7 0; $A $D/d/t.db 41002 6 4 6 0
as 41002 41002 read $D/d/t.db; as 41001 41001 write $D/d/t.db; as 41002 41002 read $D/d/t.db; acl $D/d/* 
echo "== default list on directory"; n e 41001:41000 2770;  as 41001 41000 dwrite $D/e/t.db; rm -rf $D/e/.lit*; chmod 660 $D/e/t.db
python3 -I - $D/e <<'P'
import os,struct,sys
e=lambda t,p,i=0xffffffff: struct.pack('<HHI',t,p,i)
os.setxattr(sys.argv[1],'system.posix_acl_default',struct.pack('<I',2)+e(1,7)+e(2,7,41009)+e(4,7)+e(16,7)+e(32,0))
P
as 41002 41000 write $D/e/t.db;  as 41001 41001 write $D/e/t.db; as 41002 41000 rebuild $D/e/t.db; as 41001 41001 write $D/e/t.db;  as 41001 41001 rebuild $D/e/t.db; as 41009 41009 dread $D/e/t.db; acl $D/e/* $D/e/.litedb-admission
echo "== root first, then others"; n f 41001:41000 2770;  as 41001 41000 dwrite $D/f/t.db; rm -rf $D/f/.lit*; chmod 660 $D/f/t.db; UM=077 as 0 0 read $D/f/t.db; UM=077 as 0 0 rebuild $D/f/t.db;  UM=077 as 0 0 write $D/f/t.db; as 41001 41001 write $D/f/t.db; as 41002 41000 rebuild $D/f/t.db; acl $D/f/* $D/f/.litedb-admission
