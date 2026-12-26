import os,struct,sys
T={1:'u:',2:'u:%d',4:'g:',8:'g:%d',16:'m:',32:'o:'}
for p in sys.argv[1:]:
    s=os.lstat(p); r='%o %d:%d'%(s.st_mode&0o7777,s.st_uid,s.st_gid)
    try:
        b=os.getxattr(p,'system.posix_acl_access'); r+=' '+' '.join((T[t]%i if '%' in T[t] else T[t])+':'+str(v) for t,v,i in struct.iter_unpack('<HHI',b[4:]))
    except OSError: pass
    print('  ',os.path.basename(p),r)
