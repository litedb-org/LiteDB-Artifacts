S=$1; . <(sed '/^dotnet build/d;/^: >/d;s/mut\.log/mut6.log/g' $1/run.sh) $1
t 15 "FullyQualifiedName~SharedLingerCanonicalPath"
t 16 "FullyQualifiedName~SharedLingerCanonicalPath"
t 12 "FullyQualifiedName~SharedLingerRemoteCommit|FullyQualifiedName~SharedLingerGate|FullyQualifiedName~SharedParticipantLinger|FullyQualifiedName~SharedLingerOptedOut"
t 21 "FullyQualifiedName~SharedLingerRemoteCommit|FullyQualifiedName~SharedLingerOptedOut|FullyQualifiedName~SharedLingerGate|FullyQualifiedName~SharedParticipantLinger"
echo done6 >> $S/mut6.log
