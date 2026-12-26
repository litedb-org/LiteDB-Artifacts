# created-file window: creator bob (primary group bob), data file alice:dbg 0660 in a plain (not setgid) directory
P=/home/user/h/p/bin/Release/net8.0/p; export DOTNET_ROOT=/opt/dotnet
rm -rf /tmp/x3; mkdir /tmp/x3; chmod 777 /tmp/x3; cd /tmp/x3
run(){ u=$1; shift; setpriv --reuid=$u --regid=$(id -g $u) --init-groups env HOME=/tmp DOTNET_ROOT=/opt/dotnet "$P" "$@"; }
umask 002; run alice "open|Filename=x.db" "put|1|50" close >/dev/null; chown alice:dbg x.db; chmod 660 x.db
setpriv --reuid=bob --regid=$(id -g bob) --init-groups env HOME=/tmp DOTNET_ROOT=/opt/dotnet strace -f -e trace=open,openat,fchown,fchmod,fstat -o /tmp/x3/st "$P" "open|Filename=x.db" "put|100|5" close; grep -E "x-log|fchown|fchmod" st | cut -c1-170 | head; ls -la
