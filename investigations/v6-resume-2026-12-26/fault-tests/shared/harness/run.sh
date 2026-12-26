# run.sh <timeout> name|args ... in parallel
t=$1; shift
for s in "$@"; do n=${s%%|*}; a=${s#*|}; timeout $t python3 /home/user/ftpy/orch.py --name $n $a > /home/user/ftpy/$n.txt 2>&1 & done; wait
for s in "$@"; do n=${s%%|*}; echo "== $n: pass $(grep -c 'pass$' $n.txt) fail $(grep -c 'FAIL$' $n.txt)"; grep -A6 'FAIL$' $n.txt | cut -c1-500 | head -${LINES_MAX:-14}; grep pass$ $n.txt | tail -1; sed -n '/--- errors/,$p' $n.txt | cut -c1-260 | head -${E:-12}; grep Traceback -A8 $n.txt; done
