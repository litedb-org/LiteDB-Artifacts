#pragma warning disable LITEDB_EXPERIMENTAL_COORDINATOR
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Threading; using System.Threading.Tasks;
using LiteDB.Engine; using Xunit; using Xunit.Abstractions;
namespace LiteDB.Tests.Database {
[Collection(LiteDB.Tests.Engine.CoordinatorPlatform_Tests.Collection)]
public class Rev_Tests {
  readonly ITestOutputHelper o; public Rev_Tests(ITestOutputHelper x){o=x;}
  const int Chunk = LiteFileStream<string>.MAX_CHUNK_SIZE;
  sealed class HM : BsonMapper { internal Action Hook=()=>{}; public override BsonDocument ToDocument<T>(T e){Hook();return base.ToDocument(e);} }
  static byte[] B(int n,int s)=>Enumerable.Range(0,n).Select(i=>(byte)(i*31+i/251+s)).ToArray();
  sealed class FailSrc : MemoryStream { public FailSrc(byte[] b):base(b){} public override int Read(byte[] b,int off,int c){ if(Position>=Length) throw new InvalidOperationException("source"); return base.Read(b,off,c);} }
  public static IEnumerable<object[]> Cases(){ foreach(var m in new[]{"direct","shared","host","client"}) foreach(var h in new[]{"mapper","transform"}) foreach(var a in new[]{"write","upload","uploadfail"}) foreach(var t in new[]{true,false}) yield return new object[]{m,h,a,t}; }
  [Theory][MemberData(nameof(Cases))]
  public void Matrix(string mode,string hook,string action,bool trans){
    var bad=new List<string>();
    foreach(var kind in new[]{"begin","beginthrow","rollback","rollbackthrow","throw","commit","commitcatch","dupbegin","write"})
    for(var call=1;call<80;call++){
      var calls=0;var armed=false;var begun=false;ILiteDatabase db=null; string hookErr=null, where=null;
      void Run(){ if(!armed||++calls!=call)return; armed=false;
        where=string.Join(" < ",Environment.StackTrace.Split('\n').Select(s=>s.Trim()).Where(s=>s.Contains("LiteFileStream")||s.Contains("LiteStorage")).Select(s=>s.Substring(3).Split('(')[0].Split('.').Last()).Take(6));
        try{
        if(kind=="dupbegin"){ try{ db.GetCollection("_files").Insert(new BsonDocument{["_id"]="other"}); }catch(LiteException){} }
        else if(kind.StartsWith("begin")||kind.StartsWith("rollback")) db.Rollback();
        else if(kind=="commit") db.Commit();
        else if(kind=="commitcatch") try{db.Commit();}catch(LiteException){}
        if(kind=="write") db.GetCollection("log").Insert(new BsonDocument{["_id"]=call});
        if(kind.Contains("begin")){ begun=db.BeginTrans(); if(begun) db.GetCollection("log").Insert(new BsonDocument{["_id"]=call}); }
        } catch(Exception e){ hookErr=e.Message; throw; }
        if(kind.Contains("throw")) throw new ApplicationException("hook"); }
      var mp=new HM(); if(hook=="mapper")mp.Hook=Run;
      using var f=new TempFile(); var s=new EngineSettings{Filename=f.Filename}; if(hook=="transform")s.ReadTransform=(c,v)=>{Run();return v;};
      ILiteEngine other=null, engine; Exception err=null;
      if(mode=="client"){other=new CoordinatedEngine(f.Filename);engine=new CoordinatedEngine(s);} else engine= mode=="host"?new CoordinatedEngine(s):mode=="shared"?new SharedEngine(s):(ILiteEngine)new LiteEngine(s);
      void Bad(string x)=>bad.Add($"{kind} #{call} begun={begun} at [{where}] hookErr={hookErr}: {x}; error={err?.GetType().Name} {err?.Message}");
      try{ using(db=new LiteDatabase(engine,mp,disposeOnClose:false)){
        var old=B(Chunk+7,1);var neu=B(2*Chunk+9,2);
        db.FileStorage.Upload("file","old",new MemoryStream(old)); db.GetCollection("_files").Insert(new BsonDocument{["_id"]="other",["filename"]="x",["mimeType"]="x",["length"]=0L,["chunks"]=0,["uploadDate"]=DateTime.Now,["metadata"]=new BsonDocument()});
        if(trans)db.BeginTrans();
        armed=true;
        err=Record.Exception(()=>{ if(action=="upload")db.FileStorage.Upload("file","new",new MemoryStream(neu)); else if(action=="uploadfail")db.FileStorage.Upload("file","new",new FailSrc(neu)); else {using var w=db.FileStorage.OpenWrite("file","new");w.Write(neu,0,10);w.Flush();w.Write(neu,10,neu.Length-10);} });
        armed=false;
        if(!trans && !begun){ if(!db.BeginTrans()) Bad("transaction left"); db.Rollback(); }
        bool c=false; try{ c=db.Commit(); }catch(Exception e){Bad("commit: "+e.Message);}
        if(begun){ if(!(db.GetCollection("log").Count()==1)) Bad($"caller transaction lost (commit={c})"); }
        var ms=new MemoryStream(); try{ db.FileStorage.Download("file",ms); var r=ms.ToArray(); var ok= err==null? r.SequenceEqual(neu): r.SequenceEqual(old)||(action=="write"&&r.SequenceEqual(neu.Take(10)))||r.SequenceEqual(neu); if(!ok)Bad("mixed "+r.Length); }catch(Exception e){Bad("read "+e.Message);}
        try{ if(!db.BeginTrans())Bad("left2"); db.Rollback(); }catch(Exception e){Bad("left3 "+e.Message);}
        if(mode!="direct"){ var t=Task.Run(()=>{ using var e2= mode=="shared"?new SharedEngine(new EngineSettings{Filename=f.Filename}):(ILiteEngine)new CoordinatedEngine(f.Filename); e2.Insert("x",new[]{new BsonDocument()},BsonAutoId.ObjectId);}); if(!t.Wait(8000)) Bad("LOCKED"); }
      } } catch(Exception e){ Bad("outer "+e); }
      finally{ engine.Dispose(); other?.Dispose(); }
      if(calls<call)break;
    }
    foreach(var b in bad)o.WriteLine(b);
    Assert.True(bad.Count==0, bad.Count+" bad\n"+string.Join("\n",bad.Take(60)));
  }
}}
