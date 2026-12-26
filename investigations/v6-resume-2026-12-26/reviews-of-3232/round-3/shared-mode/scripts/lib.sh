H=/work/out3/a/harness/bin/Release/net10.0/harness.dll; T=/tmp/r3a; chmod 755 $T
as() { local u=$1 g=$2; shift 2; local ex=${GROUPS2:+--groups=$GROUPS2}; mkdir -p $T/run-$u; chown $u:$g $T/run-$u; chmod 700 $T/run-$u; 
  setpriv --reuid=$u --regid=$g ${ex:---clear-groups} env HOME=$T/run-$u XDG_RUNTIME_DIR=$T/run-$u TMPDIR=$T/run-$u bash -c "umask ${UM:-022}; exec timeout 80 dotnet $H \"\$@\"" x "$@"; }
new() { mkdir -p $T/$1; chown $2 $T/$1; chmod $3 $T/$1; }
acl() { python3 -I /work/out3/a/getacl.py "$@"; }
