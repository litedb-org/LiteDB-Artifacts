. /work/out6/b/lib.sh
for v in old new; do H=/tmp/r6b-build/h$v/harness.dll
for m in 2733 1733 700; do for x in direct "" "shared one file=false"; do new ul 41001:41000 2775; mkdir -m $m $T/ul/.litedb-admission; [ $m = 700 ] || chown 41001:41000 $T/ul/.litedb-admission
[ $m = 700 ] && as 41001 41000 dwrite $T/ul/0.db && chmod 660 $T/ul/0.db
echo "$v admission $m [$x]: create $(as 41002 41000 opens "$T/ul/n{0}.db" "$x" 4) | same $(as 41002 41000 opens "$T/ul/n{0}.db" "$x" 4 same)  | existing: $([ $m = 700 ] && as 41002 41000 opens "$T/ul/{0}.db" "$x" 4 same)"; done; done; done
