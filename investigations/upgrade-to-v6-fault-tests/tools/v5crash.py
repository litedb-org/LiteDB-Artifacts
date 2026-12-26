import subprocess,os,shutil,sys,re
from concurrent.futures import ThreadPoolExecutor
from collections import Counter
T='/tmp/litedb-upgrade/tools';ver,pw,mode,num=sys.argv[1:5];num=int(num);W=['dotnet',f'/tmp/litedb-upgrade/w5bin/{ver}/w5c.dll'];C=['dotnet',T+'/chk/bin/Release/net8.0/chk.dll']
src=f"/tmp/litedb-upgrade/db5/v5-{ver}-clean{'' if pw=='-' else 'pw'}.db";R=f'/tmp/litedb-upgrade/k/{ver}{pw}{mode}';shutil.rmtree(R,ignore_errors=True);os.makedirs(R)
def run(d,k,m,log=None):
    e=dict(os.environ,LD_PRELOAD=T+'/shim.so',SH_DIR=d+'/',SH_MODE=m,SH_AT=str(k))
    if log:e['SH_LOG']=log
    return subprocess.run(W+['tx',d+'/x.db',pw],env=e,capture_output=True,text=True)
os.makedirs(R+'/c');shutil.copy(src,R+'/c/x.db');run(R+'/c',-1,'count',R+'/log');N=sum(1 for _ in open(R+'/log'))
def one(k):
    d=f'{R}/{k:04}';os.makedirs(d);shutil.copy(src,d+'/x.db');run(d,k,mode)
    g=f'{R}/o{k:04}';shutil.copytree(d,g);o=subprocess.run(W+['dump',g+'/x.db',pw,g+'/exp'],capture_output=True,text=True).stdout.strip()[:120]
    return k,o
with ThreadPoolExecutor(4) as p:rs=list(p.map(one,range(1,N+1,max(1,N//num))))
ex='' if pw=='-' else 'password='+pw
open(R+'/b','w').writelines(f"{R}/{k:04}/x.db\t{R+f'/o{k:04}/exp' if o=='dumped' else src+'.exp'}\t{ex or 'timeout=9'}\n" for k,o in rs)
out={int(l.split('\t')[0]):l.split('\t')[2] for l in subprocess.run(C+['batch',R+'/b'],capture_output=True,text=True).stdout.splitlines()}
c=Counter();e={}
for k,o in rs:
    q=(o,re.sub(r'/tmp\S*|\d{3,}','*',out.get(k,'none'))[:230]);c[q]+=1;e.setdefault(q,k)
print('==',ver,pw,mode,'ops',N,'tested',len(rs));[print(f'{c[q]:4} #{e[q]}',q) for q in c]
