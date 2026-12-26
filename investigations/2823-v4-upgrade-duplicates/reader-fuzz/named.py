import re,sys
sys.argv=['x','/tmp/v1x/r20/prev.txt.diff','/tmp/v1x/r20/head.txt.diff','0']
exec(open('/tmp/v1x/r20/cmp.py').read().split("c[k]")[0].split("import sys")[0])
a=load(sys.argv[1]);b=load(sys.argv[2])
def named(rows,ad,ex,strong):
    R=re.compile(r'(?<![\d:])'+ad+r'(?!\d)'); E=re.compile(r'(page |each: .*(?<!\d))'+ex+r'(?!\d)') if ex!='-' else None
    return any((R.search(x) or (E and E.search(x))) for x in rows if not(strong and ('was read from extend page' in x or 'was read at' in x or 'nothing but' in x)))
n=collections.Counter();sh=0
for p,h in zip(a,b):
    if p[3] or h[3]: continue
    got=collections.Counter(x.split('/')[-1] for x in h[1]); 
    col=collections.Counter((x.split('/')[0],x.split('/')[-1]) for x in h[1])
    if any(v>1 for v in col.values()): n['twice']+=1
    for m in re.finditer(r'(\d+):(c\d_\d)=id(.*?)@(\d+:\d+)e(\d+|-)',p[0]):
        if got[m[2]]: 
            if any(('were not copied' in x) and re.search(r'(?<![\d:])'+m[4]+r'(?!\d)',x) for x in h[2]): n['copied+not copied']+=1
            continue
        for strong in (0,1):
            P,H=named(p[2],m[4],m[5],strong),named(h[2],m[4],m[5],strong)
            n[(strong,P,H)]+=1
            if P and not H and any(True for x in p[1] if 1) and sh<8 and not (m[2] in ' '.join(p[1])):
                sh+=1; print(p[0],'\n LOST',m[0]);print(' H',h[1]);[print('  -',x) for x in p[2] if x not in h[2]];[print('  =' if x in p[2] else '  +',x) for x in h[2]]
print(n)
