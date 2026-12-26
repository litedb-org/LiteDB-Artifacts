# A's fchmod is stretched by 150 ms, so the new .litedb-admission waits for its rights; B opens another new database of the same directory
. /work/out5/c/lib.sh
for u in 022 077; do for x in "" "direct"; do new dw 41001:41000 2770; (UM=$u as 41002 41000 when $T/dw/b.db "$x" $T/dw/.litedb-admission > $T/w2) & sleep 3
UM=$u PRE="strace -f -qq -o /dev/null -e trace=fchmod -e inject=fchmod:delay_enter=150000" as 41001 41000 write $T/dw/a.db > $T/w1; wait; echo "umask $u [$x]: A $(cat $T/w1) | B $(cut -c1-420 $T/w2)"; done; done
