. /work/out6/b/lib.sh; L="shared one file=false"
v() { # title dirmode umask A-uid A-gid A-groups modeA modeB(extra)
new dw 41001:41000 $2; (as 41001 41000 when $T/dw/b.db "$8" $T/dw/.litedb-admission > $T/w2) & local bg=$!; sleep 2
mkdir -p $T/run-$4; chown $4:$5 $T/run-$4
setpriv --reuid=$4 --regid=$5 --groups=$6 env HOME=$T/run-$4 XDG_RUNTIME_DIR=$T/run-$4 TMPDIR=$T/run-$4 bash -c "umask $3; exec timeout 60 strace -f -qq -o /dev/null -e trace=fchmod,fchown,fsetxattr -e inject=fchmod,fchown,fsetxattr:delay_enter=80000 dotnet $H write $T/dw/a.db '$7'" > $T/w1; wait $bg; echo "$1 umask $3 [$7|$8]: A $(cut -c1-90 $T/w1) | B $(cut -c1-300 $T/w2)"; }
for u in 022 077; do for m in "" direct "$L"; do
v "2770, second account first" 2770 $u 41002 41002 41000 "" "$m"
v "0770 no setgid, second first" 770 $u 41002 41002 41000 "" "$m"
v "0770, root first" 770 $u 0 0 0 "" "$m"
v "0700, root first" 700 $u 0 0 0 "" "$m"
done; done
