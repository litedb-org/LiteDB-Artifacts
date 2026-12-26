import subprocess,random,sys,os,signal,time,shutil,tempfile
H6='/home/user/h/v6/bin/Release/net8.0/h6';H5='/home/user/h/v5/bin/Release/net8.0/h5'
name,extra,threads,seed,secs,legacy=sys.argv[1],sys.argv[2],int(sys.argv[3]),int(sys.argv[4]),float(sys.argv[5]),sys.argv[6]=='1'
r=random.Random(seed);base=tempfile.mkdtemp(prefix='cr-'+name);end=time.time()+secs;n=0;bad=0;ack={H5:0,H6:0};first={};refused5=0
def run(exe,f,s,t):
    p=subprocess.Popen([exe,'worker',f,extra if exe==H6 else extra5,str(threads),str(s)],stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
    time.sleep(t);p.send_signal(signal.SIGKILL);return p.communicate()[0].decode(errors='replace').split('\n')
extra5=';'.join(x for x in extra.split(';') if x.lower().startswith('password'))
def verify(f,extraop=''):
    return subprocess.run([H6,'verify',f,extra,str(threads)]+([extraop] if extraop else []),capture_output=True,text=True,timeout=60).stdout.split('\n')
while time.time()<end:
    d=f'{base}/{n}';os.mkdir(d);f=d+'/x.db';acked={};pend={}
    hist=[]
    for life in range(r.randint(2,6)):
        exe=H6
        if legacy and (life==0 or r.random()<.5): exe=H5
        t=r.uniform(.12,.9) if not legacy else (r.uniform(.4,.9) if exe==H5 else r.uniform(.25,.6))
        out=run(exe,f,r.randint(0,9999),t);hist.append((exe[-2:],round(t,2)))
        for l in out:
            p=l.split(' ')
            if p[0]=='B' and len(p)==4 and l: pend.setdefault((p[1],p[2]),[]).append(p[3])
            elif p[0]=='A' and len(p)==4: ack[exe]+=1;acked[(p[1],p[2])]=p[3];pend[(p[1],p[2])]=[]
            elif p[0] in('E','X'):
                if exe==H5 and p[0]=='E': refused5+=1;first[l[:90]]=first.get(l[:90],0)+1
                else: print(name,n,hist,'WORKER',l[:300]);bad+=1
        shutil.rmtree(d+'.b',ignore_errors=True);shutil.copytree(d,d+'.b')
        if r.random()<.6 or life>=0 and not legacy:
            # verify on a copy so that the live pair keeps its crash state
            shutil.rmtree(d+'.v',ignore_errors=True);shutil.copytree(d,d+'.v')
            if os.path.exists(d+'.v/x.db'):
                v=verify(d+'.v/x.db','rebuild' if r.random()<.3 else '');st={}
                for l in v:
                    p=l.split(' ')
                    if p[0]=='S': st[(p[1],p[2])]=p[3]
                    elif p[0] in('E','X'): print(name,n,hist,'VERIFY',l[:400]);bad+=1
                if 'OK' in v:
                    for k in set(acked)|set(st)|set(pend):
                        got=st.get(k,'-1');ok={acked.get(k,'-1')}|set(pend.get(k,[]))
                        if got not in ok: print(name,n,hist,'LOST',k,got,ok);bad+=1;break
                if bad and not os.path.exists(base+'/keep%d'%n): shutil.copytree(d+'.b',base+'/keep%d'%n)
        if bad>8: break
    n+=1
    for s in('','.b','.v'): shutil.rmtree(d+s,ignore_errors=True)
    if bad>8: break
print('DONE',name,'cases',n,'bad',bad,'h5 refusals',refused5,base)
print(ack.values(),first)
