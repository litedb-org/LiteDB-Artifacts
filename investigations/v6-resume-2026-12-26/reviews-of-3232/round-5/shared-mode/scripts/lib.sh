# reviewer C round 5. Nothing is deleted: "new" and "aside" move an old test directory into $T/old
H=${H:-/tmp/r5c-build/hnew/harness.dll}; T=/tmp/r5c; mkdir -p $T/old; chmod 755 $T; chmod 700 $T/old
as() { local u=$1 g=$2; shift 2; mkdir -p $T/run-$u; chown $u:$g $T/run-$u; chmod 700 $T/run-$u
  setpriv --reuid=$u --regid=$g --clear-groups env HOME=$T/run-$u XDG_RUNTIME_DIR=$T/run-$u TMPDIR=$T/run-$u bash -c "umask ${UM:-022}; exec timeout 80 $PRE dotnet $H \"\$@\"" x "$@"; }
aside() { for p in "$@"; do [ -e "$p" ] && mv "$p" "$(mktemp -d $T/old/XXXXXX)/"; done; true; }
new() { aside "$T/$1"; mkdir -p "$T/$1"; chown $2 "$T/$1"; chmod $3 "$T/$1"; }
acl() { python3 -I /work/out3/a/getacl.py "$@"; }
