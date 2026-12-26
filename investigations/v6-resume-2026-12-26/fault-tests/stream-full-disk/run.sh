#!/bin/bash
# Needs root (tmpfs) and a LiteDB checkout. Usage: run.sh <repo> [free KB ...]
set -e
here=$(cd "$(dirname "$0")" && pwd); repo=$1; shift; w=$(mktemp -d); mkdir $w/m
cp -r $here/writer $here/reader $w/
dotnet build $w/writer -v q --nologo | grep -E "error" || true
LiteDBRepo=$repo dotnet build $w/reader -v q --nologo | grep -E " error " || true
W="dotnet $w/writer/bin/Debug/net8.0/writer.dll"; R="dotnet $w/reader/bin/Debug/net8.0/reader.dll"
$W $w/old.db; size=$(($(stat -c %s $w/old.db) / 1024)); echo "5.0.21 file: $size KB"
for free in ${@:-0 200 400 4000}; do
  mount -t tmpfs -o size=$((size + free))k tmpfs $w/m
  cp $w/old.db $w/m/a.db
  echo "=== $free KB free: open through a FileStream"; $R stream $w/m/a.db
  cmp -s $w/old.db $w/m/a.db && echo "--- file unchanged" || echo "--- file CHANGED"
  mount -o remount,size=64m $w/m
  echo "--- space freed: open by name"; cp $w/m/a.db $w/copy.db; rm -f $w/copy-log.db; $R name $w/copy.db
  echo "--- space freed: open through a FileStream"; $R stream $w/m/a.db
  umount $w/m
done
rm -r $w
