# umask 022, no setgid bit: A = supplementary member of the team group, or root. B = owner of the directory. fchmod/fchown of A stretched by 150 ms
. /work/out4/c/lib.sh
v() { # title dirmode A-uid A-gid A-groups
new dw 41001:41000 $2; (as 41001 41000 when $T/dw/b.db "" $T/dw/.litedb-admission > $T/w2) & sleep 2.5
mkdir -p $T/run-$3; chown $3:$4 $T/run-$3
setpriv --reuid=$3 --regid=$4 --groups=$5 env HOME=$T/run-$3 XDG_RUNTIME_DIR=$T/run-$3 TMPDIR=$T/run-$3 bash -c "umask 022; exec timeout 60 strace -f -qq -o /dev/null -e trace=fchmod,fchown -e inject=fchmod,fchown:delay_enter=150000 dotnet $H write $T/dw/a.db" > $T/w1; wait; echo "$1: A $(cat $T/w1) | B $(cut -c1-60 $T/w2) ... $(grep -o 'open failed.*' $T/w2)"; }
v "control: setgid 2770, A second account" 2770 41002 41002 41000
v "0770 without setgid, A second account" 770 41002 41002 41000
v "0770 without setgid, A root" 770 0 0 0
v "0700 owner's directory, A root" 700 0 0 0
