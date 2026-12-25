S=$1; . <(sed '/^dotnet build/d;/^: >/d' $S/run.sh) $S
t 5 "FullyQualifiedName~Two_processes_that_leave_together"
t 6 "FullyQualifiedName~SharedLingerWritableLeaverBound"
t 7 "FullyQualifiedName~SharedLingerTickerRaces"
t 10 "FullyQualifiedName~CheckpointModesPowerLoss"
t 11 "FullyQualifiedName~DamagedRedoAfterACopyStartedFromAFlaggedHeader"
t 2 "FullyQualifiedName~SharedLingerOptedOutLog"
echo done2 >> $S/mut.log
