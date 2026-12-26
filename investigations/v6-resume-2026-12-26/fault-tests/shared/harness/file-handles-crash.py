from sc import *
from concurrent.futures import ThreadPoolExecutor
def one(i):
  d=fresh(f's11-{i}');c=f'Filename={d}/t.db;Connection=Shared;shared one file=false'
  k=3+i%2
  p=subprocess.Popen(['prlimit','--nofile=200','/home/user/out/ft/ft','repl',c],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True,env=E)
  p.stdin.write(f'open\nbulk 0 2000 200\nget 5\nins 9000 1\nfds {k}\nscan\nfreefds\n');p.stdin.flush();time.sleep(2.5)
  try:
    for x in('scan\nscan\n','close\n','open\nscan\n','gc\nclose\ngc\n'): p.stdin.write(x);p.stdin.flush();time.sleep(.8)
  except BrokenPipeError: pass
  try: o,e=p.communicate(timeout=20)
  except Exception as x: return i,repr(x),'',''
  return i,p.returncode,o.count('TypeInit'),e
with ThreadPoolExecutor(6) as T:
  r=list(T.map(one,range(24)))
for i,rc,n,e in r: print(i,'rc',rc,'typeinit',n,len(e))
for i,rc,n,e in r:
  if rc: print(e[:3500]);break
