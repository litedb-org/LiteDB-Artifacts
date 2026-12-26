import subprocess,os,shutil,sys,random
from collections import Counter
T='/tmp/litedb-upgrade/tools';C=['dotnet',T+'/chk/bin/Release/net8.0/chk.dll']
src,extra,num=sys.argv[1:4];num=int(num);n=os.path.basename(src)[:-3];R=f'/tmp/litedb-upgrade/p/{n}';shutil.rmtree(R,ignore_errors=True);os.makedirs(R+'/t')
d=R+'/t';shutil.copy(src,d+'/x.db');l=src[:-3]+'-log.db';init={'x.db':open(src,'rb').read()}
if os.path.exists(l):shutil.copy(l,d+'/x-log.db');init['x-log.db']=open(l,'rb').read()
subprocess.run(C+['open',d+'/x.db',extra],env=dict(os.environ,LD_PRELOAD=T+'/shim2.so',SH_DIR=d+'/',SH_MODE='trace',SH_LOG=R+'/log'),check=True,stdout=subprocess.DEVNULL)
D=open(R+'/log.data','rb').read();ops=[]
pos=0
for s in open(R+'/log'):
    o,p,q,off,ln,do=s.rstrip('\n').split('\t');off,ln,do=int(off),int(ln),int(do);ops.append((o,p[len(d)+1:],q[len(d)+1:],off,ln,D[do:do+ln] if o=='W' else b''))
print(n,Counter(o[0]+(' DIR' if o[0]=='S' and not o[1] else '') for o in ops))
def state(k,mode,rnd):
    # inode model
    ino={};names={};durable=set();cnt=0
    for f in init:ino[cnt]=[];names[f]=cnt;cnt+=1
    base={i:init[f] for f,i in names.items()};meta=[];dirsync=0;cur=dict(names)
    writes={i:[] for i in base}
    for idx,(o,p,q,off,ln,b) in enumerate(ops[:k]):
        if o in 'WTASC' and p and p not in cur and o!='C':
            cur[p]=cnt;base[cnt]=b'';writes[cnt]=[];meta.append((idx,'C',p,cnt));cnt+=1
        if o=='C':
            if p not in cur:cur[p]=cnt;base[cnt]=b'';writes[cnt]=[];meta.append((idx,'C',p,cnt));cnt+=1
            else:writes[cur[p]].append([False,'T',0,0,b''])
        elif o in 'WTA':writes[cur[p]].append([False,o,off,ln,b])
        elif o=='S':
            if p=='':dirsync=len(meta)
            else:
                for w in writes[cur[p]]:w[0]=True
                # ext4: fsync of a new file also commits its creation (journal commit, so all earlier metadata)
                dirsync=len(meta)
        elif o=='R':meta.append((idx,'R',p,q));cur[q]=cur.pop(p)
        elif o=='L':meta.append((idx,'L',p,q));cur[q]=cur[p]
        elif o=='U':meta.append((idx,'U',p,0));cur.pop(p,None)
    m=len(meta) if mode==0 else dirsync if mode==1 else rnd.randint(dirsync,len(meta))
    nm=dict(names)
    for _,o,a,b in meta[:m]:
        if o=='C':nm[a]=b
        elif o=='R':nm[b]=nm.pop(a)
        elif o=='L':nm[b]=nm[a]
        else:nm.pop(a,None)
    out={}
    for f,i in nm.items():
        x=bytearray(base[i])
        for dur,o,off,ln,b in writes[i]:
            if not dur and (mode in(0,1) or rnd.random()<.5):continue
            if o=='W':
                if len(x)<off:x.extend(bytes(off-len(x)))
                if not dur and rnd.random()<.2:b=b[:len(b)//512//2*512]
                x[off:off+len(b)]=b
            elif o=='A':
                if len(x)<off+ln:x.extend(bytes(off+ln-len(x)))
            else:
                if off<len(x):del x[off:]
                else:x.extend(bytes(off-len(x)))
        out[f]=bytes(x)
    return out
rnd=random.Random(5);cases=[];K=len(ops)
allp=[(k,m) for k in range(1,K+1) for m in(0,1,2,3)]
if len(allp)>num:
    tail=[x for x in allp if x[0]>K-14];allp=sorted(set(tail+rnd.sample(allp,num)))
seen={}
for k,m in allp:
    s=state(k,m,rnd);key=hash(tuple(sorted(s.items())))
    if key in seen:continue
    seen[key]=1;e=f'{R}/{k:05}_{m}';os.makedirs(e)
    for f,b in s.items():open(e+'/'+f,'wb').write(b)
    cases.append(e)
open(R+'/b','w').writelines(f'{e}/x.db\t{src}.exp\t{extra}\n' for e in cases)
c=Counter();ex={}
import re
for l in subprocess.run(C+['batch',R+'/b'],capture_output=True,text=True).stdout.splitlines():
    a,f,v=l.split('\t',2);k=(f,re.sub(r"'/tmp[^']*'",'*',v)[:170]);c[k]+=1;ex.setdefault(k,a)
print(len(cases),'distinct states');[print(f'{c[k]:4} {ex[k]}',k) for k in c]
