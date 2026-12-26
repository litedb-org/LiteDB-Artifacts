import json,sys,collections
def load(f):
    return {d['seed']:d for d in map(json.loads,open(f))}
if __name__=='__main__':
    for f in sys.argv[1:]:
        c=collections.Counter(); ex=collections.Counter(); slow=[]
        for d in load(f).values():
            if d['ex']: ex[d['ex'][:110]]+=1
            else:
                for v in d['res'].values(): c[v.split(' c')[0] if v.startswith('EXTRA') else v]+=1
            if d['ms']>1500: slow.append((d['seed'],d['ms']))
        print(f,len(load(f)),dict(c.most_common()),'\n  EX',ex.most_common(8),'\n  slow',slow[:20])
