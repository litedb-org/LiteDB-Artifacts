# 3 accounts, umasks 022/077/027, random kills, Direct + Shared + rebuild + checkpoint; every confirmed insert must be there
. /work/out5/c/lib.sh; D=st$1; SEC=${2:-60}; SEED=${3:-1}; new $D 41001:41000 770; as 41001 41000 dwrite $T/$D/t.db >/dev/null; chmod 660 $T/$D/t.db
run() { local u=$1 um=$2 k=0; local end=$(( $(date +%s) + SEC )); while [ $(date +%s) -lt $end ]; do k=$((k+1)); mkdir -p $T/run-$u; chown $u $T/run-$u
 setpriv --reuid=$u --regid=$u --groups=41000 env HOME=$T/run-$u XDG_RUNTIME_DIR=$T/run-$u TMPDIR=$T/run-$u bash -c "umask $um; exec timeout -s KILL $(python3 -c "import random;print(round(random.uniform(1,6),2))") dotnet $H stress $T/$D/t.db x 20 $T/run-$u/ack-$D-$u-$k $((SEED*1000+u*7+k))" >> $T/$D-$u.out 2>&1; done; }
run 41001 022 & run 41002 077 & run 41003 027 & wait
mkdir $T/acks-$D; cp $T/run-4100*/ack-$D-* $T/acks-$D/; setpriv --reuid=41002 --regid=41002 --groups=41000 env HOME=$T/run-41002 XDG_RUNTIME_DIR=$T/run-41002 TMPDIR=$T/run-41002 dotnet $H write $T/$D/t.db; chmod -R a+rX $T/acks-$D; as 41001 41000 verify $T/$D/t.db "" $T/acks-$D
cat $T/$D-*.out | grep -v Killed | sed 's/[0-9.]*s\]/s]/' | cut -c1-230 | sort | uniq -c | sort -rn | head -14; ls -l $T/$D
