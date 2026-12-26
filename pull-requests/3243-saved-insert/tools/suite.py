# usage: suite.py <worktree> <net8.0|net10.0> <8|10> <jobs> [group ...]; build LiteDB.Tests first (-c Release -f <tfm> -p:TestingEnabled=true).
# Runs the suite in the partitions that scripts/run-ci-tests.ps1 declares, some at a time, each in its own session.
import re,subprocess,sys,os,concurrent.futures as cf
root,tfm,major,jobs=sys.argv[1],sys.argv[2],sys.argv[3],int(sys.argv[4]); only=sys.argv[5:] 
src=open(root+'/scripts/run-ci-tests.ps1').read()
body=src[src.index('$groups = [ordered]@{'):]; body=body[:body.index('\n    }')]
groups=re.findall(r"^\s*'?([\w-]+)'?\s*=\s*'([^']+)'",body,re.M)
if not groups: sys.exit('no groups')
rest=[l for l in src.splitlines() if '$groups' in l]; print(len(groups),'groups',file=sys.stderr)
if only==['list']: print('\n'.join(g for g,_ in groups)); print('\n'.join(rest)); sys.exit()
env=dict(os.environ,DOTNET_NOLOGO='1')
os.makedirs('/tmp/suite-out',exist_ok=True)
def run(g):
    n,f=g; out=f'/tmp/suite-out/{tfm}-{n}.txt'
    with open(out,'w') as o: subprocess.run(['dotnet','test','LiteDB.Tests','-c','Release','-f',tfm,'--no-build','-p:TestingEnabled=true','--settings','tests.runsettings','--filter',f],cwd=root,env=env,stdout=o,stderr=o)
    t=open(out).read(); m=re.findall(r'^(?:Passed|Failed)!.*$|Aborting.*$',t,re.M); fails=re.findall(r'^  Failed (.*)$',t,re.M)
    print(n,'|',' '.join(x.split(' - LiteDB')[0] for x in m) or 'NO RESULT',*['\n    '+x for x in fails],flush=True)
with cf.ThreadPoolExecutor(jobs) as p: list(p.map(run,[g for g in groups if not only or g[0] in only]))
