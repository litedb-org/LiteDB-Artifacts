from sc import *
for m,o in MODES.items():
  print('==',m,'reader-only B, timeout 3 set by A before'); d=fresh('s7'+m);c=f'Filename={d}/t.db;Connection=Shared{o}'
  a=R(c,'A');b=R(c,'B');a('open');a('bulk 0 300 200');a('timeout 3');b('open');b('count');a('begin');a('tins 1000');b('count',70);a('commit');b.p.kill();a.p.kill()
