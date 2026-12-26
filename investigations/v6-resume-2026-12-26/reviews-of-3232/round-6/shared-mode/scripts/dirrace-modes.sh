# undelayed: which directory modes show it? arguments: mode umask n
. /work/out6/b/lib.sh; N=$3; new dr 0:0 755; for i in $(seq 0 $((N-1))); do new dr/$i 41001:41000 $1; done; export UM=$2
t0=$(( $(date +%s%3N) + 3000 ))
as 41001 41000 race "$T/dr/{0}/a.db" "" $N $t0 60 > $T/d1 2>&1 & as 41002 41000 race "$T/dr/{0}/b.db" "" $N $t0 60 > $T/d2 2>&1 & wait; echo "dir $1 umask $2: A ok $(grep -c x $T/d1) refused $(head -1 $T/d1) | B refused $(grep -c ' x ' $T/d2) $(head -1 $T/d2) $(grep -o '(retry [a-z]*)' $T/d2 $T/d1 | sort | uniq -c | tr '\n' ' ')"
