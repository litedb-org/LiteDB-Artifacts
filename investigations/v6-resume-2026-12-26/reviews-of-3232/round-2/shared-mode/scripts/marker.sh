# Both accounts in group 41000, data 0660. Account 41002 is killed during a rebuild, then 41001 opens.
source <(sed -n '/^H=/,/^new()/p' /work/out/a/rights.sh); mkdir -p /tmp/rva; chmod 755 /tmp/rva
asu() { local m=$1; shift; eval "$(declare -f as | sed "s/umask 022/umask $m/; s/^as /asm /")"; asm "$@"; }
for m in 022 077; do echo "== umask of the rebuilding account: $m"; rm -rf /tmp/rva/m1; new m1 41001:41000 2770
as 41001 41000 dwrite /tmp/rva/m1/t.db; chmod 660 /tmp/rva/m1/t.db; rm -rf /tmp/rva/m1/.litedb-admission
asu $m 41002 41000 crashrebuild /tmp/rva/m1/t.db; ls -ln /tmp/rva/m1 | grep rebuild
as 41001 41000 write /tmp/rva/m1/t.db; done
