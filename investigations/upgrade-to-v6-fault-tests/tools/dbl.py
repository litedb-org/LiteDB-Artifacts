import subprocess,os,shutil,sys
from concurrent.futures import ThreadPoolExecutor
from collections import Counter
T='/tmp/litedb-upgrade/tools';C=['dotnet',T+'/chk/bin/Release/net8.0/chk.dll']
src,mode,extra,s1,s2=sys.argv[1:6];s1=int(s1);s2=int(s2)
n=os.path.basename(src)[:-3];M=f'/tmp/litedb-upgrade/m/{n}-{mode}';R=f'/tmp/litedb-upgrade/m/{n}-dbl-{mode}';shutil.rmtree(R,ignore_errors=True);os.makedirs(R)
N=sum(1 for _ in open(M+'/log'))
def copy(a,d):
    os.makedirs(d);shutil.copy(src,d+'/x.db')
    l=src[:-3]+'-log.db'
    if os.path.exists(l):shutil.copy(l,d+'/x-log.db')
def go(d,k,log=None):
    e=dict(os.environ,LD_PRELOAD=T+'/shim.so',SH_DIR=d+'/',SH_MODE=mode,SH_AT=str(k))
    if log:e['SH_LOG']=log
    return subprocess.run(C+['open',d+'/x.db',extra],env=e,capture_output=True).returncode
def one(p):
    a,b=p;d=f'{R}/{a:04}_{b:04}';copy(src,d);r=go(d,a);return p,(r,go(d,b))
P=[(a,b) for a in range(1,N+1,s1) for b in range(1+(a//s1)%s2,40,s2)]
with ThreadPoolExecutor(4) as p:rs=dict(p.map(one,P))
open(R+'/b','w').writelines(f'{R}/{a:04}_{b:04}/x.db\t{src}.exp\t{extra}\n' for a,b in P)
o=subprocess.run(C+['batch',R+'/b'],capture_output=True,text=True).stdout.splitlines()
c=Counter();ex={}
for l in o:
    a,f,v=l.split('\t',2);p=tuple(map(int,a.split('_')));k=(rs[p],f,v[:120]);c[k]+=1;ex.setdefault(k,p)
print('==',n,mode,len(P),'pairs');[print(f'{c[k]:4}',ex[k],k) for k in c]
