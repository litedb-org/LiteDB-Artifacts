#!/bin/bash
# build-lock.sh <command...>: runs a build or test while it holds one of the five  machine-wide build locks.
# It takes the first free lock. Those who wait stand in line (queue.lock), so nobody is passed over.
# The command does not inherit the locks: a compiler server that outlives it cannot keep one.
[ $# -gt 0 ] || { echo "usage: $0 <command...>" >&2; exit 2; }
dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
start=$SECONDS
exec 8>>"$dir/queue.lock"
flock -n 8 || { echo "build-lock: waiting in line since $(date +%T)" >&2; flock 8; }
while :; do
  for i in 0 1 2 3 4; do
exec 9>>"$dir/build-$i.lock"
    flock -n 9 && break 2
  done
  sleep 3 8>&- 9>&-
done
exec 8>&-
echo "build-lock: took build-$i.lock at $(date +%T) after $((SECONDS - start)) s" >&2
nice -n 10 "$@" 8>&- 9>&-
