import sys,re,collections
sys.argv=[sys.argv[0]]+sys.argv[1:]
import io,contextlib
with contextlib.redirect_stdout(io.StringIO()): exec(open('/tmp/v4x/r20/bad.py').read())
G=collections.defaultdict(list)
for s in com:
    d=R['head'][s]; lg=[l for l in d['log'] if not l.startswith('dup')]
    if len(lg)!=1: continue
    a=A['head'][s]
    bad={c.strip() for c in a.values() if 'false' in c or 'LOST' in c or 'SIL' in c or 'WEAK' in c or 'SAME' in c or 'twice' in c}
    if bad: G[(re.sub(r'\d+','N',re.sub('c\d/|_chunks/','',lg[0])),' & '.join(sorted(bad)))].append(s)
for g,ss in sorted(G.items(),key=lambda q:-len(q[1])): print(len(ss),g,sorted(ss)[:5])
