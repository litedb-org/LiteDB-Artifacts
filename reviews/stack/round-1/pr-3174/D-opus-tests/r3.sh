S=$1; . <(sed 's/mut\.log/mut3.log/g' $1/run.sh) $1
t 0 "FullyQualifiedName~InspectionPinProof"
t 7 "FullyQualifiedName~InspectionPinProof"
for i in 1 2 3 4 5 6 7 8; do t 7 "FullyQualifiedName~Reopen_while_the_idle_participant_drains"; done
echo done3 >> $S/mut3.log
