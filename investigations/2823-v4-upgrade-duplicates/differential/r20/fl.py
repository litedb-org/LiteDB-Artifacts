import sys,io,contextlib
want=list(map(int,sys.argv[2].split(','))); 
with contextlib.redirect_stdout(io.StringIO()):
    sys.argv=['x',sys.argv[1]]; exec(open('/tmp/v4x/r20/bad.py').read())
for s in want:
    print('###',s,R['head'][s]['log'])
    for v in('head','prev','old','base'):
        print(' --',v,{k:(c.strip(),R[v][s]['addr'].get(k)) for k,c in A[v][s].items() if c.strip()!='IMP'})
        if v in('head','old'): [print('     *',m[:260]) for m in R[v][s]['rows']]
