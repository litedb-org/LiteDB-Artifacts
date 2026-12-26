import subprocess,os,shutil,sys
from concurrent.futures import ThreadPoolExecutor
T='/tmp/litedb-upgrade/tools';W=['dotnet',T+'/w4c/bin/Release/net8.0/w4c.dll'];C=['dotnet',T+'/chk/bin/Release/net8.0/chk.dll']
src,pw=sys.argv[1:3];R=f'/tmp/litedb-upgrade/c/j{src}';shutil.rmtree(R,ignore_errors=True);os.makedirs(R)
N=sum(1 for _ in open(f'/tmp/litedb-upgrade/c/n{src}.log'))
def one(k):
    d=f'{R}/{k:04}';os.makedirs(d);f=d+'/x.db';shutil.copy(f'/tmp/litedb-upgrade/db/{src}.db',f)
    e=dict(os.environ,LD_PRELOAD=T+'/shim.so',SH_DIR=d+'/',SH_MODE='crash',SH_AT=str(k))
    subprocess.run(W+['tx',f,pw],env=e,capture_output=True)
    r=open(f,'rb').read();rec=r[4095]
    # v4's own view
    g=f'{R}/v4-{k:04}.db';shutil.copy(f,g);o=subprocess.run(W+['dump',g,pw,g+'.exp'],capture_output=True,text=True).stdout.strip()
    who='?'
    if os.path.exists(g+'.exp'):
        t=sorted(open(g+'.exp'));who='old' if t==sorted(open(f'/tmp/litedb-upgrade/db/{src}.db.exp')) else 'new' if t==sorted(open(f'/tmp/litedb-upgrade/db/{src}.new.exp')) else 'OTHER'
    return k,rec,who,o
with ThreadPoolExecutor(4) as p: rs=list(p.map(one,range(1,N+1)))
ex='upgrade=true'+('' if pw=='-' else ';password='+pw)
open(R+'/b','w').writelines(f'{R}/{k:04}/x.db\t{R}/v4-{k:04}.db.exp\t{ex}\n' for k,rec,who,o in rs if who!='?')
out={int(l.split('\t')[0]):l.split('\t')[2] for l in subprocess.run(C+['batch',R+'/b'],capture_output=True,text=True).stdout.splitlines()}
from collections import Counter
c=Counter();exm={}
for k,rec,who,o in rs:
    key=(('recovery flag set' if rec else 'flag clear'),'v4 recovers to '+who,out.get(k,o)[:3]);c[key]+=1;exm.setdefault(key,(k,out.get(k,o)[:420]))
print(src,'points',N)
for k in c:print(c[k],k,exm[k])
