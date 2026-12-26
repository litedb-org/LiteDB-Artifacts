export PATH=/root/.dotnet:$PATH; cd /tmp/v3x/r20; mkdir -p f; F=f/$1-$2-$3.db; dotnet oh/p.dll make $PWD/$F $1 $2 $3
for l in ${L:-b p h}; do mkdir -p f/$l; cp $F f/$l/x.db; timeout ${T:-60} dotnet o$l/p.dll up $PWD/f/$l/x.db $l $4 || echo "$l killed/failed $?"; rm -rf f/$l; done; rm -f $F
