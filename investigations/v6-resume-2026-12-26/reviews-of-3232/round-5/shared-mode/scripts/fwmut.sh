. /work/out5/c/lib.sh; L="shared one file=false"; DELAY=60000
one() { new fw 41001:41000 $6; as 41001 41000 dwrite $T/fw/t.db >/dev/null; chmod $1 $T/fw/t.db; aside $T/fw/.litedb-admission
(as 41002 $5 when $T/fw/t.db "$4" $T/fw/t$2 > $T/w2 2>&1) & sleep 2
PRE="strace -f -qq -o /dev/null -e trace=fchmod,fsetxattr,fchown -e inject=fchmod,fsetxattr,fchown:delay_enter=$DELAY" as 41001 ${7:-41000} write $T/fw/t.db "$3" > $T/w1 2>&1; wait; echo "umask $UM $1 dir $6 $2 A[$3] B[$4] g$5: A $(cut -c1-200 $T/w1) | B $(cut -c1-330 $T/w2)"; }
export UM=077
for s in -log.db .db-shared-live .db-shm; do for d in 770 2770; do [ $s = .db-shm ] || one 660 $s "$L" "$L" 41000 $d; [ $s = .db-shared-live ] || { one 660 $s "" "" 41000 $d; one 640 $s "" "readonly=true" 41000 $d; }; done; done
