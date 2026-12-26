from sc import *
import threading
for m,o in MODES.items():
    print('=====',m); d=fresh('s1-'+m); c=f'Filename={d}/t.db;Connection=Shared{o}'
    a=R(c,'A');b=R(c,'B');x=R(c,'C')
    a('open');a('bulk 0 300 200');a('timeout 3');b('open');b('count');x('open');x('count')
    print('-- A paused inside a transaction'); a('begin');a('tins 1000');a.stop()
    b('get 5');b('scan');b('ins 2000 1');b('get 1000')
    n=R(c,'N');n('open');n('count')if n else 0
    a.cont();a('commit');b('get 1000');b('ins 2000 1');n('open');n('count')
    print('-- A paused with open cursor'); a('cur 110');a.stop()
    b('upd b 200'); b('ins 5000 30 7000');b('ckpt');b('upd c 200');b('ckpt');b('scan'); print('   log',os.path.getsize(d+'/t-log.db'))
    a.cont();a('next 100000');a('scan');b('ckpt');print('   log',os.path.exists(d+'/t-log.db') and os.path.getsize(d+'/t-log.db'))
    print('-- A killed inside tx while B, C wait'); a('begin');a('tins 1001');b.send('ins 9000 1');x.send('ins 9100 1');time.sleep(.6);a.kill();b.recv();x.recv();b('get 1001')
    print('-- B paused while waiting; C holds'); x('begin');x('tins 9200');b.send('ins 9300 1');time.sleep(.3);b.stop();n.send('ins 9400 1');time.sleep(.3);x('commit');n.recv(15);b.cont();b.recv();n.recv(20) if n.q else 0
    print('-- last: pause idle process after write'); b('ins 9500 1');b.stop();x('ins 9501 1');n('open');n('ins 9502 1');b.cont();b('get 9502')
    for q in(b,x,n): q('close')
    z=R(c,'Z');z('open');z('count');z('close');print('  ',os.listdir(d))
