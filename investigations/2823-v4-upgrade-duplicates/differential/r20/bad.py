import sys,json,re,collections
D='/tmp/v4x/r20/'; n=sys.argv[1]; show=int(sys.argv[2]) if len(sys.argv)>2 else 3
def load(v): return {d['seed']:d for d in map(json.loads,open(f'{D}{n}-{v}.txt'))}
IMP=('OK','CHANGED','MOVED','TWICE')
def imp(v): return any(w in v for w in IMP) or v.strip() in('~','')or v.startswith('+REP')
def ana(d):
    f={}; inv=collections.defaultdict(set)
    for k,a in d['addr'].items(): inv[a].add(k)
    for m in d['rows']:
        if 'were not copied' in m:
            for a in re.findall(r'(\d+:\d+) \(',m.split('leads to them:')[-1]):
                for k in inv.get(a,()):
                    if imp(d['res'][k]): f[k]='false notcopied'
        elif re.search(r'was not found at|cannot be read|were not found on|was not copied|were not copied',m) and 'was read' not in m:
            for a in re.findall(r'index entry (\d+:\d+)',m):
                k=d['nodes'].get(a)
                if k in d['res'] and imp(d['res'][k]): f.setdefault(k,'false entryloss')
        elif 'No data block leads' in m: pass
    r={k:('IMP ' if imp(v) else 'LOST ' if v.strip('~ ') in('NAMED','REP','ID') else 'WEAK ' if v.strip('~ ') in('PAGE','COUNT') else 'SILENT ')+f.get(k,'') for k,v in d['res'].items() if not k.startswith('extra')}
    for k,v in d['res'].items():
        if 'SAMECOL' in v: r[k]='SAMECOL'
        elif 'TWICE' in v: r[k]+=' twice'
    return r
RANK=lambda c:{'IMP':0,'LOS':2,'WEA':3,'SIL':4,'SAM':5}[c[:3]]
R={v:load(v) for v in('head','prev','old','base')}
A={v:{s:ana(d) for s,d in x.items() if not d['ex']} for v,x in R.items()}
com=set.intersection(*[set(x) for x in A.values()])
print(len(com),'common; exceptions',{v:collections.Counter(d['ex'][:80] for d in x.values() if d['ex']) for v,x in R.items()})
for v in A: print(v,collections.Counter(c.strip() for s in com for c in A[v][s].values()).most_common())
for dmg in (1,2,99):
  S=[s for s in com if (R['head'][s]['dm']==dmg if dmg<99 else R['head'][s]['dm']>2)]
  for o in('prev','old','base'):
    G=collections.defaultdict(list); tot=collections.Counter()
    for s in S:
        x,y=A[o][s],A['head'][s]
        ch=tuple(sorted({(x.get(k,'-').strip(),y.get(k,'-').strip()) for k in y if x.get(k)!=y[k]}))
        if ch:
            G[' & '.join(f'{a} -> {b}' for a,b in ch)].append(s)
        li=sum(c.startswith('IMP') for c in x.values()); lh=sum(c.startswith('IMP') for c in y.values())
        fi=sum('false' in c for c in x.values()); fh=sum('false' in c for c in y.values())
        if lh!=li or fi!=fh: tot[('docs+' if lh>li else 'docs-' if lh<li else 'docs=')+(' false+' if fh>fi else ' false-' if fh<fi else '')]+=1
    print(f'--- damages {dmg} vs {o}: {len(S)} files, {sum(map(len,G.values()))} differ',dict(tot))
    for g,ss in sorted(G.items(),key=lambda q:-len(q[1]))[:14]: print('    ',len(ss),g,sorted(ss)[:show])
