#!/bin/bash
# fault.sh scenario kind at [once]: inject an error at the n-th file operation. kind: ENOSPC, SHORT, EIO or SYNC
FT=${FT:?set FT to a work folder that build.sh filled}
s=$1; k=$2; n=$3; o=$4; d=$FT/f/$s-$k-$n$o; rm -rf $d $d.clear; mkdir -p $d
[ -n "$o" ] && export FI_ONCE=1
FI_V=1 FI_DIR=$d FI_KIND=$k FI_AT=$n LD_PRELOAD=$FT/shim.so timeout 60 dotnet $FT/bin/h.dll work $s $d >$d.out 2>&1; w=$?
f=$(grep -m1 -o "FAULT at .*" $d.out | sed "s#$d/##"); [ -z "$f" ] && { echo "$s $k $o NOFAULT"; rm -rf $d; exit; }
e=$(grep -m1 "work:" $d.out | sed "s#$d##g" | cut -c1-110)
ls $d | grep -v ACK | tr '\n' ' ' > $d.files
r=$(timeout 60 dotnet $FT/bin/h.dll after $s $d 2>&1 | sed "s#$d##g;s/[0-9]\{3,\}/#/g" | tail -1)
echo "$s $k $o | $f | exit $w $e | files $(cat $d.files | sed 's/path-[^ ]*//') | after: $r"
case "$r" in fine*) rm -rf $d $d.out $d.files;; esac
