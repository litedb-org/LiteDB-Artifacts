import subprocess,sys,os,shutil,re
from concurrent.futures import ThreadPoolExecutor
import queue
# usage: mutate.py <clean LiteDB checkout with the fix> [mutant names]; it works in four copies of it
S=os.path.abspath(sys.argv[1])
W=os.environ.get('MUTATE_WORK','/tmp/litedb-mutants')
C='LiteDB/Engine/Disk/Streams/ConcurrentStream.cs';A='LiteDB/Engine/Disk/Streams/AesStream.cs';K='LiteDB/Engine/Disk/DiskService.Checkpoint.cs';H='LiteDB/Engine/Disk/DiskService.HeaderJournal.cs';D='LiteDB/Engine/Disk/DiskService.cs';T='LiteDB/Engine/Disk/Streams/TempStream.cs'
M=[
('exists',C,'Array.TrueForAll(positions, this.IsReserved)','Array.Exists(positions, this.IsReserved)'),
('first-only',C,'Array.TrueForAll(positions, this.IsReserved)','this.IsReserved(positions[0])'),
('last-only(header)',C,'Array.TrueForAll(positions, this.IsReserved)','this.IsReserved(positions[positions.Length-1])'),
('reserved-nonnull',C,'_reserved != null && Array.TrueForAll(positions, this.IsReserved)','_reserved != null && positions.Length < 2'),
('mark-before-work',C,'                var newPages = length > current;\n','                var newPages = length > current;\n                foreach (var position in positions) this.SetReserved(position);\n'),
('mark-in-catch',C,'                    _held?.Heard();\n                    // Best','                    foreach (var position in positions) this.SetReserved(position);\n                    // Best'),
('off-by-one-idx',C,'return _reserved != null && index < _reserved.Length && _reserved[(int)index];','return _reserved != null && index < _reserved.Length && (_reserved[(int)index] || (index > 0 && _reserved[(int)index-1]));'),
('block4096',C,'SMALLEST_BLOCK = 1024','SMALLEST_BLOCK = 4096'),
('no-newpages-hole',C,'newPages |= this.FillEmptyBlocks','this.FillEmptyBlocks'),
('no-sync',C,'if (newPages) _stream.FlushToDisk();',''),
('no-truncate',C,'try { if (_stream.Length > current) _stream.SetLength(current); } catch (Exception) { }',''),
('inside-false',C,'inside &= _stream is BufferedStream || _stream is FileStream;','inside = false;'),
('no-randomaccess',C,'_stream.GetType() == typeof(FileStream) ? ((FileStream)_stream).SafeFileHandle : null','(Microsoft.Win32.SafeHandles.SafeFileHandle)null'),
('temp-move',C,'if (_stream is TempStream) _stream.Position = length;',''),
('fill-skip-partial',C,'if (position + PAGE_SIZE > current || this','if (position + PAGE_SIZE >= current || this'),
('aes-no-shift',A,'checked(x + PAGE_SIZE)','checked(x)'),
('aes-none',A,'if (_stream is ConcurrentStream caller) caller.Reserve','if (_stream is ConcurrentStream caller && positions.Length > 1) caller.Reserve'),
('header-journal',H,'this.ReserveCheckpointSpace(Array.Empty<PagePosition>());',''),
('no-header-pos',K,'positions[i] = BasePage.GetPagePosition(pages[i].PageID);','positions[i] = BasePage.GetPagePosition(pages[i].PageID);\n            positions[pages.Count] = positions[0];'),
('drop-last-page',K,'for (var i = 0; i < pages.Count; i++)','for (var i = 0; i < pages.Count - 1; i++)'),
('chunk-one',C,'WriteZeros(current, length, false)','WriteZeros(length - PAGE_SIZE, length, false)'),
('setlength-only',C,'this.WriteZeros(current, length, false);','_stream.SetLength(length);'),
('temp-flush',T,'                    file.Flush();\n',''),
('create-notrim',D,'if (caller.Length > before) caller.SetLength(before);',''),
]
q=queue.Queue()
for i in range(4):
  d=f'{W}/{i}'
  if not os.path.exists(d): shutil.copytree(S,d)
  q.put(d)
def run(m):
  n,f,a,b=m;d=q.get()
  try:
    o=open(os.path.join(S,f),encoding='utf-8-sig',newline='').read();crlf='\r\n' in o;s=o.replace('\r\n','\n')
    if s.count(a)<1: return n,'NOMATCH'
    s=s.replace(a,b,1)
    p=os.path.join(d,f);open(p,'w',encoding='utf-8',newline='').write(s.replace('\n','\r\n') if crlf else s)
    r=subprocess.run(['dotnet','build','LiteDB.Tests','-c','Release','-f','net8.0','-p:TestingEnabled=true','-v','q','-nodeReuse:false'],cwd=d,capture_output=True,text=True)
    if r.returncode: res='BUILD '+' '.join(re.findall(r'error CS.*',r.stdout)[:1])
    else:
      r=subprocess.run(['dotnet','test','LiteDB.Tests','-c','Release','-f','net8.0','-p:TestingEnabled=true','--no-build','--filter','FullyQualifiedName~StreamFullDisk_Tests'],cwd=d,capture_output=True,text=True)
      res=('KILLED ' if r.returncode else 'SURVIVED ')+str(sorted(set(re.findall(r'^\s+Failed [\w.]+\.(\w+)',r.stdout,re.M)))) 
    shutil.copy(os.path.join(S,f),p);os.utime(p)
    return n,res
  finally: q.put(d)
sel=sys.argv[2:]
with ThreadPoolExecutor(4) as e:
  for n,r in e.map(run,[m for m in M if not sel or m[0] in sel]): print(n,'=>',r,flush=True)
