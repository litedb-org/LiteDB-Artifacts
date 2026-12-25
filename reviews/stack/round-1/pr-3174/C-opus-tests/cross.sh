cd /tmp/scratchpad; rm -rf cx; mkdir cx; W="dotnet w5/bin/out/d.dll"; X="dotnet x6/bin/out/d.dll"
r(){ echo "\$ $*" | sed "s#/tmp/scratchpad/##g"; "$@" 2>&1; }
s(){ sha1sum cx/${1%.db}* 2>/dev/null | awk '{print $2":"substr($1,1,8)}' | tr '\n' ' '; echo; }
echo "== clean 5.0.21 file, readonly direct/shared, writable"
r $W make cx/a.db; r $W read cx/a.db; s a.db
r $X read cx/a.db readonly=true 5000; s a.db; r $X read cx/a.db "readonly=true;connection=shared" 5000; s a.db
r $X read cx/a.db "readonly=true;legacy index scan=false"; r $X read cx/a.db "readonly=true;connection=shared;legacy index scan=false"
r $W read cx/a.db
r $X read cx/a.db "connection=shared"; s a.db; r $W read cx/a.db; r $X read cx/a.db readonly=true
echo "== direct only-read converts?"
r $W make cx/b.db; r $X read cx/b.db ""; r $W read cx/b.db
echo "== killed 5.0.21 with WAL"
for m in "" "connection=shared" "readonly=true" "readonly=true;connection=shared"; do rm -f cx/c.db* cx/c-log.db; rm -rf cx/c.db-readers; r $W makewal cx/c.db; s c.db; r $X read cx/c.db "$m" 6000; s c.db; done
echo "== encrypted"
r $W make cx/e.db password=p; r $X read cx/e.db "password=p;readonly=true"; r $X read cx/e.db "password=p;connection=shared" 5001; r $X read cx/e.db "password=p"
echo "== backup beside newer WAL"
r $W make cx/g.db; cp cx/g.db cx/g.bak; (r $X hold cx/g.db "" 4000 & P=$!; sleep 2; cp cx/g.db cx/h.db; cp cx/g-log.db cx/h-log.db; wait); ls -la cx | grep " h"; cp cx/g.bak cx/h.db; r $X read cx/h.db ""; s h.db
echo "== cross process"
t(){ rm -f cx/p.db* cx/p-log.db; rm -rf cx/p.db-*; $X open cx/p.db "" >/dev/null; ($X hold cx/p.db "$1" 2500 2500 | sed 's/^/   holder: /' & sleep 1.2; echo "[$1] holding, open [$2]:"; $X open cx/p.db "$2"; sleep 1.7; echo "  after dispose, holder alive:"; $X open cx/p.db "$2"; wait); }
t "" ""; t "readonly=true" "readonly=true"; t "readonly=true" ""; t "" "readonly=true"; t "connection=shared" ""; t "" "connection=shared"; t "connection=shared" "connection=shared"; t "connection=shared" "connection=shared;readonly=true"; t "connection=shared;readonly=true" "connection=shared"; t "readonly=true" "connection=shared;readonly=true"
echo "== readonly shared holder on unconverted file, writer other process"
r $W make cx/q.db; ($X hold cx/q.db "readonly=true;connection=shared" 3000 & sleep 1.5; r $X read cx/q.db "connection=shared" 7000; wait); r $X read cx/q.db "connection=shared" 7000
echo "== move"; mkdir cx/mv; $X move $PWD/cx/mv/m
echo "== readonly dir shared without -lock"
mkdir cx/ro; r $W make cx/ro/z.db; chmod 555 cx/ro; r $X read cx/ro/z.db "readonly=true;connection=shared"; r $X read cx/ro/z.db "readonly=true"; chmod 755 cx/ro
echo "== rollback: v6 leftovers then 5.0.21"
r $W make cx/rb.db; cp cx/rb.db cx/rb.bak; r $X read cx/rb.db "connection=shared" 9000; cp cx/rb.bak cx/rb.db; r $W read cx/rb.db; r $W read cx/rb.db connection=shared; s rb.db
echo "== 5.0.21 shared while v6 lingers? stopped anyway"
