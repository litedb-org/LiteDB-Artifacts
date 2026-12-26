import subprocess,os,signal,time,select,shutil,sys
E=dict(os.environ,DOTNET_ROOT='/home/user/dotnet')
class R:
    def __init__(s,conn,name='',pre=[],env={}): s.n=name; s.p=subprocess.Popen(pre+['/home/user/out/ft/ft','repl',conn],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,env=dict(E,**env),bufsize=0); s.buf=b''; s.q=[]
    def send(s,c): s.p.stdin.write((c+'\n').encode()); s.q.append((c,time.time()))
    def recv(s,t=100):
        c,t0=s.q.pop(0); dl=time.time()+t
        while b'\n' not in s.buf:
            if not select.select([s.p.stdout],[],[],max(0,dl-time.time()))[0]: s.q.insert(0,(c,t0)); r=f'<NO ANSWER in {t}s>'; break
            d=os.read(s.p.stdout.fileno(),65536)
            if not d: r=f'<EOF rc={s.p.poll()}>'; break
            s.buf+=d
        else:
            l,s.buf=s.buf.split(b'\n',1); r=l.decode()
        print(f'  {s.n}: {c[:60]:30} -> {r[:420]}',flush=True); return r
    def __call__(s,c,t=100): s.send(c); return s.recv(t)
    def stop(s): s.p.send_signal(signal.SIGSTOP); print('  ',s.n,'PAUSED')
    def cont(s): s.p.send_signal(signal.SIGCONT); print('  ',s.n,'RESUMED')
    def kill(s): s.p.kill(); s.p.wait(); print('  ',s.n,'KILLED')
def fresh(n):
    d='/home/user/runs/sc-'+n; shutil.rmtree(d,ignore_errors=True); os.makedirs(d); return d
MODES={'one-file':'','lease-file':';shared one file=false'}
