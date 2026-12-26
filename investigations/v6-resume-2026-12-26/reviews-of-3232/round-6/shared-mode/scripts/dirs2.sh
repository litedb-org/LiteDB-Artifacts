# as dirs.sh, for a database that is created
. /work/out6/b/lib.sh
for x in "" "direct"; do for m in 000 700 710 750 2733; do new cd 41001:41000 2770; mkdir $T/cd/.litedb-admission; chown 41001:41000 $T/cd/.litedb-admission; chmod $m $T/cd/.litedb-admission; touch -d '-1 min' $T/cd/.litedb-admission
: > $T/cd/go; echo "[$x] $m: $(as 41002 41000 when $T/cd/n.db "$x" $T/cd/go | cut -c1-1000)"; done; done
