import collections
def load(f):
    r=[];
    for l in open(f,encoding='utf8'):
        l=l.rstrip('\n')
        if l.startswith('#'): r.append([l,[],[],None])
        elif l.startswith('D\t'): r[-1][1]=[x for x in l[2:].split('\t') if x]
        elif l.startswith('E\t'): r[-1][2].append(l[2:])
        elif l.startswith('T\t'): r[-1][3]=l[2:]
    return r
import sys
a=load(sys.argv[1]);b=load(sys.argv[2]);c=collections.Counter();ex=collections.defaultdict(list)
def add(k,p,h): c[k]+=1; ex[k].append((p,h))
for p,h in zip(a,b):
    assert p[0]==h[0]
    if h[3] and not p[3]: add('new throw',p,h);continue
    if p[3]: add('throw both' if h[3] else 'throw fixed',p,h); continue
    if p[1]!=h[1]:
        P,H=collections.Counter(p[1]),collections.Counter(h[1])
        if P==H: add('order',p,h)
        if P-H: add('fewer',p,h)
        if H-P: add('more',p,h)
        w=lambda C:sum(n for x,n in C.items() if not x.startswith('_ch') and x.split('/')[0]!=x.split('/')[-1].split('_')[0])
        if w(H)>w(P): add('more in wrong collection',p,h)
    elif len(p[2])!=len(h[2]): add('rows only %+d'%(len(h[2])-len(p[2])),p,h)
print(c)
for k in ex:
    if k in('throw both',) or k.startswith('rows only -1') : continue
    for p,h in ex[k][:int(sys.argv[3])]:
        print('=====',k,p[0]); 
        if p[1]!=h[1]: print(' P',p[1]);print(' H',h[1])
        for x in p[2]:
            if x not in h[2]: print('  -',x)
        for x in h[2]:
            if x not in p[2]: print('  +',x)
        if h[3]: print(h[3])
