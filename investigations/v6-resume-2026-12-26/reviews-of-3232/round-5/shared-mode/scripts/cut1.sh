export H=/tmp/r5c-build/htest/harness.dll; . /work/out5/c/lib.sh
new cu 41001:41000 2770; as 41001 41000 dwrite $T/cu/t.db; chmod 660 $T/cu/t.db
SHOW=1 as 41002 41000 cut $T/cu/t.db "$1" zzz; ls -lA $T/cu
