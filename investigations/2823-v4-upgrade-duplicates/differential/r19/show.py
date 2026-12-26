import sys,json
n=sys.argv[1]; R={v:{d['seed']:d for d in map(json.loads,open(f'/tmp/v4x/r19/{n}-{v}.txt'))} for v in('base','old','head')}
for s in map(int,sys.argv[2].split(',')):
    d=R['head'][s]; print('#####',s,d['kind'],d['log'])
    for v in('base','old','head'):
        x=R[v].get(s)
        if not x: continue
        print(' --',v,x['ex'] or '',{k:q for k,q in x['res'].items() if q!='OK'},x['idx'][:200])
        o=R['head' if v=='old' else 'old'].get(s,x)['rows']
        for m in x['rows'][:14]: print('     ',' ' if m in o else '*',m[:330])
