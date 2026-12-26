# usage: member.sh [harness dll]. Team database 0660 in a 2775 directory; 41002 rebuilds once, the owner 41001 rebuilds later, 41002 leaves the group.
. /work/out3/a/lib.sh; [ -n "$1" ] && H=$1; D=$T/mem; rm -rf $D; mkdir -p $D; chmod 755 $D; new mem/a 41001:41000 2775
as 41001 41000 dwrite $D/a/t.db; chmod 660 $D/a/t.db; as 41002 41000 rebuild $D/a/t.db; as 41001 41000 rebuild $D/a/t.db; acl $D/a/t.db
echo "41002 left the group, reads:"; as 41002 41002 dread $D/a/t.db; setpriv --reuid=41002 --regid=41002 --clear-groups bash -c "echo -n >> $D/a/t.db && echo 'may write the data file'"
echo "41004, never rebuilt, reads:"; as 41004 41004 dread $D/a/t.db
