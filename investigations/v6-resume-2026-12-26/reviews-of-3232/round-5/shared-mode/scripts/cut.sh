# usage: cut.sh rebuilder(own|sec|root) keep|nocoord extra-cut extra-open
export H=/tmp/r5c-build/htest/harness.dll; . /work/out5/c/lib.sh
w() { local u=$1; shift; mkdir -p $T/run-$u; chown $u $T/run-$u; chmod 700 $T/run-$u; local g="--groups=41000"; [ $u = 0 ] && g=--clear-groups
 setpriv --reuid=$u --regid=$u $g env HOME=$T/run-$u XDG_RUNTIME_DIR=$T/run-$u TMPDIR=$T/run-$u bash -c "umask ${UM:-077}; exec timeout 60 dotnet $H \"\$@\"" x "$@" 2>&1; }
case $1 in own) R=41001 O=41002;; sec) R=41002 O=41001;; root) R=0 O=41002;; esac
for s in ${S:-marker-written marker-published marker-durable before-log-backup after-log-backup after-source-backup before-temp-install after-temp-install before-recovery-marker-delete}; do
D=cu-$1-$2; new $D 41001:41000 770; w 41001 dwrite $T/$D/t.db >/dev/null; chown 41001:41000 $T/$D/t.db; chmod 660 $T/$D/t.db; 
w $R cut $T/$D/t.db "$3" $s > $T/$D.out; [ $2 = nocoord ] && aside $T/$D/t.db-shm $T/$D/t.db-lock
echo "$1 $2 [$3|$4] $s: $(tail -1 $T/$D.out | cut -c1-80) files $(ls $T/$D | tr '\n' ' ') || other: $(w $O write $T/$D/t.db "$4" | cut -c1-260) | rebuilder: $(w $R write $T/$D/t.db "$4"| cut -c1-260) | third: $(w 41003 write $T/$D/t.db "$4"| cut -c1-200) | other direct: $(w $O dwrite $T/$D/t.db| cut -c1-200)"
done
