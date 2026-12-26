# a log left by 5.0.21 after a kill, then the first open with v6
export DOTNET_ROOT=/opt/dotnet; P=/home/user/h/p/bin/Release/net8.0/p; P5=/home/user/h/p5/bin/Release/net8.0/p5; umask 022
as(){ u=$1; shift; if [ $u = root ]; then env HOME=/root "$@"; else setpriv --reuid=$u --regid=$(id -g $u) --init-groups env HOME=/tmp/h-$u XDG_RUNTIME_DIR=/tmp/h-$u DOTNET_ROOT=/opt/dotnet "$@"; fi; }
t(){ # title owner:group mode logowner:group logmode opener conn
  rm -rf /tmp/nw; mkdir -m 777 /tmp/nw; cd /tmp/nw; $P5 "open|Filename=x.db" "put|1|300" kill >/dev/null 2>&1
 chown $2 x.db; chmod $3 x.db; chown $4 x-log.db; chmod $5 x-log.db; before=$(stat -c '%U:%G %a' x-log.db)
 out=$(as $6 $P "open|Filename=x.db$7" "sh|stat -c '%U:%G %a' x-log.db" count close 2>&1 | grep -v "^ok" | cut -c1-150| tr '\n' ';'); echo "$1 | data $2 $3 | log $before | $6$7 -> $out after close: $(ls x-log.db 2>&1 | cut -c1-20)"; }
for c in "" ";Connection=shared"; do
t "own log" alice:alice 600 alice:alice 644 alice "$c"
t "root opens" alice:alice 600 root:root 644 root "$c"
t "other owner, member" alice:dbg 660 bob:bob 644 bob "$c"
t "other owner, not mine" alice:dbg 660 bob:bob 644 alice "$c"
t "wide on purpose" alice:dbg 664 alice:alice 644 alice "$c"
t "private log" alice:dbg 660 alice:dbg 600 alice "$c"
done
t "read-only" alice:alice 600 alice:alice 644 alice ";ReadOnly=true"
