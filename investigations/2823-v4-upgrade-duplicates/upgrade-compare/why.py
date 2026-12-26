import sys
sys.argv=[0]+sys.argv[1:]
exec(open('/tmp/m/cmp.py').read().split('for t in')[0])
for a in sys.argv[1:]:
    t,f=a.split('/');A,B=f'/tmp/v2z/s_{t}_new/{f}.txt',f'/tmp/m/s_{t}/{f}.txt'
    a_,b=load(A),load(B);less=(a_[0]+a_[1])-(b[0]+b[1]);print('==',a,less)
    ids=[]
    for l in open(A):
        x=l.rstrip().split('\t')
        if x[0] in'RD' and (x[1],x[2]) in less: ids.append(x[3]);print('  old',x)
        if x[0]=='E' and len(x)>3 and (x[1],x[3]) in less: ids.append(x[4]);print('  oldE',l[:300].rstrip())
    for l in open(B):
        if l[0] in 'E' and any(i and i in l for i in ids):print('  new',l[:420].rstrip())
        x=l.rstrip().split('\t')
        if x[0]=='D' and x[3] in ids:print('  newD',l.rstrip())
