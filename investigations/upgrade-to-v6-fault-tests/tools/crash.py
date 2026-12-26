# crash/full/eio/torn matrix: crash.py <src.db> <mode> <extra> [step]
import subprocess,os,shutil,sys,hashlib
from concurrent.futures import ThreadPoolExecutor
from collections import Counter
T='/tmp/litedb-upgrade/tools';C=['dotnet',T+'/chk/bin/Release/net8.0/chk.dll']
src,mode,extra=sys.argv[1:4];maxp=int(sys.argv[4]) if len(sys.argv)>4 else 10**9
name=os.path.basename(src)[:-3];R=f'/tmp/litedb-upgrade/m/{name}-{mode}';shutil.rmtree(R,ignore_errors=True);os.makedirs(R)
def prep(d):
    os.makedirs(d);shutil.copy(src,d+'/x.db')
    if os.path.exists(src[:-3]+'-log.db'):shutil.copy(src[:-3]+'-log.db',d+'/x-log.db')
def go(d,m,k,log=None):
    e=dict(os.environ,LD_PRELOAD=T+'/shim.so',SH_DIR=d+'/',SH_MODE=m,SH_AT=str(k))
    if log:e['SH_LOG']=log
    return subprocess.run(C+['open',d+'/x.db',extra],env=e,capture_output=True,text=True,timeout=120)
prep(R+'/c');r=go(R+'/c','count',-1,R+'/log');N=sum(1 for _ in open(R+'/log'));ops=[l.split('\t') for l in open(R+'/log')]
pts=list(range(1,N+1))
if N>maxp:
    # keep every non-write op with its neighbours, sample the rest
    keep={i+j for i,o in enumerate(ops,1) for j in(-1,0,1) if o[0]!='W'};st=max(1,N//maxp);pts=[p for p in pts if p in keep or p%st==0]
h=lambda f:hashlib.sha256(open(f,'rb').read()).hexdigest() if os.path.exists(f) else '-'
def one(k):
    d=f'{R}/{k:05}';prep(d);a=(h(d+'/x.db'),h(d+'/x-log.db'))
    try:o=go(d,mode,k)
    except subprocess.TimeoutExpired:return k,99,'HANG',False
    return k,o.returncode,(o.stdout+o.stderr[-300:]).strip()[:200],a==(h(d+'/x.db'),h(d+'/x-log.db'))
with ThreadPoolExecutor(4) as p:rs=list(p.map(one,pts))
open(R+'/b','w').writelines(f'{R}/{k:05}/x.db\t{src}.exp\t{extra}\n' for k,*_ in rs)
o=subprocess.run(C+['batch',R+'/b'],capture_output=True,text=True)
out={int(l.split('\t')[0]):l.split('\t')[1:] for l in o.stdout.splitlines()}
c=Counter();ex={}
import re
for k,rc,msg,same in rs:
    f,v=out.get(k,('?','NO RESULT '+o.stderr[-200:]))
    key=(rc,re.sub(r"'/tmp[^']*'|\d{3,}",'*',msg)[:110],'source same' if same else 'source touched',f,re.sub(r"'/tmp[^']*'",'*',v)[:130]);c[key]+=1;ex.setdefault(key,(k,ops[k-1][0],os.path.basename(ops[k-1][1])))
print(f'== {name} {mode} ops={N} tested={len(pts)}',Counter(x[0] for x in ops))
for k in sorted(c,key=lambda k:ex[k]):print(f'{c[k]:5} from #{ex[k]} {k}')
