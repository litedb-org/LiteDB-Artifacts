import sys,json,collections,re
D='/tmp/v4x/r19/'
def load(f): return {d['seed']:d for d in map(json.loads,open(f))}
n=sys.argv[1]; show=int(sys.argv[2]) if len(sys.argv)>2 else 2; only=sys.argv[3] if len(sys.argv)>3 else None
R={v:load(f'{D}{n}-{v}.txt') for v in('head','base','old')}
def cat(v):
    w=v.replace('~','').strip()
    if w.startswith('+REP'): w='OK'+w
    w=re.sub(r'EXTRA .*','EXTRA',w); return w
G=collections.defaultdict(list)
nd=0
for s,h in R['head'].items():
    for k,v in h['res'].items():
        if 'SAMECOL' in v or v.replace('~','').strip() in('SILENT','VAGUE') : G['!! HEAD '+cat(v)].append((s,k))
    if h['ex']: G['!! HEAD EX '+h['ex'][:70]].append((s,''))
    o=R['old'].get(s); b=R['base'].get(s)
    if not o: continue
    df=False
    if (h['ex'] or '')!=(o['ex'] or ''): G['EX old '+str(o['ex'])[:60]+' head '+str(h['ex'])[:60]].append((s,'')); continue
    for k in sorted(set(h['res'])|set(o['res'])):
        x,y=cat(o['res'].get(k,'-')),cat(h['res'].get(k,'-'))
        if x!=y: G[f'old {x} -> head {y} (base {cat(b["res"].get(k,"-")) if b and not b["ex"] else "EX" if b else "none"})'].append((s,k)); df=True
    if h['idx']!=o['idx']: G['idx old/head'].append((s,'')); df=True
    if not df and sorted(h['rows'])!=sorted(o['rows']):
        G['only rows: %+d'%(len(h['rows'])-len(o['rows']))].append((s,'')); df=True
    nd+=df
    if b and not b['ex'] and not h['ex']:
        for k,v in h['res'].items():
            x,y=cat(b['res'].get(k,'-')),cat(v)
            if x in('OK','OK+REP') and y not in('OK','OK+REP','REP'): G[f'BASE {x} -> head {y} (old {cat(o["res"].get(k,"-"))})'].append((s,k))
            if x not in('VAGUE','SILENT') and y in('VAGUE','SILENT'): G[f'BASE!! {x} -> head {y}'].append((s,k))
print(len(R['head']),'files,',nd,'differ from old')
for g in sorted(G):
    seeds=[]; print(len(G[g]),g,len({s for s,_ in G[g]}),'files')
    if only and only not in g: continue
    for s,k in G[g]:
        if s in seeds: continue
        seeds.append(s)
        if len(seeds)>show: break
        print('    ',s,k,R['head'][s]['kind'],R['head'][s]['log'][:9])
