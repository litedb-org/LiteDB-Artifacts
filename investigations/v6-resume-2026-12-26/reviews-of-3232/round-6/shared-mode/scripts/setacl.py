import os,struct,sys
# setacl.py path access|default u:rwx,g:rwx,o:rwx[,U<id>:rw][,G<id>:rw][,m:rwx]
T={'u':1,'U':2,'g':4,'G':8,'m':16,'o':32}; P=lambda s:sum({'r':4,'w':2,'x':1}.get(c,0) for c in s)
e=[]
for x in sys.argv[3].split(','):
    k,p=x.split(':'); e.append((T[k[0]],P(p),int(k[1:]) if len(k)>1 else 0xffffffff))
os.setxattr(sys.argv[1],'system.posix_acl_'+sys.argv[2],struct.pack('<I',2)+b''.join(struct.pack('<HHI',*x) for x in sorted(e,key=lambda x:(x[0],x[2]))))
