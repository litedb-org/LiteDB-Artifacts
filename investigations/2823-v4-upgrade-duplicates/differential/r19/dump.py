import struct,sys
b=open(sys.argv[1],'rb').read(); print(len(b)//4096,'pages; hdr',b[48:80])
for p in range(2,len(b)//4096):
    o=p*4096; t=b[o+4]; prev,nx,cnt=struct.unpack_from('<IIH',b,o+5); print('page',p,'type',t,prev,nx,'items',cnt, b[o+25:o+60] if t==2 else '')
    if t==2:
        n=struct.unpack_from('<I',b,o+25)[0]; print('   count',struct.unpack_from('<q',b,o+29+n)[0])
    o+=25
    for i in range(cnt if t in(3,4) else 0):
        if t==4:
            idx,ext,l=struct.unpack_from('<HIH',b,o); d=o+8 if ext==0xffffffff else ext*4096+25
            print('  blk',idx,ext,l,b[d:d+45] if d<len(b) else ''); o+=8+l
        else:
            idx,lv,sl=struct.unpack_from('<HBB',b,o); kl=struct.unpack_from('<H',b,o+16)[0]; print('  node',idx,'slot',sl,b[o+18:o+19+kl],struct.unpack_from('<IH',b,o+19+kl),[struct.unpack_from('<IH',b,o+25+kl+6*j) for j in range(2)]); o+=19+kl+6+12*lv
