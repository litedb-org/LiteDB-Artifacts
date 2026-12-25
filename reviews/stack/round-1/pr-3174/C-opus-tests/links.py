import re,os,glob,sys
def slugs(p):
    t=open(p,encoding='utf8').read(); out=set(); cnt={}
    infence=False
    for l in t.splitlines():
        if l.lstrip().startswith('```'): infence=not infence
        if infence: continue
        m=re.match(r'#+\s+(.*)',l)
        if m:
            h=re.sub(r'\[([^\]]*)\]\([^)]*\)',r'\1',m.group(1)).strip().rstrip('#').strip()
            h=h.replace('`','').lower()
            s=''.join(c for c in h if c.isalnum() or c in ' -_').replace(' ','-')
            n=cnt.get(s,0);cnt[s]=n+1
            out.add(s if n==0 else f'{s}-{n}')
        for a in re.findall(r'<a (?:id|name)="([^"]+)"',l): out.add(a)
    return out
bad=0
for p in glob.glob('docs/**/*.md',recursive=True)+['README.md','AGENTS.md']:
    t=open(p,encoding='utf8').read()
    for m in re.finditer(r'\]\(([^)\s]+)\)',t):
        u=m.group(1)
        if re.match(r'[a-z]+:',u): continue
        f,_,a=u.partition('#')
        q=os.path.normpath(os.path.join(os.path.dirname(p),f)) if f else p
        if not os.path.exists(q): print(p,u,'MISSING FILE');continue
        if a and q.endswith('.md') and a not in slugs(q): print(p,u,'MISSING ANCHOR')
