# B's listing of the new admission directory is stretched (getdents64 +$D us). A creates a.db, B creates b.db at once in the same new directory.
# old: listing comes before the attempt, so a listing with A's file means that A's rights are there. new: it comes after the refusal.
. /work/out6/b/lib.sh; D=${D:-20000}
for i in $(seq ${N:-4}); do new lz 41001:41000 2770
mkdir -p $T/run-41002; chown 41002:41000 $T/run-41002
(PRE="strace -f -qq -o /dev/null -P $T/lz/.litedb-admission -e trace=getdents64 -e inject=getdents64:delay_enter=$D" as 41002 41000 when $T/lz/b.db "" $T/lz/.litedb-admission > $T/w2 2>&1) & sleep 3
PRE="strace -f -qq -o /dev/null -e trace=fchmod -e inject=fchmod:delay_enter=${A:-10000}" as 41001 41000 write $T/lz/a.db > $T/w1 2>&1; wait; echo "A $(cat $T/w1) | B $(cut -c1-420 $T/w2)"; done
