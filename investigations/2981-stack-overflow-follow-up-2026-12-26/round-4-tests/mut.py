import re,subprocess,sys,os,json
R='/tmp/w/r4d/mut/'; O='/tmp/w/x4/'
F='FullyQualifiedName~LowStackRefusal|FullyQualifiedName~ThreadAbortCleanup|FullyQualifiedName~DeepMapping|FullyQualifiedName~NestingGuard'
files=subprocess.check_output(['git','-C',O,'show','--name-only','--format=','HEAD','--','LiteDB']).decode().split()
M=[]
def add(n,f,a,b,c=1):
    s=open(O+f,encoding='utf-8-sig',newline='').read()
    crlf='\r\n' in s
    s=s.replace('\r\n','\n')
    if a not in s: print('NOMATCH',n); return
    M.append((n,f,s.replace(a,b,c),crlf))
for f in files:
    s=open(O+f,encoding='utf-8-sig',newline='').read(); crlf='\r\n' in s; s=s.replace('\r\n','\n')
    k=0
    for m in re.finditer(r'failure = ((?:ExceptionDispatchInfo|NestingGuard)\.Capture\((\w+)\)|error|ex|exception);',s):
        k+=1; i=s.rfind('{',0,m.start()); d=0; j=i
        while True:
            c=s[j]
            d+= (c=='{')-(c=='}')
            if d==0: break
            j+=1
        body=s[i+1:j]; ln=s[:m.start()].count('\n')+1; tag=os.path.basename(f)[:-3]+':'+str(ln)
        disp='Capture' in m.group(1)
        # A: throw in block
        if disp: thr=' throw;'
        else:
            t=re.search(r'throw (?:new [^;]*|MemberFailure[^;]*|LiteException[^;]*);',s[j:]); thr=' '+t.group(0)
        M.append(('throw-inside '+tag,f,s[:j]+thr+s[j:],crlf))
        # B: cleanup after block
        rest=body.replace(m.group(0),'').strip()
        if disp and rest:
            v=m.group(2); rest=re.sub(r'\b'+v+r'\b','failure.SourceException',rest)
            rest=re.sub(r'//.*','',rest)
            q=s.find('failure',j); st=s.rfind('\n',0,q)
            new=s[:i+1]+' '+m.group(0)+' '+s[j:st+1]+'if (failure != null) { '+rest+' }\n'+s[st+1:]
            M.append(('cleanup-after '+tag,f,new,crlf))
P='LiteDB/'
G=P+'Utils/NestingGuard.cs'
add('low64',G,'8 ? 32 * 1024 : 16','8 ? 64 * 1024 : 16'); add('low40',G,'8 ? 32 * 1024 : 16','8 ? 40 * 1024 : 16'); add('low16',G,'8 ? 32 * 1024 : 16','8 ? 16 * 1024 : 16')
add('capture-nounwrap',G,'error.GetType() == typeof(InvalidOperationException) && ','false && ')
add('capture-derived',G,'error.GetType() == typeof(InvalidOperationException)','error is InvalidOperationException')
D=P+'Client/Mapper/BsonMapper.Deserialize.cs'
add('hook-noguard',D,'&& NestingGuard.Enter();','&& false;'); add('hook-null',D,'value is not null && (value.IsArray','(value.IsArray')
add('hook-noexit',D,'if (lowStack) NestingGuard.Exit();','')
w=' when (!(ex is LiteException { StackExhausted: true }))'
add('filereader',P+'Engine/FileReader/FileReaderV8.Documents.cs',w,''); add('openrows',P+'Engine/Query/Pipeline/OpenRows.cs',w,'')
add('linqcache-filter',P+'Client/Mapper/Linq/LinqExpressionCache.cs',w.replace('ex ','exception '),''); add('linqtrans-filter',P+'Client/Mapper/Linq/LinqExpressionTranslator.cs',w.replace('ex ','exception '),'')
for n in ('Engine/Engine/Transaction.cs','Engine/LiteEngine.cs','Engine/Query/QueryExecutor.cs'): add('nounwrap '+n,P+n,'NestingGuard.Capture','ExceptionDispatchInfo.Capture')
C=P+'Engine/Storage/CompactDocumentWriter.cs'
add('compact-doc-nostack',C,'depth > 64 || !NestingGuard.HasStack()','depth > 64'); add('compact-arr-nostack',C,'if (!NestingGuard.HasStack()) return false;','')
add('compact-doc-throws',C,'if (depth > 64 || !NestingGuard.HasStack()) return false;','if (depth > 64 || !NestingGuard.HasStack()) throw new NotSupportedException("x");')
add('compact-ignore1',C,'if (!WriteName(element.Key) || !WriteValue(element.Value, depth + 1)) return false;','WriteName(element.Key); WriteValue(element.Value, depth + 1);')
add('compact-ignore2',C,'''                    if (!WriteValue(element.Value, depth + 1)) return false;''','WriteValue(element.Value, depth + 1);')
add('compact-ignore3',C,'if (!WriteValue(item, depth + 1)) return false;','WriteValue(item, depth + 1);')
add('compact-nofieldlimit',C,'if (elements.Length > ushort.MaxValue) return false;','')
add('compact-nonamelimit',C,"if (bytes.Length > ushort.MaxValue || name.IndexOf('\\0') >= 0) return false;",'')
add('compact-default',C,'default: return false;','default: break;')
if __name__=='__main__':
    sel=sys.argv[1] if len(sys.argv)>1 else ''; flt=sys.argv[2] if len(sys.argv)>2 else F; fw=sys.argv[3] if len(sys.argv)>3 else 'net10.0'
    env=dict(os.environ,PATH='/opt/dotnet:'+os.environ['PATH'])
    def run(c,t): 
        try: r=subprocess.run(c,cwd=R,env=env,capture_output=True,text=True,timeout=t); return r.returncode,r.stdout+r.stderr
        except subprocess.TimeoutExpired as e: return 'TIMEOUT',(e.stdout or b'').decode()
    for n,f,s,crlf in M:
        if not re.search(sel,n): continue
        if sel=='list': pass
        orig=open(O+f,'rb').read()
        open(R+f,'w',encoding='utf-8',newline='').write(s.replace('\n','\r\n') if crlf else s)
        try:
            rc,o=run(['dotnet','build','LiteDB.Tests','-c','Release','-f',fw,'-p:TestingEnabled=true','-v','q'],400)
            if rc: print(n,'| BUILD',set(re.findall(r'error [^\[]*',o)),flush=True); continue
            rc,o=run(['timeout','280','dotnet','test','LiteDB.Tests','-c','Release','-f',fw,'-p:TestingEnabled=true','--no-build','--settings','tests.runsettings','--filter',flt],300)
            fl=sorted(set(re.findall(r'^\s+Failed (.*?) \[',o,re.M)))
            fl=[x.replace('LiteDB.Tests.','') for x in fl]
            print(n,'| rc',rc,'|',len(fl),'|','; '.join(fl)[:700], '' if rc==0 or fl else o[-600:],flush=True)
        finally: open(R+f,'wb').write(orig)
