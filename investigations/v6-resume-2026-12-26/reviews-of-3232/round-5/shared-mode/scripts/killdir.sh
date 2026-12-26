# new directory; A is killed at its n-th rights syscall while creating a.db; B creates b.db, A creates again, B again
. /work/out5/c/lib.sh
for u in 022 077; do for n in 1 2 3 4; do export UM=$u; new kd 41001:41000 2770
o=$(PRE="strace -f -qq -o $T/run-41001/st -e trace=fchmod,fchown,fsetxattr,mkdir -e inject=fchmod,fchown,fsetxattr:signal=KILL:when=$n" as 41001 41000 dwrite $T/kd/a.db 2>&1); echo "$o" | grep -q "ok count" && { echo "$u $n: not killed"; break; }
echo "umask $u $n: $(cd $T/kd; stat -c '%n:%a:%u' .litedb-admission .litedb-admission/* * 2>/dev/null | tr '\n' ' ') || B b.db $(as 41002 41000 dwrite $T/kd/b.db | cut -c1-430) | A $(as 41001 41000 dwrite $T/kd/a.db | cut -c1-120) | B b.db $(as 41002 41000 dwrite $T/kd/b.db | cut -c1-100) | A rebuild $(as 41001 41000 rebuild $T/kd/a.db | cut -c1-200)"; done; done
export UM=022; echo; echo messages; new kr 41001:41000 2770; as 41001 41000 dwrite $T/kr/t.db; chmod 660 $T/kr/t.db; for f in lock shm; do : > $T/kr/t.db-$f; chown 41001:41000 $T/kr/t.db-$f; chmod 600 $T/kr/t.db-$f; sleep 2; as 41002 41000 write $T/kr/t.db; aside $T/kr/t.db-$f; done
