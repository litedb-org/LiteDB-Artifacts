#!/bin/bash
while true; do
  for slot in 0 1 2; do
    flock -n -E 77 -o /tmp/litedb-proto/reviews/stack/build-$slot.lock nice -n 10 "$@"
    result=$?
    if [ "$result" != 77 ]; then exit "$result"; fi
  done
  sleep 2
done
