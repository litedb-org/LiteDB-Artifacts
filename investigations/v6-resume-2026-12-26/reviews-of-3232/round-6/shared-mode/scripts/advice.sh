# The advice of the refusal, taken literally by the owner, with a database that is used in two-file mode (x.db-readers is a directory)
. /work/out6/b/lib.sh; L="shared one file=false"
t() { new ad 41001:41000 2770; as 41001 41000 dwrite $T/ad/x.db >/dev/null; chmod 660 $T/ad/x.db
echo "=== $1 [$2]"; as 41001 41000 killread $T/ad/x.db "$2" w 2>/dev/null; ls -la $T/ad | tail -n +4
[ $1 = control ] && { echo "B: $(as 41002 41000 write $T/ad/x.db "$2" | cut -c1-200)"; return; }
aside $T/ad/$1; : > $T/ad/$1; chown 41001:41000 $T/ad/$1; chmod 600 $T/ad/$1; touch -d '-1 min' $T/ad/$1
m=$(as 41002 41000 write $T/ad/x.db "$2"); echo "B before: $m"
c=$(echo "$m" | grep -o "chmod 660 .*"); echo "RUN AS OWNER: $c"; [ -n "$c" ] && setpriv --reuid=41001 --regid=41000 --clear-groups bash -c "$c"; ls -la $T/ad | tail -n +4
echo "B after: $(as 41002 41000 write $T/ad/x.db "$2" | cut -c1-300)"; echo "A after: $(as 41001 41000 write $T/ad/x.db "$2" | cut -c1-300)"; echo "A default after: $(as 41001 41000 write $T/ad/x.db | cut -c1-300)"; }
t control "$L"; t x.db-lock "$L"; t x.db-lock ""; t x.db-shm ""; t x-log.db ""
