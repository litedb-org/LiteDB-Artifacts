. /work/out5/c/lib.sh
for v in old new; do H=/tmp/r5c-build/h$v/harness.dll
for n in 0 1000 10000 50000; do new co 41001:41000 2770; mkdir $T/co/.litedb-admission; (cd $T/co/.litedb-admission; seq $n | sed 's/$/.lock/;s/^/path-0123456789012345678901234567890123/' | xargs -r touch); chown -R 41001:41000 $T/co/.litedb-admission; chmod 2770 $T/co/.litedb-admission
echo "$v listable, $n lock files: direct create $(as 41002 41000 opens "$T/co/{0}.db" direct 40) | direct same $(as 41002 41000 opens "$T/co/{0}.db" direct 40 same)| shared same $(as 41002 41000 opens "$T/co/{0}.db" "" 40 same)"; done
new co 0:0 1733; echo "$v dir 1733, admission made by its first user: $(as 41002 41002 opens "$T/co/{0}.db" direct 5)"
new co 0:0 1733; as 0 0 dwrite $T/co/x.db; ls -ld $T/co/.litedb-admission
for x in direct "" "shared one file=false"; do echo "$v dir 1733 made by root, [$x] $(as 41002 41002 opens "$T/co/{0}.db" "$x" 5) | same $(as 41002 41002 opens "$T/co/{0}.db" "$x" 8 same)"; done
sleep 3;  echo "$v after 3 s: $(as 41002 41002 opens "$T/co/{0}.db" "direct" 5 same)"
done
