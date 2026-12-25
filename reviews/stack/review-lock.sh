#!/bin/bash
# bash review-lock.sh <command...>: one place of its own for small builds and tests of the reviewers, next to the three
# places of build-lock.sh. One command at a time, no full suites. The command does not inherit the lock.
[ $# -gt 0 ] || { echo "usage: bash $0 <command...>" >&2; exit 2; }
dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
start=$SECONDS
exec 9>>"$dir/build-review.lock"
flock 9
echo "review-lock: started at $(date +%T) after $((SECONDS - start)) s" >&2
nice -n 10 "$@" 9>&-
