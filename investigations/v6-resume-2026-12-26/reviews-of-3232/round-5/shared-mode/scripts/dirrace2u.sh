# undelayed race, umask 022, 0770 without setgid; A = supplementary member, B = owner
. /work/out5/c/lib.sh; N=${1:-300}; M=${2:-770}; new dr 0:0 755; for i in $(seq 0 $((N-1))); do new dr/$i 41001:41000 $M; done; mkdir -p $T/run-41002; chown 41002 $T/run-41002
t0=$(( $(date +%s%3N) + 3000 ))
setpriv --reuid=41002 --regid=41002 --groups=41000 env HOME=$T/run-41002 XDG_RUNTIME_DIR=$T/run-41002 TMPDIR=$T/run-41002 bash -c "umask ${U:-022}; exec dotnet $H race '$T/dr/{0}/a.db' '' $N $t0 80" > $T/d1 2>&1 & as 41001 41000 race "$T/dr/{0}/b.db" "" $N $t0 80 > $T/d2 2>&1 & wait; echo A; cut -c1-300 $T/d1; echo B; cut -c1-300 $T/d2 | sort | cut -c1-120 | sed 's/dr.[0-9]*/dr\/N/' | uniq -c
