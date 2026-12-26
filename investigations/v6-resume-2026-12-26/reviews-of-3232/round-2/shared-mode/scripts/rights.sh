#!/bin/bash
# Two accounts, directory shared by a group. app=41001:41000, monitor=41002:41000 (same group 41000).
H=/work/out/a/harness/bin/Release/net10.0/harness.dll
as() { local u=$1 g=$2; shift 2; mkdir -p /tmp/rva/run-$u; chown $u:$g /tmp/rva/run-$u; chmod 700 /tmp/rva/run-$u; \
  setpriv --reuid=$u --regid=$g --clear-groups env HOME=/tmp/rva/run-$u XDG_RUNTIME_DIR=/tmp/rva/run-$u TMPDIR=/tmp/rva/run-$u bash -c "umask 022; exec timeout 80 dotnet $H \"\$@\"" x "$@"; }
rm -rf /tmp/rva; mkdir -p /tmp/rva; chmod 755 /tmp/rva
new() { mkdir -p /tmp/rva/$1; chown $2 /tmp/rva/$1; chmod $3 /tmp/rva/$1; }

echo "== T19 app 41001 creates the db in Direct mode (umask 022), app stopped, monitor reads first in Shared"
new d1 41001:41000 2775
as 41001 41000 dwrite /tmp/rva/d1/t.db
ls -ln /tmp/rva/d1
echo "monitor read:"; as 41002 41000 read /tmp/rva/d1/t.db
ls -ln /tmp/rva/d1
echo "app write:"; as 41001 41000 write /tmp/rva/d1/t.db
echo "app read-only:"; as 41001 41000 read /tmp/rva/d1/t.db
echo "== control: app opens Shared first, monitor reads, app writes"
new d2 41001:41000 2775
as 41001 41000 dwrite /tmp/rva/d2/t.db
as 41001 41000 write /tmp/rva/d2/t.db
as 41002 41000 read /tmp/rva/d2/t.db
as 41001 41000 write /tmp/rva/d2/t.db
ls -ln /tmp/rva/d2

echo "== T2 owner not a member of the file's group (service 41001:41001, file 41001:41000 0660), developer 41002 in group opens first"
new d3 41001:41000 2770
as 41001 41000 dwrite /tmp/rva/d3/t.db; rm -rf /tmp/rva/d3/.litedb-admission; chmod 660 /tmp/rva/d3/t.db
echo "dev write:"; as 41002 41000 write /tmp/rva/d3/t.db
ls -ln /tmp/rva/d3
echo "service write:"; as 41001 41001 write /tmp/rva/d3/t.db
