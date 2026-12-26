import json,collections,re,sys
def L(v,n=sys.argv[1]): return {d['seed']:d for d in map(json.loads,open(f'/tmp/v4x/r19/{n}-{v}.txt'))}
o,f=L('old'),L('fix'); seen=collections.Counter()
for s,d in f.items():
    if s not in o or d['res']!=o[s]['res']: continue
    e=list((collections.Counter(d['rows'])-collections.Counter(o[s]['rows'])).elements()); m=list((collections.Counter(o[s]['rows'])-collections.Counter(d['rows'])).elements())
    if e or m:
        k=re.sub(r'\d+','N',(e or ['-'])[0])[:60]+'|'+re.sub(r'\d+','N',(m or ['-'])[0])[:60]; seen[k]+=1
        if seen[k]<=2: print(s,d['kind'],d['log'],'\n   NEW',[x[:260] for x in e[:3]],'\n   GONE',[x[:260] for x in m[:3]])
for k in seen.most_common(): print(k)
