# service 41001:41001 owns the database (0660). The administrator let developer 41002:41002 in with an access list (setfacl -m u:41002:rw).
source <(sed -n '/^H=/,/^new()/p' /work/out/a/rights.sh); mkdir -p /tmp/rva; chmod 755 /tmp/rva; rm -rf /tmp/rva/a*
setup() { new $1 41001:41001 770; as 41001 41001 dwrite /tmp/rva/$1/t.db; rm -rf /tmp/rva/$1/.litedb-admission; chmod 660 /tmp/rva/$1/t.db; python3 -I /work/out/a/acl.py /tmp/rva/$1 41002 7 7 7 0; python3 -I /work/out/a/acl.py /tmp/rva/$1/t.db 41002 6 6 6 0; }
echo "== Shared: developer first, then the service"; setup a1
as 41002 41002 write /tmp/rva/a1/t.db; ls -ln /tmp/rva/a1; as 41001 41001 write /tmp/rva/a1/t.db
echo "== Direct rebuild by the developer, then the service"; setup a2
as 41002 41002 rebuild /tmp/rva/a2/t.db; ls -ln /tmp/rva/a2; as 41001 41001 dwrite /tmp/rva/a2/t.db
echo "== control: service first, developer second, service again"; setup a3
as 41001 41001 write /tmp/rva/a3/t.db; as 41002 41002 write /tmp/rva/a3/t.db; as 41001 41001 write /tmp/rva/a3/t.db
