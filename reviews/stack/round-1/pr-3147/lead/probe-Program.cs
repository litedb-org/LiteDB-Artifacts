using System; using System.IO; using System.Linq; using System.Threading; using System.Diagnostics; using System.Collections.Generic; using LiteDB;
static class P {
  static string Dir = Directory.CreateTempSubdirectory("chk3147-").FullName;
  static string F(string n)=>Path.Combine(Dir,n+".db");
  static LiteDatabase Open(string n,string mode)=>new LiteDatabase($"Filename={F(n)};Connection={mode}");
  static void T(string what, Func<object> f){ var w=Stopwatch.StartNew(); try{ Console.WriteLine($"  {what}: ok {f()} [{w.ElapsedMilliseconds}ms]"); }catch(Exception e){ Console.WriteLine($"  {what}: {e.GetType().Name}({(e as LiteException)?.ErrorCode}) {e.Message} [{w.ElapsedMilliseconds}ms]"); } }
  static BsonDocument D(int i,int size=0)=>new BsonDocument{["_id"]=i,["p"]=new string('x',size)};
  static void Main(string[] a){ foreach(var c in a) { Console.WriteLine("== "+c); switch(c){
#if !V5
   case "f1": F1(false); break; case "f1x": F1(true); break; case "cb": CB(); break; case "f1commit": F1c(); break; case "f1default": F1d(); break;
   case "f3": F3(); break; case "f5": F5(); break; case "meta": Meta(); break; case "f2": F2(false); break; case "f2legacy": F2(true); break; case "f3direct": F3("Direct"); break;
#endif
   case "d1": D1(); break; case "d2": D2(); break; case "f1legacy": F1L(); break; case "f3legacy": F3L("Shared"); break;
   case "f4": F4(); break; } } try{Directory.Delete(Dir,true);}catch{} }
#if !V5
  static void F2(bool legacy){ using var db=Open("f2","Direct"); db.CheckpointSize=20; db.GetCollection("cfg").Insert(D(1)); bool stop=false; int ok=0,failed=0; string first=null;
    var th=new Thread(()=>{int i=0; while(!stop){ try{ db.GetCollection("w").Insert(D(++i,3000)); }catch(Exception e){ Console.WriteLine("  writer "+e.Message); break; } }}); th.Start(); var w=Stopwatch.StartNew(); int k=0;
    IEnumerable<BsonDocument> Lazy(){ for(int i=0;i<20;i++){ db.GetCollection("cfg").FindById(1); yield return D(++k); Thread.Sleep(1);} }
    while(w.ElapsedMilliseconds<12000){ try{ if(legacy){ db.BeginTrans(); db.GetCollection("o").Insert(Lazy()); db.Commit(); } else { using var t=db.BeginTransaction(); t.GetCollection("o").Insert(Lazy()); t.Commit(); } ok++; }catch(Exception e){ failed++; first??=e.GetType().Name+" "+e.StackTrace.Split('\n').Skip(0).Take(4).Aggregate("",(x,y)=>x+y.Trim()+" | "); if(e is LiteException)break; } }
    stop=true; th.Join(); Console.WriteLine($"  ok={ok} failed={failed} {first}"); }
  static void F1(bool explicitCp){ using var db=Open("f1","Direct"); using var other=Open("f1","Direct"); if(!explicitCp) db.CheckpointSize=20; int n=0;
    IEnumerable<BsonDocument> Lazy(){ for(int i=1;i<200;i++){ if(explicitCp){ if(i==3) T("explicit checkpoint in callback",()=>{db.Checkpoint();return 0;}); } else { try{ db.GetCollection("audit").Insert(D(i,3000)); n++; }catch(Exception e){ Console.WriteLine($"  audit insert {i}: {e.GetType().Name} {e.Message}"); throw; } } yield return D(i); } }
    var t=db.BeginTransaction(); T("handle insert",()=>t.GetCollection("orders").Insert(Lazy())); Console.WriteLine($"  state {t.State} acked {n}"); T("commit",()=>{t.Commit();return 0;});
    T("db read",()=>db.GetCollection("audit").Count()); T("other facade read",()=>other.GetCollection("audit").Count()); T("other write",()=>other.GetCollection("z").Insert(D(1)));
    try{db.Dispose();other.Dispose();}catch(Exception e){Console.WriteLine("  dispose "+e.Message);} using var re=Open("f1","Direct"); T("after reopen audit",()=>re.GetCollection("audit").Count()); }
  static void CB(){ foreach(var op in new[]{"checkpoint","rebuild","drop","timeout","dispose"}) foreach(var mode in new[]{"Direct","Shared"}){ var db=Open("cb"+op+mode,mode); db.GetCollection("a").Insert(D(1)); db.Timeout=TimeSpan.FromSeconds(2); var t=db.BeginTransaction(); t.GetCollection("t").Insert(D(1));
    IEnumerable<BsonDocument> Lazy(){ T($"{op} {mode} in callback",()=>{ switch(op){ case "checkpoint": db.Checkpoint(); break; case "rebuild": db.Rebuild(); break; case "drop": return db.DropCollection("a"); case "timeout": db.Timeout=TimeSpan.FromSeconds(3); break; case "dispose": db.Dispose(); break; } return 0; }); yield return D(2);} 
    T("  insert",()=>t.GetCollection("t").Insert(Lazy())); T("  commit",()=>{t.Commit();return t.State;}); T("  read",()=>db.GetCollection("t").Count()); try{db.Dispose();}catch(Exception e){Console.WriteLine("  dispose "+e.Message);} } }
  static void F1c(){ using var db=Open("f1c","Direct"); db.CheckpointSize=20; var t=db.BeginTransaction();
    IEnumerable<BsonDocument> Lazy(){ var t2=db.BeginTransaction(); t2.GetCollection("b").Insert(Enumerable.Range(1,100).Select(i=>D(i,3000))); try{t2.Commit();Console.WriteLine("  inner ok");}catch(Exception e){Console.WriteLine($"  inner commit {e.GetType().Name} state {t2.State}");} yield return D(1);} 
    T("handle insert",()=>t.GetCollection("orders").Insert(Lazy())); T("db read",()=>db.GetCollection("b").Count()); }
  static void F1d(){ using var db=Open("f1d","Direct"); int n=0; IEnumerable<BsonDocument> Lazy(){ for(int i=1;i<5000;i++){ db.GetCollection("audit").Insert(D(i,200)); n++; yield return D(i);} }
    var t=db.BeginTransaction(); T("handle insert, default checkpoint",()=>t.GetCollection("orders").Insert(Lazy())); Console.WriteLine($"  state {t.State} acked {n}"); T("db read",()=>db.GetCollection("audit").Count()); }
  static void F3(string mode="Shared"){ using var db=Open("f3"+mode,mode); using var peer=Open("f3"+mode,mode); db.GetCollection("a").Insert(D(1)); db.Timeout=TimeSpan.FromSeconds(2); peer.GetCollection("a").Count(); using var t=db.BeginTransaction();
    T("own read",()=>db.GetCollection("a").Count()); T("peer read",()=>peer.GetCollection("a").Count()); T("handle read",()=>t.GetCollection("a").Count()); t.Dispose(); T("peer read after",()=>peer.GetCollection("a").Count()); }
  static void F5(){ foreach(var mode in new[]{"Shared","Direct"}){ using var db=Open("f5"+mode,mode); db.Timeout=TimeSpan.FromSeconds(3); IEnumerable<BsonDocument> Lazy(){ T(mode+" begin in insert callback",()=>{using var t=db.BeginTransaction();return 0;}); yield return D(1);} T("insert",()=>db.GetCollection("a").Insert(Lazy())); } }
  static void Meta(){ foreach(var mode in new[]{"Shared","Direct"}){ using var db=Open("m"+mode,mode); using var t=db.BeginTransaction(); t.GetCollection("n").Insert(D(1)); T("names",()=>string.Join(",",t.GetCollectionNames())); T("$cols",()=>string.Join(",",t.GetCollection("$cols").FindAll().Select(x=>x["name"].AsString))); T("$indexes",()=>string.Join(",",t.GetCollection("$indexes").FindAll().Select(x=>x["name"].AsString))); } }
#endif
  static void D1(){ foreach(var mode in new[]{"Direct","Shared"}) { using var a=Open("d1a"+mode,mode); a.Timeout=TimeSpan.FromSeconds(1); a.GetCollection("z").Count(); using var b=Open("d1b"+mode,"Direct"); b.GetCollection("rows").Insert(D(1));
    var go=new ManualResetEvent(false); var th=new Thread(()=>{ b.BeginTrans(); b.GetCollection("rows").Insert(D(2)); go.Set(); Thread.Sleep(2500); b.Commit();}); th.Start(); go.WaitOne();
    IEnumerable<BsonDocument> Src(){ b.GetCollection("rows").Insert(D(3)); yield return D(1);} T("A "+mode+" insert, B busy 2.5s (B Timeout 60)",()=>a.GetCollection("copy").Insert(Src())); th.Join(); } }
  static void D2(){ using var engine=new LiteDB.Engine.LiteEngine(F("d2")); IEnumerable<BsonDocument> rows; ILiteCollection<BsonDocument> c; using(var db=new LiteDatabase(engine,disposeOnClose:false)){ c=db.GetCollection("rows"); c.Insert(D(1)); rows=c.FindAll(); } T("lazy rows after facade dispose",()=>rows.Count()); T("insert",()=>c.Insert(D(2))); using var db2=new LiteDatabase(engine,disposeOnClose:false); T("new facade",()=>db2.GetCollection("rows").Count()); }
  static void F1L(){ using var db=Open("f1l","Direct"); db.CheckpointSize=20; int n=0; db.BeginTrans(); IEnumerable<BsonDocument> Lazy(){ for(int i=1;i<200;i++){ db.GetCollection("audit").Insert(D(i,3000)); n++; yield return D(i);} } T("BeginTrans insert",()=>db.GetCollection("orders").Insert(Lazy())); T("commit",()=>db.Commit()); T("read",()=>db.GetCollection("audit").Count()); }
  static void F3L(string mode){ using var db=Open("f3l","Shared"); using var peer=Open("f3l","Shared"); db.GetCollection("a").Insert(D(1)); db.Timeout=TimeSpan.FromSeconds(2); peer.GetCollection("a").Count(); 
    var go=new ManualResetEvent(false); var done=new ManualResetEvent(false); var th=new Thread(()=>{ db.BeginTrans(); db.GetCollection("a").Insert(D(2)); go.Set(); done.WaitOne(5000); db.Commit();}); th.Start(); go.WaitOne(); T("peer read during BeginTrans",()=>peer.GetCollection("a").Count()); done.Set(); th.Join(); }
  static void F4(){ using var db=Open("f4","Shared"); using var peer=Open("f4","Shared"); db.GetCollection("a").Insert(D(1)); db.Timeout=TimeSpan.FromSeconds(2); peer.GetCollection("a").Count();
    var go=new ManualResetEvent(false); var th=new Thread(()=>{ db.BeginTrans(); db.GetCollection("a").Insert(D(2)); go.Set(); Thread.Sleep(5000); db.Commit();}); th.Start(); go.WaitOne(); T("peer insert",()=>peer.GetCollection("a").Insert(D(3))); T("peer read",()=>peer.GetCollection("a").Count()); th.Join(); T("rows",()=>peer.GetCollection("a").Count()); }
}
