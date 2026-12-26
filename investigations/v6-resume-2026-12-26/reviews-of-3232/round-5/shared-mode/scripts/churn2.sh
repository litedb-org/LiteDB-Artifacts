. /work/out5/c/lib.sh; X="$1"; SEC=${2:-35}; new ch 41001:41000 770; as 41001 41000 dwrite $T/ch/t.db >/dev/null; chmod 660 $T/ch/t.db
run() { local u=$1 um=$2; local end=$(( $(date +%s) + SEC )); mkdir -p $T/run-$u; chown $u $T/run-$u; while [ $(date +%s) -lt $end ]; do
 setpriv --reuid=$u --regid=$u --groups=41000 env HOME=$T/run-$u XDG_RUNTIME_DIR=$T/run-$u TMPDIR=$T/run-$u bash -c "umask $um; exec timeout -s KILL $(python3 -c "import random;print(round(random.uniform(1,5),2))") dotnet $H churn $T/ch/t.db '$X$3' 2" >> $T/ch-$u.out 2>&1; done; }
for u in 41001 41002 41003; do aside $T/ch-$u.out; done
run 41001 022 "" & run 41002 077 "" & run 41003 027 ";readonly=true" & wait
cat $T/ch-*.out | grep -v Killed | awk '/^ok/{n+=$2;next}{k=$0;sub(/^[0-9]+ x /,"",k);c[k]+=$1}END{print "ok",n;for(k in c)print c[k],k}' | cut -c1-300; ls -l $T/ch; as 41002 41000 dwrite $T/ch/t.db
