import subprocess,sys
# usage: mutate.py <worktree> <test filter>. Edit M: (name, file under LiteDB/Engine, old text, new text, ...). One mutation at a time; a
# mutation that no test notices is a gap in the tests. Look for ' error ' lines: after a compile error the old binaries are tested.
import os
R=sys.argv[1].rstrip('/')+'/'; E=R+'LiteDB/Engine/'
F=sys.argv[2]
M=[('damage','EngineState.cs','=> ShowsDamage(failure) ||','=> '),
('drop','EngineState.cs','MayDropCache(failure) || ',''),
('cansync','EngineState.cs','DiskService.IsDurableFlushUnsupported(ex) ||','ex is UnauthorizedAccessException || ex is FileSyncException { IsUnsupported: true } ||'),
('publish','Disk/DiskService.CommitGroup.cs',' || _state.WriteFailure != null)',')'),
]
for m in M:
    o=None
    if m[1]:
        o=open(E+m[1],newline='').read(); s=o.replace('\r\n','\n')
        for a,b in zip(m[2::2],m[3::2]):
            assert s.count(a)==1,(m[0],s.count(a)); s=s.replace(a,b)
        open(E+m[1],'w',newline='').write(s)
    out=subprocess.run(['bash',os.path.join(os.path.dirname(os.path.abspath(__file__)),'focused.sh'),R,F,'200'],capture_output=True,text=True).stdout
    if o: open(E+m[1],'w',newline='').write(o)
    print('==',m[0]); print('\n'.join(l for l in out.splitlines() if l.startswith('  Failed') or 'Failed!' in l or 'Passed!' in l or ' error ' in l),flush=True)
