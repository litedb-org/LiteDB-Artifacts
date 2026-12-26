# Two accounts create their first database in the same new 2770 directory at the same moment. usage: dirrace.sh umask n
. /work/out5/c/lib.sh; N=${2:-100}; export UM=$1; new dr 0:0 755; for i in $(seq 0 $((N-1))); do new dr/$i 41001:41000 2770; done
t0=$(( $(date +%s%3N) + 3000 ))
as 41001 41000 race "$T/dr/{0}/a.db" "" $N $t0 80 > $T/d1 2>&1 & as 41002 41000 race "$T/dr/{0}/b.db" "" $N $t0 80 > $T/d2 2>&1 & wait; echo "umask $1 A"; cat $T/d1; echo "umask $1 B"; cat $T/d2
