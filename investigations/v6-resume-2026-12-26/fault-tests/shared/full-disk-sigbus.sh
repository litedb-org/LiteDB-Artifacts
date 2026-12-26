#!/bin/bash
# Repro: opening a one-file Shared database twice on a full disk kills the process (SIGBUS).
# Needs root (loop mount) and Linux. Usage: full-disk-sigbus.sh <ft binary> [<v5 binary>]
FT=$1; V5=$2; W=$(mktemp -d); truncate -s 24M $W/img; mkfs.ext4 -q -m 0 $W/img; mkdir $W/m; mount -o loop $W/img $W/m
trap 'umount $W/m; rm -rf $W' EXIT
DB=$W/m/t.db; C="Filename=$DB;Connection=Shared"
if [ -n "$V5" ]; then $V5 make $DB; else printf 'open\nbulk 0 300 200\nclose\n' | $FT repl "$C" >/dev/null; rm -f $DB-shm; fi
dd if=/dev/zero of=$W/m/ballast bs=4096 2>/dev/null; dd if=/dev/zero of=$W/m/ballast2 bs=1 count=4096 2>/dev/null
[ -n "$V5" ] && $V5 read $DB
for i in 1 2 3; do echo "--- open $i (new process)"; printf 'open\ncount\n' | $FT repl "$C"; echo "exit code ${PIPESTATUS[1]} (135 = killed by SIGBUS)"; stat -c '    -shm size %s, allocated blocks %b' $DB-shm; done
rm $W/m/ballast*; echo "--- after space is freed"; printf 'open\ncount\n' | $FT repl "$C"
echo "--- one process, two opens on a full disk"; rm -f $DB-shm; dd if=/dev/zero of=$W/m/ballast bs=4096 2>/dev/null
printf 'open\nopen\ncount\n' | $FT repl "$C"; echo "exit code ${PIPESTATUS[1]}"
