export PATH=/root/.dotnet:$PATH
run(){ lib=$1; pre=$2; H=/tmp/m/h_$pre; rm -rf $H; cp -r /tmp/m/h $H; cp $lib/LiteDB.dll $H/
 for x in "/tmp/v2y/e2 e2 5000 5250" "/tmp/v2y/e3 e3 9000 9250" "/tmp/v2y/d d 20000 20150" "/tmp/v1z/ch ch 0 20"; do read dir n a b <<< "$x"; o=/tmp/m/${pre}_$n; rm -rf $o; mkdir -p $o; dotnet $H/up.dll $dir $o $a $b >/tmp/m/$pre.log 2>&1 || tail -3 /tmp/m/$pre.log; done; }
(run /tmp/m/lib s) & (run /tmp/m/blib b) & wait
