S=$1; . <(sed '/^dotnet build/d;/^: >/d;s/mut\.log/mut4.log/g' $1/run.sh) $1
t 19 "FullyQualifiedName~CheckpointModes"
t 20 "FullyQualifiedName~SharedLingerIdleCheckpoint|FullyQualifiedName~SharedLingerWritableLeaver_"
t 21 "FullyQualifiedName~SharedLingerStamp|FullyQualifiedName~SharedLingerCore|FullyQualifiedName~SharedLingerReuseValidation"
t 23 "FullyQualifiedName~SharedLingerWritableLeaver|FullyQualifiedName~SharedLingerCloseReport"
t 24 "FullyQualifiedName~SharedLingerOptedOut"
t 25 "FullyQualifiedName~SharedLingerHandles"
t 26 "FullyQualifiedName~SharedLingerParking"
t 27 "FullyQualifiedName~SharedLingerIdleCheckpoint|FullyQualifiedName~SharedLingerWritableLeaver_"
echo done4b >> $S/mut4.log
