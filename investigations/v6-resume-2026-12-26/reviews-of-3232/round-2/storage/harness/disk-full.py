import subprocess,random,os,sys,shutil,time
H6='/home/user/h/v6/bin/Release/net8.0/h6'
name,extra,threads,secs=sys.argv[1],sys.argv[2],int(sys.argv[3]),float(sys.argv[4])
mt='/tmp/mt/'+name;os.makedirs(mt,exist_ok=True);r=random.Random(name);end=time.time()+secs;n=bad=0;errs={}
while time.time()<end:
    kb=r.randint(600,5000);subprocess.check_call(['mount','-t','tmpfs','-o',f'size={kb}k','t',mt])
    try:
        acked={};pend={};f=mt+'/x.db'
        for life in range(2):
            lf=f'/tmp/full-{name}.log'
            try: subprocess.run([H6,'worker',f,extra,str(threads),str(r.randint(0,9999))],stdout=open(lf,'w'),stderr=subprocess.STDOUT,timeout=6)
            except subprocess.TimeoutExpired as e: errs['timeout']=errs.get('timeout',0)+1
            out=open(lf).read().split('\n')
            for l in out:
                p=l.split(' ')
                if p[0]=='B' and len(p)==4: pend.setdefault((p[1],p[2]),[]).append(p[3])
                elif p[0]=='A' and len(p)==4: acked[(p[1],p[2])]=p[3];pend[(p[1],p[2])]=[]
                elif p[0]=='E': errs[l[4:110]]=errs.get(l[4:110],0)+1
                elif p[0]=='X': print(name,'READ',l);bad+=1
        subprocess.check_call(['mount','-o','remount,size=60m',mt])
        for op in ('','rebuild'):
            v=subprocess.run([H6,'verify',f,extra,str(threads)]+([op] if op else []),capture_output=True,text=True,timeout=60).stdout.split('\n')
            st={}
            for l in v:
                p=l.split(' ')
                if p[0]=='S': st[(p[1],p[2])]=p[3]
                elif p[0] in 'EX' and p[0]: print(name,kb,'VERIFY',l[:300]);bad+=1
            if 'OK' in v:
                for k in set(acked)|set(st)|set(pend):
                    ok={acked.get(k,'-1')}|set(pend.get(k,[]))
                    if st.get(k,'-1') not in ok: print(name,kb,'LOST',k,st.get(k),ok);bad+=1;break
        n+=1
        if bad: shutil.copytree(mt,f'/tmp/fullkeep-{name}-{n}')
    finally: subprocess.check_call(['umount',mt])
    if bad>4: break
print('DONE',name,n,'bad',bad);[print('  ',c,e) for e,c in sorted(errs.items(),key=lambda x:-x[1])[:8]]
