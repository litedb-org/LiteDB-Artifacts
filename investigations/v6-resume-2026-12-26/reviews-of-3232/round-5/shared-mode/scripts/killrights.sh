# A is killed at its n-th rights syscall; then the other account, A again, the other again
. /work/out5/c/lib.sh
for m in "" direct "shared one file=false"; do for n in 1 2 3 4 5 6 7 8 9; do new kr 41001:41000 2770; as 41001 41000 dwrite $T/kr/t.db >/dev/null; chmod 660 $T/kr/t.db; aside $T/kr/.litedb-admission
op=write; x=$m; [ "$m" = direct ] && { op=dwrite; x=; }
o=$(PRE="strace -f -qq -o $T/run-41001/st -e trace=fchmod,fchown,fsetxattr -e inject=fchmod,fchown,fsetxattr:signal=KILL:when=$n" as 41001 41000 $op $T/kr/t.db "$x" 2>&1); echo "$o" | grep -q "ok count" && { echo "[$m] $n: not killed"; break; }
echo "[$m] $n: $(cd $T/kr; stat -c '%n:%a:%U' t.db-* t-log.db .litedb-admission 2>/dev/null | tr '\n' ' ') || B $(as 41002 41000 $op $T/kr/t.db "$x" | cut -c1-230) | A $(as 41001 41000 $op $T/kr/t.db "$x" | cut -c1-120) | B $(as 41002 41000 $op $T/kr/t.db "$x" | cut -c1-150)"; done; done
