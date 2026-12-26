W=/tmp/two/w; rm -rf $W; mkdir -p $W; chmod 755 $W
as(){ local u=$1 g=$2; shift 2; mkdir -p $W/run-$u; chown $u $W/run-$u; chmod 700 $W/run-$u
 setpriv --reuid=$u --regid=$g --clear-groups env -i PATH=/tmp/nr/dotnet:/usr/bin:/bin DOTNET_ROOT=/tmp/nr/dotnet DOTNET_DbgEnableMiniDump=0 HOME=$W/run-$u XDG_RUNTIME_DIR=$W/run-$u TMPDIR=$W/run-$u bash -c 'umask 022; exec timeout 80 dotnet '$APP' "$@"' x "$@" 2>/dev/null | sed "s/^/   $u: /"; }
acl(){ python3 -I - "$@" <<'E'
import os,struct,sys
p,who,o,u,g,m,x=sys.argv[1],int(sys.argv[2]),*map(int,sys.argv[3:8])
e=lambda t,p,i=0xffffffff: struct.pack('<HHI',t,p,i)
os.setxattr(p,'system.posix_acl_access',struct.pack('<I',2)+e(1,o)+e(2,u,who)+e(4,g)+e(16,m)+e(32,x))
E
}
show(){ for f in $W/$1/*; do python3 -I - $f <<'E'
import os,struct,sys
p=sys.argv[1]; s=os.stat(p); n={1:'u:',2:'u:%d',4:'g:',8:'g:%d',16:'m:',32:'o:'}
try:
 b=os.getxattr(p,'system.posix_acl_access'); l=' '.join((n[t]%i if '%' in n[t] else n[t])+'='+str(q) for t,q,i in struct.iter_unpack('<HHI',b[4:]))
except OSError: l=''
print('     ',os.path.basename(p),s.st_uid,s.st_gid,oct(s.st_mode&0o777),l)
E
done; }
S=41001; D=41002; G=41000
echo "T2 service $S owns, group $G; service not in the group; developer (group $G) first"
mkdir $W/d; chown $S:$G $W/d; chmod 2777 $W/d; as $S $S setup $W/d/t.db; chown $S:$G $W/d/t.db; chmod 660 $W/d/t.db; as $D $G shared $W/d/t.db; show d; as $S $S shared $W/d/t.db; as $D $G shared $W/d/t.db; as $S $S shared $W/d/t.db ro
for m in shared shared-rebuild direct-rebuild shared-crash; do n=a-$m
echo "ACL developer first: $m"; mkdir $W/$n; chown $S:$S $W/$n; chmod 770 $W/$n; as $S $S setup $W/$n/t.db; rm -rf $W/$n/.litedb-admission; chmod 660 $W/$n/t.db; acl $W/$n $D 7 7 7 7 0; acl $W/$n/t.db $D 6 6 6 6 0
as $D $D $m $W/$n/t.db; show $n; as $S $S shared $W/$n/t.db; as $S $S direct-rebuild $W/$n/t.db; as $D $D shared $W/$n/t.db; as 41009 41009 direct $W/$n/t.db; ls -la $W/$n/.litedb-admission 2>/dev/null; done; show a-direct-rebuild
