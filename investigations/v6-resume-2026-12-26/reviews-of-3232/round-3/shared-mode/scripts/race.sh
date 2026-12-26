# usage: race.sh dll mode(660|644) second-op-extra n
. /work/out3/a/lib.sh; H=$1; M=$2; X=$3; N=${4:-250}; D=$T/race; rm -rf $D; mkdir -p $D; chmod 755 $D; new race/a 41001:41000 2775
as 41001 41000 dwrite $D/a/s.db >/dev/null; for i in $(seq 0 $((N-1))); do cp $D/a/s.db $D/a/$i.db; chown 41001:41000 $D/a/$i.db; chmod $M $D/a/$i.db; done; 
t0=$(( $(date +%s%3N) + 3000 ))
as 41001 41000 race "$D/a/{0}.db" "" $N $t0 80 > $T/race1 & as 41002 41000 race "$D/a/{0}.db" "$X" $N $t0 80 > $T/race2 & wait; echo owner; cut -c1-330 $T/race1; echo second; cut -c1-330 $T/race2
