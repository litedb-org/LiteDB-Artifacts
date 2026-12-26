import sys
sys.path.insert(0,'/tmp/v4x/r18')
from sum import load
n=sys.argv[1]; vs=sys.argv[3].split(',') if len(sys.argv)>3 else ('head','prev','old','base')
R={v:load(f'/tmp/v4x/r20/{n}-{v}.txt') for v in vs}
for s in map(int,sys.argv[2].split(',')):
    d=R[vs[0]][s]; print('#####',s,d['kind'],d['log'])
    for v in vs:
        x=R[v].get(s)
        if not x: continue
        print(' --',v,x['ex'] or '',x['idx'][:200]); print('    ',{k:q for k,q in x['res'].items() if q!='OK'})
        for m in x['rows'][:14]: print('      *',m[:420])
