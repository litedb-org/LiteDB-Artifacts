using System; using System.IO; using System.Linq; using System.Diagnostics; using System.Threading; using LiteDB;
static class P {
  static string D; static Stopwatch C = Stopwatch.StartNew();
  static void T(string name, Action a){ var s=Stopwatch.StartNew(); try{ a(); Console.WriteLine($"{name}: ok {s.ElapsedMilliseconds} ms"); }catch(Exception e){ Console.WriteLine($"{name}: {e.GetType().Name}: {e.Message} ({s.ElapsedMilliseconds} ms)"); } }
  static void Put(string cs,int n=1){ using var db=new LiteDatabase(cs); var c=db.GetCollection("c"); for(int i=0;i<n;i++) c.Insert(new BsonDocument{["x"]=i}); }
  static int Cnt(string cs){ using var db=new LiteDatabase(cs); return db.GetCollection("c").Count(); }
  static int Main(string[] a){
    D = Path.Combine(Path.GetTempPath(),"b-opus-"+Guid.NewGuid().ToString("n")); Directory.CreateDirectory(D);
    string p(string n)=>Path.Combine(D,n);
    if(a[0]=="move"){
      foreach(var linger in new[]{"",";shared linger=0"}) foreach(var mode in new[]{"shared","direct"}){
        var f=p(Guid.NewGuid().ToString("n")+".db"); var g=f+"2.db";
        Put($"filename={f};connection=shared"+linger,3);
        File.Move(f,g);
        T($"move then open {mode} linger='{linger}'",()=>{ if(Cnt($"filename={g};connection={mode}"+linger)!=3) throw new Exception("count"); });
        Thread.Sleep(1200);
        T("  after 1.2s",()=>{ if(Cnt($"filename={g};connection={mode}"+linger)!=3) throw new Exception("count"); });
      }
      { var f=p("r.db"); Put($"filename={f};connection=shared",3); Put($"filename={f}n;connection=direct",5);
        File.Replace(f+"n",f,f+".bak"); T("replace: open new",()=>Console.WriteLine(Cnt($"filename={f};connection=shared"))); 
        Put($"filename={f};connection=shared",1);
        T("replace: open bak",()=>Console.WriteLine(Cnt($"filename={f}.bak;connection=shared"))); }
      { var d=p("dir"); Directory.CreateDirectory(d); var f=Path.Combine(d,"x.db"); Put($"filename={f};connection=shared",3); Directory.Move(d,d+"2");
        T("dir move",()=>Console.WriteLine(Cnt($"filename={Path.Combine(d+"2","x.db")};connection=shared"))); }
      T("ReleaseIdle missing",()=>LiteDatabase.ReleaseIdle(p("nope.db"))); T("ReleaseIdle missing dir",()=>LiteDatabase.ReleaseIdle(p("nodir/nope.db")));
      { var d=p("dd"); Directory.CreateDirectory(d); var f=Path.Combine(d,"x.db"); Put($"filename={f};connection=shared",3); Directory.Delete(d,true); Directory.CreateDirectory(d);
        T("dir delete+recreate",()=>{ Put($"filename={f};connection=shared",1); Console.WriteLine(Cnt($"filename={f};connection=shared")); });
        LiteDatabase.ReleaseIdle(f); Console.WriteLine(string.Join(",",Directory.GetFiles(d).Select(Path.GetFileName))); }
    }
    LiteDatabase.ReleaseAllIdle(); Directory.Delete(D,true); return 0;
  }
}
