import sys,io,contextlib,collections
nm,OTH=sys.argv[1],sys.argv[2]
with contextlib.redirect_stdout(io.StringIO()):
    sys.argv=['x',nm]; exec(open('/tmp/v4x/r20/bad.py').read())
for s in sorted(com):
    x,y=A[OTH][s],A['head'][s]
    m=[k for k in y if x.get(k,'')[:3]=='IMP' and y[k][:3]!='IMP']; p=[k for k in y if x.get(k,'')[:3] not in('IMP','SAM') and y[k][:3]=='IMP']
    if m: print(s,'lost',m,'won',p,R['head'][s]['kind'],R['head'][s]['log'][:6])
