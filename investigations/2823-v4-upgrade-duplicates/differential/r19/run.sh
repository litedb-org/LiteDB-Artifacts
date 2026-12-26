# name from to profile budget
export PATH=/root/.dotnet:$PATH; cd /tmp/v4x/r19; for v in head base old; do dotnet f-$v/LiteDB.Tests.dll $2 $3 /dev/shm/r19-$1-$v $4 $5 > $1-$v.txt 2>$1-$v.err & done; wait; head -c 600 $1-*.err; python3 -I /tmp/v4x/r18/sum.py $1-head.txt $1-base.txt $1-old.txt
