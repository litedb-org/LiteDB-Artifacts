import json
R=[{d['seed']:d for d in map(json.loads,open(f'/tmp/v4x/r19/{N}-{v}.txt'))} for N in ['C'] for v in('head','base','old')]
import collections
c=collections.Counter()
for s,h in R[0].items():
    b=R[1].get(s);o=R[2].get(s)
    if h['rows']: c['rows '+h['rows'][0][:90]]+=1
    if h['ex']: c['ex '+h['ex'][:90]]+=1
    if any(v!='OK' for v in h['res'].values()): c['notok '+str([v for v in h['res'].values() if v!='OK'][:3])]+=1; 
    if b and h['idx']!=b['idx']: c['order/idx differs from base']+=1
    if o and (h['idx']!=o['idx'] or h['rows']!=o['rows']or h['res']!=o['res']): c['differs from old']+=1; print(s)
    if h['kind'].endswith('.db'):
        want=','.join(l.split('=',1)[1].strip() for l in open('/tmp/v4x/r19/src/'+h['kind']+'.order') if l.split('=',1)[1].strip())
        got=h['idx'].split('|')[1]
        c['order '+('same' if sorted(want.split(','))==sorted(got.split(',')) and all([x for x in want.split(',') if x.startswith(k)]==[x for x in got.split(',') if x.startswith(k)] for k in('c0/','c1/','c2/','c3/')) else 'DIFF '+h['kind'])]+=1
print(len(R[0]),*c.most_common(),sep='\n')
