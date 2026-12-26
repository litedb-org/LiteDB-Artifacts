# Admission directory / its lock file closed for good: what does each mode say, and does the advice name the thing that is closed?
. /work/out6/b/lib.sh
for x in "" "direct" "readonly=true" "direct;readonly=true"; do for v in dir000 dir700 dir711 dir733 lock600; do new cd 41001:41000 2770; as 41001 41000 dwrite $T/cd/x.db >/dev/null; chmod 660 $T/cd/x.db
[ $v = lock600 ] && chmod 600 $T/cd/.litedb-admission/*; [ $v != lock600 ] && { chmod ${v#dir} $T/cd/.litedb-admission; chmod g-s $T/cd/.litedb-admission; }
[ $v = lock600 ] || touch -d '-1 min' $T/cd/.litedb-admission
: > $T/cd/go; echo "[$x] $v: $(as 41002 41000 when $T/cd/x.db "$x" $T/cd/go | cut -c1-900)"; done; done
