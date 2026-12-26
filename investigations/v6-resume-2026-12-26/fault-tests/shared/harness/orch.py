import subprocess,os,sys,random,time,signal,shutil,struct,fcntl,re,collections,argparse
ap=argparse.ArgumentParser(); A=ap.add_argument
A('--name',default='c');A('--rounds',type=int,default=5);A('--sec',type=float,default=8);A('--seed',type=int,default=1);A('--procs',type=int,default=4);A('--threads',type=int,default=1)
A('--fault',default='kill');A('--opts',default='');A('--mode',default='own');A('--size',default='400M');A('--keep',type=int,default=1);A('--env',default='');A('--end',default='mix');A('--fs',default='ext4')
o=ap.parse_args(); o.opts=(';'+o.opts.replace('+',' ')) if o.opts else ''
FT='/home/user/out/ft/ft';FZ=['/home/user/dotnet/dotnet','/home/user/out/fuzz/LiteDB.Fuzz.dll']
E=dict(os.environ,DOTNET_ROOT='/home/user/dotnet',DOTNET_TieredCompilation='1',DOTNET_gcServer='0')
B='/home/user/runs/'+o.name; os.makedirs(B,exist_ok=True)
sums=collections.Counter()
def KP(p):
    try: os.killpg(p.pid,9)
    except ProcessLookupError: pass
def sh(*c,**k): return subprocess.run(c,capture_output=True,text=True,**k)
for r in range(o.rounds):
    seed=o.seed*1000+r; R=random.Random(seed); D=f'{B}/r{seed}'; shutil.rmtree(D,ignore_errors=True); os.makedirs(D+'/led')
    mnt=D+'/m'; os.makedirs(mnt); img=f'/dev/shm/{o.name}-{seed}.img'
    if o.fs=='ext4':
        sh('truncate','-s',o.size,img); sh('mkfs.ext4','-q',img); x=sh('mount','-o','loop',img,mnt); assert x.returncode==0,x.stderr
    elif o.fs=='tmpfs': sh('mount','-t','tmpfs','-o','size='+o.size,'x',mnt)
    db=mnt+'/t.db'; conn=f'Filename={db};Connection=Shared{o.opts}'
    shm=f'/dev/shm/ft-{o.name}-{seed}'; open(shm,'wb').write(b'\0'*8192)
    if 'init' not in o.mode:
      i=sh(FT,'init',conn,env=E,timeout=60); assert i.returncode==0,i.stdout+i.stderr
    ps={}; injs={}; inc=0; t0=time.time(); events=[]; bad=[]; hung=[]
    def spawn(slot):
        global inc
        inc+=1; left=int((t0+o.sec-time.time())*1000); 
        if left<200: return
        modes=o.mode.split('|'); m=modes[slot%len(modes)]; c=conn+(';ReadOnly=true' if 'readonly' in m else '')
        if 'linger0' in m: c+=';shared linger=0'
        e=dict(E)
        if o.env=='tmp': d=f'/tmp/fthome/{slot}'; os.makedirs(d,mode=0o700,exist_ok=True); e.update(TMPDIR=d,HOME=d,XDG_RUNTIME_DIR=d)
        led=f'{D}/led/{slot}-{inc}.led'
        pre=[]
        if 'inj' in o.fault and slot<2:
            sc=R.choice(['pwrite64','pwrite64','fsync,fdatasync','ftruncate','unlink,unlinkat,rename','fallocate','openat','fcntl','flock','pread64']); w=int(2**R.uniform(0,8 if sc in('pwrite64','pread64','fcntl') else 5.5)); 
            act=R.choice(['signal=KILL']*3+['error=EIO','error=ENOSPC','error=EIO']) if 'injkill' not in o.fault else 'signal=KILL'
            if 'injerr' in o.fault: act=R.choice(['error=EIO','error=ENOSPC'])
            wh=(f'{int(2**R.uniform(0,5))}'+R.choice(['','+','+'+str(R.randint(2,40)),'+'+str(R.randint(2,40))])) if 'KILL' not in act else str(w)
            if sc in('openat','fcntl','flock') and 'error' in act: act='signal=KILL'
            pre=['strace','-f','--seccomp-bpf','-o',led+'.st']+sum([['-P',mnt+'/'+x] for x in ('t.db','t-log.db','t.db-shm','t.db-lock','t-tmp.db')],[])+['-e',f'trace={sc}','-e',f'inject={sc}:{act}:when={wh}']
            injs[led]=f'{sc}:{act}:{wh}'
        ps[slot]=(subprocess.Popen(pre+[FT,'worker',c,led,shm,str(slot),str((seed%100000)*1000+inc),str(o.threads),str(left),m],env=e,stdout=open(led+'.out','w'),stderr=subprocess.STDOUT,start_new_session=True),led)
    for s in range(o.procs): spawn(s)
    down=t0+R.uniform(0.3 if o.sec<4 else 1,o.sec) if o.fault=='power' else None
    while time.time()<t0+o.sec:
        time.sleep(R.uniform(0.03,0.6 if o.sec>4 else .25) if o.fault!='none' else .3)
        if down and time.time()>down:
            fd=os.open(mnt,os.O_RDONLY); fcntl.ioctl(fd,0x8004587d,struct.pack('I',2)); os.close(fd); events.append(('down',time.time()-t0)); time.sleep(.4); break
        for s in range(o.procs):
            if s not in ps: spawn(s)
            if s not in ps: continue
            p,l=ps[s]
            if p.poll() is not None and time.time()<t0+o.sec-0.5:
                if p.returncode not in(0,-9,137): bad.append(f'{l} exit {p.returncode}')
                spawn(s)
        if 'full' in o.fault:
            rel=time.time()-t0
            if rel<o.sec*0.6 and not os.path.exists(mnt+'/ballast'):
                b=os.open(mnt+'/ballast',os.O_CREAT|os.O_WRONLY); n=0
                try:
                    while True: os.write(b,b'x'*(65536 if n<0 else 4096)); n+=1
                except OSError: pass
                os.close(b); events.append(('full',rel)); time.sleep(R.uniform(.3,2))
                if 'kill' in o.fault and R.random()<.5:
                    s=R.randrange(o.procs); KP(ps[s][0]); ps[s][0].wait(); spawn(s); time.sleep(.7)
                os.remove(mnt+'/ballast'); tf=time.time(); time.sleep(R.uniform(.5,1.2))
                prog={s:(p,l,open(l,'rb').read().count(b'\nA\t')) for s,(p,l) in ps.items() if p.poll() is None and os.path.exists(l)}
            continue
        if 'kill' in o.fault or 'stop' in o.fault:
            s=R.randrange(o.procs); p,l=ps[s]
            if p.poll() is None:
                if 'stop' in o.fault and R.random()<.5:
                    d=R.uniform(.05,1.2); p.send_signal(signal.SIGSTOP); time.sleep(d); 
                    if R.random()<.3: KP(p); p.wait(); events.append((s,'stopkill'))
                    p.send_signal(signal.SIGCONT) if p.returncode is None else None
                elif 'kill' in o.fault:
                    if R.random()<.15:
                        for q,_ in ps.values(): KP(q)
                        events.append(('all','kill'))
                    else: KP(p); events.append((s,'kill'))
                    p.wait(); 
                    if R.random()<.7: spawn(s)
    if 'full' in o.fault:
        for s,(p,l,c) in prog.items():
            if ps[s][1]==l and open(l,'rb').read().count(b'\nA\t')<=c: bad.append(f'NOPROGRESS after space freed {l}')
    end=o.end if o.end!='mix' else R.choice(['kill','wait'])
    if down or end=='kill':
        for p,_ in ps.values(): KP(p)
        for p,_ in ps.values(): p.wait()
    else:
        dl=time.time()+100
        for s,(p,l) in ps.items():
            try: p.wait(max(1,dl-time.time())); 
            except subprocess.TimeoutExpired:
                hung.append(f'HANG {l} pid {p.pid}'); g=sh('/home/user/tools/dotnet-stack','report','-p',str(p.pid),env=E,timeout=60); open(l+'.stack','w').write(g.stdout+g.stderr); KP(p); p.wait()
            if p.returncode not in(0,-9,137): bad.append(f'{l} exit {p.returncode}')
    if down:
        x=sh('umount',mnt); assert x.returncode==0,x.stderr; x=sh('mount','-o','loop',img,mnt); assert x.returncode==0,x.stderr
    sh('bash','-c',f'mkdir {D}/img; cp -a {mnt}/. {D}/img/')
    def ver(c,tag):
        try: v=sh(FT,'verify',c,D+'/led',env=E,timeout=150)
        except subprocess.TimeoutExpired: bad.append(tag+' verify TIMEOUT'); return
        if v.returncode: bad.append(tag+' '+v.stdout[:1500]+v.stderr[:500])
        return v.stdout.strip().replace('\n',' ')
    out=ver(conn,'inplace') or ''
    for z in re.findall(r'FAILED-BUT-PRESENT.*?(?=FAILED|closed|$)',out): sums['FBP '+z.split('x ',1)[-1]]+=int(re.search(r'(\d+)x',z)[1])
    ver(f'Filename={db};Connection=Shared{o.opts}','again')
    sh('bash','-c',f'mkdir {D}/dir; cp {D}/img/t.db {D}/dir/; cp {D}/img/t-log.db {D}/dir/')
    ver(f'Filename={D}/dir/t.db','direct')
    f=sh(*FZ,'--child','verify-checkpointed','--database',f'{D}/dir/t.db','--artifact-dir',D+'/fz',env=E)
    if f.returncode: bad.append('RAW '+(f.stdout+f.stderr)[:600])
    errs=collections.Counter()
    for l in os.listdir(D+'/led'):
        for line in open(D+'/led/'+l,errors='replace'):
            q=line.rstrip('\n').split('\t')
            if q[0]=='BAD': bad.append(l+' '+' '.join(q[1:])[:400])
            elif q[0]=='SLOW': errs['SLOW '+q[1]+' >'+str(int(q[2])//5000*5)+'s']+=1
            elif q[0]=='ERR': errs[q[2]+' '+q[4]+' '+q[5]+' '+re.sub(r'\d+','#',q[6])[:170]+' | '+re.sub(r'\d+','#',q[7])[:100]]+=1
            elif l.endswith('.out') and line.strip(): errs['OUT '+line.strip()[:200]]+=1
    sums.update(errs); sh('umount',mnt); os.remove(shm)
    print(f'{o.name} r{seed} end={end} inc={inc} ev={len(events)} {out} {"FAIL" if bad or hung else "pass"}',flush=True)
    if bad or hung: print('    inj',{os.path.basename(k):v for k,v in injs.items()})
    for b in hung+bad[:12]: print('   ',b[:1800])
    if not(bad or hung) : shutil.rmtree(D)
    else:
        try: os.remove(img)
        except: pass
print('--- errors',o.name)
for k,c in sums.most_common(40): print(c,k)
