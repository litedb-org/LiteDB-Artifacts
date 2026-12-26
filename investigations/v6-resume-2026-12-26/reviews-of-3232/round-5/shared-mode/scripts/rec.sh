# the recovery by the other account is cut too, with the coordination files deleted before
export H=/tmp/r5c-build/htest/harness.dll; . /work/out5/c/lib.sh; eval "$(sed -n '/^w()/,/^ setpriv/p' /work/out5/c/cut.sh)"
for s in recovery-exclusive recovery-verified recovery-candidate-retracted recovery-source-restored recovery-log-restored recovery-candidate-cleaned recovery-complete; do
D=rec; new $D 41001:41000 770; w 41001 dwrite $T/$D/t.db >/dev/null; chown 41001:41000 $T/$D/t.db; chmod 660 $T/$D/t.db
w 41002 cut $T/$D/t.db "" after-temp-install >/dev/null; aside $T/$D/t.db-shm $T/$D/t.db-lock; c=$(w 41003 cut $T/$D/t.db "" $s 1 open); [ $s = recovery-source-restored ] && aside $T/$D/t.db-shm $T/$D/t.db-lock
echo "$s: $(echo "$c" | cut -c1-90) files $(ls $T/$D | tr '\n' ' ') || owner: $(w 41001 write $T/$D/t.db| cut -c1-260) | $(w 41002 write $T/$D/t.db| cut -c1-260) | $(w 41003 dwrite $T/$D/t.db| cut -c1-200)"; done
