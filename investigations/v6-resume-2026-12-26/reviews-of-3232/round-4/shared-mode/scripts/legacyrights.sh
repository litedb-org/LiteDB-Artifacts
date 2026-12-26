. /work/out4/c/lib.sh; L="shared one file=false"; S="python3 -I /work/out4/c/setacl.py"
c() { # title owner:group dirmode dbmode creator-uid creator-gid [db-acl] [dir-default-acl]
echo "=== $1"; new lr $2 $3; as 41001 41000 dwrite $T/lr/t.db >/dev/null; chmod $4 $T/lr/t.db; [ -n "$7" ] && $S $T/lr/t.db access $7; [ -n "$8" ] && { rm -rf $T/lr/.litedb-admission; $S $T/lr default $8; }
as $5 $6 killread $T/lr/t.db "$L" w 2>/dev/null; (cd $T/lr; acl t.db t.db-lock t.db-sha* t-log.db t.db-readers t.db-readers/*); }
c "0600 in 2775" 41001:41000 2775 600 41001 41000
c "0600 in root 1777" 0:0 1777 600 41001 41001
c "0660 in 2770, second account creates" 41001:41000 2770 660 41002 41000
c "0660, root creates" 41001:41000 2770 660 0 0
c "0640+user 41003 rw, in 2775" 41001:41000 2775 640 41001 41000 u:rw,g:r,o:,U41003:rw,m:rw
c "0660 in dir with default acl giving 41005 rwx" 41001:41000 2770 660 41002 41000 "" u:rwx,g:rwx,o:,U41005:rwx,m:rwx
c "0600 in dir with default acl giving 41005 rwx" 41001:41000 2770 600 41001 41000 "" u:rwx,g:rwx,o:,U41005:rwx,m:rwx
