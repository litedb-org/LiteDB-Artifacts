# as dirrace.sh, with a second process of account A that creates a third database
. /work/out4/c/lib.sh; N=${2:-150}; export UM=$1; new dr 0:0 755; for i in $(seq 0 $((N-1))); do new dr/$i 41001:41000 2770; done
t0=$(( $(date +%s%3N) + 3500 )); for p in a:41001 c:41001 b:41002; do (as ${p#*:} 41000 race "$T/dr/{0}/${p%:*}.db" "" $N $t0 80 > $T/d-${p%:*} 2>&1) & sleep .2; done; wait; for p in a c b; do echo "umask $1 $p: $(tr '\n' '|' <$T/d-$p)"; done
