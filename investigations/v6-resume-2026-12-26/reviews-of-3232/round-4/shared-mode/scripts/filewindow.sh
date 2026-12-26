# existing database; A (owner) opens first with the rights of new files delayed (DELAY us); B opens as soon as WAITFOR exists
. /work/out4/c/lib.sh; DELAY=${DELAY:-60000}
one() { # mode waitfor-suffix A-extra B-extra B-group
new fw 41001:41000 2775; as 41001 41000 dwrite $T/fw/t.db >/dev/null; chmod $1 $T/fw/t.db; rm -rf $T/fw/.litedb-admission
(as 41002 $5 when $T/fw/t.db "$4" $T/fw/t$2 > $T/w2 2>&1) & sleep 2.5
PRE="strace -f -qq -o /dev/null -e trace=fchmod,fsetxattr,fchown -e inject=fchmod,fsetxattr,fchown:delay_enter=$DELAY" as 41001 41000 write $T/fw/t.db "$3" > $T/w1 2>&1; wait; echo "$1 $2 A[$3] B[$4] g$5: A $(cut -c1-200 $T/w1) | B $(cut -c1-330 $T/w2)"; }
for s in .db-lock .db-shm -log.db; do one 660 $s "" "" 41000; one 660 $s "" "readonly=true" 41000;  one 664 $s "" "readonly=true" 41009; one 640 $s "" "readonly=true" 41000; one 660 $s "" "direct" 41000; one 640 $s "" "direct;readonly=true" 41000;  done
L="shared one file=false"
for s in .db-lock .db-shared-live .db-readers .db-shared-state -log.db; do one 660 $s "$L" "$L" 41000; one 660 $s "$L" "" 41000; one 640 $s "$L" "$L;readonly=true" 41000;  done
