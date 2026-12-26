import random,sys
P=1
def run(seed):
    r=random.Random(seed)
    N=40
    cache={};dur={};dirty=set();err=False;ver=0;tr=[]
    S=-1;U=set();G=-1;GS=None;began=stood=False;last=-1;length=0
    fail=False;running=0
    appended=[];durable=0;wS=0;wA=0;syncFailed=False   # tickets: list of (pos of confirm, {slot:ver})
    g=None  # group phase
    stopped=False
    def write(p):
        nonlocal ver
        ver+=1;cache[p]=ver;dirty.add(p)
        lim=S if GS is None else max(S,G)
        if p<=lim:U.add(p)
    def lose():
        nonlocal err
        k={p for p in dirty if r.random()<.7}
        if k: dirty.difference_update(k);err=True;tr.append(('lost',sorted(k)))
    def fsync():  # returns ok; consumes err
        nonlocal err
        if r.random()<.15: lose()
        e=err;err=False
        for p in list(dirty):dur[p]=cache[p]
        dirty.clear()
        return not e
    def confirm():
        nonlocal S,GS
        if stood and GS is not None: S=max(S,G);GS=None
    def rewrite():
        confirm()
        if GS is not None:U.update(GS)
        for p in U:
            if p in cache:dirty.add(p)
        for p in cache:
            if p>S:dirty.add(p)
    def gstep():
        nonlocal g,began,stood,GS,G,U,S,fail,syncFailed,durable,stopped,certain
        if g=='cap':
            if stopped: g='failnosync';return
            began=True;g='run';tr.append('g begins')
        elif g=='run':
            ok=fsync();tr.append(('g sync',ok))
            if not ok: g='failed0'
            else: g='ok0'
        elif g=='failed0': fail=True;syncFailed=True;g='failed'
        elif g=='ok0':
            certain=running==0 and not fail;g='ok1'
        elif g=='ok1': stood=certain;g='ok'
    def glock():
        nonlocal g,stood,GS,S,durable,stopped
        if g=='ok':
            if not certain and fail: stopped=True;tr.append('g refused')
            else:
                stood=True;confirm();durable=gt;tr.append('g ok')
            g=None
        elif g=='failed':
            confirm();rewrite()
            if GS is not None:U.update(GS)
            GS=None;stopped=True;g=None;tr.append('g fail end')
        elif g=='failnosync': g=None
    def inter():
        for _ in range(r.randrange(4)):
            if g in('cap','run','failed0','ok0','ok1'):gstep()
    certain=False;gt=0
    checks=[]
    for step in range(r.randrange(5,60)):
        if stopped and g is None:break
        op=r.random()
        if op<.35 and not stopped:
            own={}
            for _ in range(r.randrange(3)):
                if length and r.random()<.6:
                    free=[p for p in range(length) if not any(p in c[1] for c in appended)]
                    if free:
                        p=r.choice(free);write(p);own[p]=cache[p]
                else: write(length);own[length]=cache[length];length+=1
            write(length);own[length]=cache[length];last=length;length+=1
            appended.append((last,own));tr.append(('commit',own))
        elif op<.5 and g is None and not stopped and len(appended)>durable:
            G=last;began=stood=False
            if GS is not None:U|=GS
            GS=U;U=set();gt=len(appended);g='cap';tr.append('capture')
        elif op<.8: 
            if g in('cap','run','failed0','ok0','ok1'):gstep()
            elif g:glock()
        elif op<.88: lose()
        elif not stopped and not fail:
            running+=1;inter()
            ok=fsync();inter();tr.append(('w sync',ok))
            if ok:
                confirm();alone=not began or GS is None
                if not alone:G=last;GS|=U
                else:
                    S=last
                    if GS is not None:GS.clear()
                U.clear();running-=1
                wS=len(appended)
                if alone:wA=wS
                if r.random()<.5: inter()
            else:
                fail=True;rewrite();inter();running-=1;stopped=True
    while g in('cap','run','failed0','ok0','ok1'):gstep()
    if g:glock()
    n=len(appended)
    saved=durable
    if stopped:
        saved=max(durable,wA, 0 if syncFailed else wS)
    for i in range(saved):
        for p,v in appended[i][1].items():
            if dur.get(p,0)!=v and cache[p]==v: return 'saved lost',tr,p,S,U
    if stopped and fail and not err:
        for p in cache:
            if dur.get(p)!=cache[p] and p not in dirty:return 'hidden',tr,p,S,U
    return None
bad={}
for s in range(int(sys.argv[1])):
    x=run(s)
    if x:
        bad.setdefault(x[0],[]).append((len(x[1]),s,x))
for k,v in bad.items():
    v.sort(key=lambda a:a[:2]);print(k,len(v));print(*v[0][2][1],sep='\n');print(v[0][2][2:])
print('done')
