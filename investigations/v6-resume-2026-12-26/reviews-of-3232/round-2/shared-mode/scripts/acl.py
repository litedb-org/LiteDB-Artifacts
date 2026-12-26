import os,struct,sys
# acl.py path uid perm(owner) perm(named) perm(group) perm(other)
p,uid,o,n,g,t=sys.argv[1],*map(int,sys.argv[2:7])
e=lambda tag,perm,i=0xffffffff: struct.pack('<HHI',tag,perm,i)
os.setxattr(p,'system.posix_acl_access',struct.pack('<I',2)+e(1,o)+e(2,n,uid)+e(4,g)+e(0x10,7 if o==7 else 6)+e(0x20,t))
