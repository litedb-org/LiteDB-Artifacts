import subprocess,os,shutil,tempfile,re
from concurrent.futures import ThreadPoolExecutor
from collections import Counter
T='/tmp/litedb-upgrade/tools';B=tempfile.mkdtemp(prefix='q3233',dir='/tmp/litedb-upgrade')
for s,pw in(('s4','-'),('s4pw','abc')):
    ex='upgrade=true'+(';password=abc' if pw=='abc' else '')
    def one(k):
        d=f'{B}/{s}{k:04}';os.makedirs(d);shutil.copy(f'/tmp/litedb-upgrade/db/{s}.db',d+'/x.db')
        subprocess.run(['dotnet',T+'/w4c/bin/Release/net8.0/w4c.dll','tx',d+'/x.db',pw],env=dict(os.environ,LD_PRELOAD=T+'/shim.so',SH_DIR=d+'/',SH_MODE='crash',SH_AT=str(k)),capture_output=True)
        return d,open(d+'/x.db','rb').read()[4095]
    ks=[k for k in range(1,84) if os.path.exists(f'/tmp/litedb-upgrade/c/j{s}/v4-{k:04}.db.exp')]
    with ThreadPoolExecutor(4) as p:r=dict(zip(ks,p.map(one,ks)))
    b=f'{B}/{s}.b';open(b,'w').writelines(f'{r[k][0]}/x.db\t/tmp/litedb-upgrade/c/j{s}/v4-{k:04}.db.exp\t{ex}\n' for k in ks)
    o=subprocess.run(['dotnet',T+'/qchk/bin/Release/net8.0/qchk.dll','batch',b],capture_output=True,text=True).stdout.splitlines()
    print('3233 journal',s,Counter((r[k][1],l.split('\t')[2][:3]) for k,l in zip(ks,o)))
