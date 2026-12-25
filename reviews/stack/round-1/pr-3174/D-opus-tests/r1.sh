S=$1; . <(sed "/^dotnet build/d;/^: >/d" $1/run.sh) $1
t 0 "FullyQualifiedName~SharedLingerStampComponents|FullyQualifiedName~SharedLingerDrainRaces|FullyQualifiedName~SharedConnectionLease_Tests|FullyQualifiedName~SharedLingerExclusiveSequence|FullyQualifiedName~SharedLingerParkingState"
t 1 "FullyQualifiedName~SharedLingerStampComponents"
t 3 "FullyQualifiedName~SharedConnectionLease"
t 4 "FullyQualifiedName~SharedLingerDrainRaces"
t 8 "FullyQualifiedName~SharedLingerParkingState"
t 9 "FullyQualifiedName~SharedLingerExclusiveSequence"
echo done1b >> $1/mut.log
