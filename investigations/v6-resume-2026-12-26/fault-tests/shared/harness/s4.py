from sc import *
for m,o in MODES.items():
    print('=====',m,'270 processes'); d=fresh('s4-'+m); c=f'Filename={d}/t.db;Connection=Shared{o}'
    env={'DOTNET_TieredCompilation':'1','DOTNET_GCHeapHardLimit':'0x4000000'}
    import io,contextlib
    ps=[R(c,f'P{i}',env=env) for i in range(1)];ps[0]('open');ps[0]('bulk 0 300 200');bad={}
    for i in range(1,264,8):
        new=[R(c,f'P{j}',env=env) for j in range(i,min(i+8,264))]
        for q in new:q.send('open')
        with contextlib.redirect_stdout(io.StringIO()): rs=[(q.n,q.recv(90)) for q in new]
        for n,r in rs:
            if not r.startswith('OK'): bad[n]=r[:300]
        ps+=new
    print(len(ps),'started; failed opens:',len(bad),list(bad.items())[:3])
    t=time.time();ps[5]('ins 1000 1');ps[200]('ins 1001 1');ps[200]('scan');[q.p.kill() for q in ps[1:200]];[q.p.wait() for q in ps[1:200]];ps[230]('ins 1002 1');n=R(c,'new');n('open');n('ins 1003 1');n('count');[q.p.kill() for q in ps+[n]]
