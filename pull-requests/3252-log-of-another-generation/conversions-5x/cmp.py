import sys,re,collections
def rd(f):
    d={}
    for x in open(f):
        p=x.rstrip('\n').split('\t')
        if len(p)==5: d['\t'.join(p[:3])]=(p[3],p[4])
    return d
k=sys.argv[1]; n=rd(f'o/{k}_new.txt')
cl=lambda s:re.sub(r'OK [0-9A-F]{8}','OK',s)[:110]
for o in sys.argv[2:]:
    m=rd(f'o/{k}_{o}.txt'); c=collections.Counter(); ex=collections.defaultdict(list)
    same=0
    for a in n:
        if a not in m: c['missing']+=1; continue
        if n[a]==m[a]: same+=1; continue
        t=(a.split('\t')[1],n[a][0]>'0',cl(m[a][1]),cl(n[a][1])); c[t]+=1; ex[t].append(a)
    print('==',o,len(n),len(m),'same',same)
    for t,q in c.most_common(40): print(q,t,ex[t][:4])
