import sys,collections
sys.path.insert(0,'/tmp/v4x/r18')
from sum import load
if True:
  pass
n=sys.argv[1]; show=int(sys.argv[2]) if len(sys.argv)>2 else 2; only=sys.argv[3] if len(sys.argv)>3 else None
R={v:load(f'/tmp/v4x/r18/{n}-{v}.txt') for v in('head','base','old')}
def rank(v):
    w=v.replace('~','').strip()
    if 'MOVED' in w or 'EXTRA' in w or 'TWICE' in w: return -1
    b=w.split('+')[0].split(' ')[0]
    return {'OK':9,'':9,'CHANGED':8,'REP':7,'NAMED':5,'ID':4,'PAGE':3,'COUNT':2,'VAGUE':1,'SILENT':0}[b]
G=collections.defaultdict(list)
for s,h in R['head'].items():
    for k,v in h['res'].items():
        if rank(v)<=1: G['HEAD '+v.split(' c')[0]].append((s,k))
    if h['ex']: G['HEAD EX '+h['ex'][:60]].append((s,''))
    for p in('base','old'):
        o=R[p].get(s)
        if not o: continue
        if o['ex']:
            continue
        if h['ex']: G[f'EX only head vs {p}'].append((s,'')); continue
        for k in set(h['res'])|set(o['res']):
            a=h['res'].get(k,'OK'); b=o['res'].get(k,'OK')
            if rank(a)<rank(b): G[f'{p} {b} -> head {a}'].append((s,k))
            elif rank(a)>rank(b): G[f'zbetter {p} {b} -> head {a}'].append((s,k))
        if h['idx']!=o['idx']: G[f'idx differs {p}'].append((s,o['idx']+' -> '+h['idx']))
for g in sorted(G):
    if g.startswith('zbetter'): print(len(G[g]),g[:90]); continue
    seeds=[]; print(len(G[g]),g, len({s for s,_ in G[g]}),'files')
    if only and only not in g: continue
    for s,k in G[g]:
        if s in seeds: continue
        seeds.append(s)
        if len(seeds)>show: break
        print('    ',s,k,R['head'][s]['kind'],R['head'][s]['log'])
