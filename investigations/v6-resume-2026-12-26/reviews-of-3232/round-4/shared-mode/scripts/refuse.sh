# files of A that never get rights for B: how long does B's refusal take, and what does it say? "new" = touched just before
. /work/out4/c/lib.sh
r() { # files extra age
new rf 41001:41000 2775; as 41001 41000 dwrite $T/rf/t.db >/dev/null; chmod 660 $T/rf/t.db; rm -rf $T/rf/.litedb-admission
(as 41002 41000 when $T/rf/t.db "$2" $T/rf/go > $T/w2 2>&1) & sleep 2.2
for f in $1; do : > $T/rf/$f; chown 41001:41000 $T/rf/$f; chmod 600 $T/rf/$f; [ "$3" = old ] && touch -d '-1 min' $T/rf/$f; done
[ "$3" = skew ] && touch -d '+1 min' $T/rf/*
: > $T/rf/go; wait; echo "[$1] [$2] $3: $(cut -c1-260 $T/w2)"; }
L="shared one file=false"
for a in new old skew; do for x in "" "readonly=true" "$L" "direct" "direct;readonly=true"; do r "t.db-shm t.db-lock t-log.db" "$x" $a; done; done
r t.db-shm "" new; r t.db-shm "readonly=true" new; r t.db-lock "" new; r t-log.db "" new; r t-log.db "direct" new; r t-log.db "readonly=true" new;  r t.db-shm "direct" new
# admission directory that stays closed
for m in 700 750; do new rf 41001:41000 2770; (as 41002 41000 when $T/rf/n.db "" $T/rf/go > $T/w2 2>&1) & sleep 2.2; mkdir -m $m $T/rf/.litedb-admission; chown 41001:41000 $T/rf/.litedb-admission; : > $T/rf/go; wait; echo "admission dir $m: $(cut -c1-420 $T/w2)"; done
