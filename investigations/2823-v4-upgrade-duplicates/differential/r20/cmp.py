import sys,json,collections,re
D='/tmp/v4x/r20/'
def load(f): return {d['seed']:d for d in map(json.loads,open(f))}
n=sys.argv[1]; oth=sys.argv[2]; show=int(sys.argv[3]); only=sys.argv[4] if len(sys.argv)>4 else ''
H=load(f'{D}{n}-head.txt'); O=load(f'{D}{n}-{oth}.txt')
def cat(v):
    w=v.strip(); w=('OK'+w) if w.startswith('+REP') else w; return re.sub(r'EXTRA .*','EXTRA',w)
def norm(m):
    m=re.sub(r'\d+:\d+','A',m); m=re.sub(r'\(_id [^)]*\)','(ID)',m); return re.sub(r'\d+','N',m)[:110]
G=collections.defaultdict(list); nd=0; common=0
for s,h in H.items():
    o=O.get(s)
    if not o: continue
    common+=1; key=[]
    if (h['ex'] or '')!=(o['ex'] or ''): G['EX %s -> %s'%(o['ex'],h['ex'])].append(s); nd+=1; continue
    ch=collections.Counter()
    for k in set(h['res'])|set(o['res']):
        x,y=cat(o['res'].get(k,'-')),cat(h['res'].get(k,'-'))
        if x!=y: ch[f'{x}->{y}']+=1
    new=collections.Counter(h['rows'])-collections.Counter(o['rows']); gone=collections.Counter(o['rows'])-collections.Counter(h['rows'])
    g=' '.join(sorted(ch))+' | NEW '+' ; '.join(sorted({norm(m)[:90] for m in new}))+' | GONE '+' ; '.join(sorted({norm(m)[:90] for m in gone}))
    if ch or new or gone or h['idx']!=o['idx']:
        if not ch and not new and not gone: g='IDX/ORDER'
        nd+=1; G[g].append(s)
print(common,'common',nd,'differ')
for g,ss in sorted(G.items(),key=lambda x:-len(x[1])):
    if only and not re.search(only,g): continue
    print(len(ss),g,ss[:show])
