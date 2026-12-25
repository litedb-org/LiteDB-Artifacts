S=$1; . <(sed 's/mut\.log/mut4.log/g' $1/run.sh) $1
t 12 "FullyQualifiedName~SharedLingerStamp|FullyQualifiedName~SharedLingerCore|FullyQualifiedName~SharedLingerParking|FullyQualifiedName~SharedLingerDrainRaces|FullyQualifiedName~SharedLingerReuseValidation"
t 13 "FullyQualifiedName~SharedLingerSweep"
t 14 "FullyQualifiedName~SharedLingerCloseReport|FullyQualifiedName~SharedLingerSweep"
t 15 "FullyQualifiedName~SharedLingerParking|FullyQualifiedName~SharedLingerReuseValidation|FullyQualifiedName~SharedLingerPath|FullyQualifiedName~SharedLingerDefault"
t 16 "FullyQualifiedName~SharedLingerParking|FullyQualifiedName~SharedLingerReuseValidation|FullyQualifiedName~Alias|FullyQualifiedName~SharedLingerPath|FullyQualifiedName~SharedLingerDefault"
t 17 "FullyQualifiedName~SharedLingerExclusive"
t 18 "FullyQualifiedName~CheckpointModes"
echo done4a >> $S/mut4.log
