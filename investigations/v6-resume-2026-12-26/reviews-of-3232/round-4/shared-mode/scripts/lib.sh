H=/work/out4/c/harness/bin/Release/net10.0/harness.dll; T=/tmp/r4c; chmod 755 $T
# PRE: command prefix, for example a strace injection that stretches the window
as() { local u=$1 g=$2; shift 2; mkdir -p $T/run-$u; chown $u:$g $T/run-$u; chmod 700 $T/run-$u
  setpriv --reuid=$u --regid=$g --clear-groups env HOME=$T/run-$u XDG_RUNTIME_DIR=$T/run-$u TMPDIR=$T/run-$u bash -c "umask ${UM:-022}; exec timeout 80 $PRE dotnet $H \"\$@\"" x "$@"; }
new() { rm -rf $T/$1; mkdir -p $T/$1; chown $2 $T/$1; chmod $3 $T/$1; }
acl() { python3 -I /work/out3/a/getacl.py "$@"; }
