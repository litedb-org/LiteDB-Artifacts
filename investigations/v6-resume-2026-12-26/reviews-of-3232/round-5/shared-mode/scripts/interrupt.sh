. /work/out5/c/lib.sh; L="shared one file=false"
i() { new it 41001:41000 2775; as 41001 41000 dwrite $T/it/t.db >/dev/null; chmod 660 $T/it/t.db; aside $T/it/.litedb-admission
(as 41002 41000 interrupt $T/it/t.db "$2" $T/it/go > $T/w2 2>&1) & sleep 1.5
: > $T/it/$1; chown 41001:41000 $T/it/$1; chmod 600 $T/it/$1; : > $T/it/go; sleep 1; chmod 660 $T/it/$1; aside $T/it/go; sleep .5; echo "$1 [$2] $(tr '\n' ' ' <$T/w2) | other process: $(as 41001 41000 write $T/it/t.db "$3")"; wait; }
i t.db-shm "" ""; i t.db-lock "" ""; i t.db-lock "$L" "$L"; i t-log.db direct ""; 
