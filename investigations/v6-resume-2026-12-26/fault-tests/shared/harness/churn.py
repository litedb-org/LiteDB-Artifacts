# one survivor stays attached with an open connection; many short-lived processes are SIGKILLed at random points
import subprocess,os,sys,random,time,signal
name,opts,N=sys.argv[1],sys.argv[2].replace('+',' '),int(sys.argv[3]); R=random.Random(name)
FT='/home/user/out/ft/ft'; E=dict(os.environ,DOTNET_ROOT='/home/user/dotnet'); D='/home/user/runs/churn-'+name; subprocess.run(['rm','-rf',D]); os.makedirs(D+'/led')
c=f'Filename={D}/t.db;Connection=Shared;{opts}'.rstrip(';'); shm='/dev/shm/ft-churn-'+name; open(shm,'wb').write(b'\0'*8192)
subprocess.run([FT,'init',c],env=E,check=True)
def sp(i,ms,mode): 
    led=f'{D}/led/{i}.led'; return subprocess.Popen([FT,'worker',c,led,shm,str(i%16),str(1000+i),'1',str(ms),mode],env=E,stdout=open(led+'.out','w'),stderr=subprocess.STDOUT)
sv=[sp(0,10**8,'shared,quiet'),sp(1,10**8,'own,quiet')]; live=[]; i=2; t0=time.time()
while i<N:
    while len(live)<12: live.append(sp(i,10**8,'shared,nobig')); i+=1
    time.sleep(R.uniform(.02,.25)); k=live.pop(R.randrange(len(live)//2+1)); k.kill(); k.wait()
print(name,'spawned',i,'in',round(time.time()-t0),'s; survivors',[p.poll() for p in sv],'-shm',os.path.exists(c.split('=')[1].split(';')[0]+'-shm'))
for p in live+sv: p.kill(); p.wait()
print(subprocess.run([FT,'verify',c,D+'/led'],env=E,capture_output=True,text=True).stdout[:1500])
os.system(f"cat {D}/led/*.led | grep -aE '^(BAD|SLOW)' | cut -c1-300 | head -20; cat {D}/led/*.led | grep -a ^ERR | cut -f3,5-7 | sed 's/[0-9]\\+/#/g' | cut -c1-250 | sort | uniq -c | sort -rn | head; cat {D}/led/*.out | cut -c1-300 | head -5")
os.remove(shm)
