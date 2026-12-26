import sys,os,collections
def load(p):
    D=collections.Counter();E=collections.Counter();n=0;fail=None
    for l in open(p,encoding='utf-8',errors='replace'):
        x=l.rstrip('\n').split('\t')
        if x[0]=='D':D[(x[1],x[2])]+=1
        elif x[0]=='E' and len(x)>3 and x[2]=='1':E[(x[1],x[3])]+=1
        elif x[0]=='FAIL':fail=x[1:3]
        if x[0]=='E':n+=1
    return D,E,n,fail
for t in sys.argv[3:]:
    st=collections.Counter();ex=collections.defaultdict(list);A=f'{sys.argv[1]}{t}{sys.argv[2]}';B=f'/tmp/m/s_{t}'
    for f in sorted(os.listdir(B)):
        if not f.endswith('.txt') or not os.path.exists(f'{A}/{f}'):continue
        a,b=load(f'{A}/{f}'),load(f'{B}/{f}');st['files']+=1
        if bool(a[3])!=bool(b[3]):st['fail differs']+=1;ex['fail'].append((f,a[3],b[3]));continue
        less=(a[0]+a[1])-(b[0]+b[1]);more=(b[0]+b[1])-(a[0]+a[1])
        if less:st['less']+=1;st['lessdocs']+=sum(less.values());ex['less'].append((f,sum(less.values()),sum(more.values())))
        if more:st['more']+=1;st['moredocs']+=sum(more.values())
        if not less and not more and a[0]!=b[0]:st['moved']+=1;ex['moved'].append(f)
        st['rowsold']+=a[2];st['rowsnew']+=b[2]
    print(t,dict(st));[print('  ',k,len(v),v[:12]) for k,v in ex.items()]
