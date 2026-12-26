import sys,re
src=open('/tmp/v4x/r18/cmp.py').read(); pre=src[:src.index('G=coll')]; exec(pre)
for s,h in R['head'].items():
    o=R['old'][s]; b=R['base'][s]
    if h['ex'] or o['ex']: continue
    bad=[(k,o['res'][k],v,(b['res'].get(k) if not b['ex'] else 'EX')) for k,v in h['res'].items() if k in o['res'] and rank(v)<rank(o['res'][k]) and not (rank(o['res'][k])==9 and rank(v)==7)]
    bad=[x for x in bad if x[3]=='EX' or rank(x[3])>rank(x[2])]
    # a swap of kept copy: skip when same number of OK
    if bad: print(s,h['kind'],h['log'],bad[:4])
