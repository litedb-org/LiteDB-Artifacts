using System; using System.IO; using System.Linq; using System.Collections.Generic; using System.Threading; using LiteDB; using LiteDB.Engine;
public class Cust { public int Id {get;set;} public string Name {get;set;} }
public class Order { public int Id {get;set;} public string Name {get;set;} public int Age {get;set;} public DateTime When {get;set;} public List<string> Tags {get;set;} = new(); [BsonRef("cust")] public Cust Cust {get;set;} [BsonRef("cust")] public List<Cust> Many {get;set;} = new(); }
public static class T {
 public static string Dir = Path.Combine(Path.GetTempPath(), "c-probe-"+Guid.NewGuid().ToString("N"));
 static int n; public static string File() => Path.Combine(Dir, "f"+(++n)+".db");
 public static string Ex(Exception e) => e.GetType().Name + (e is LiteException l ? "#"+l.ErrorCode : "") + ": " + e.Message.Split('\n')[0];
 public static string Do(Func<object> f) { try { return Fmt(f()); } catch (Exception e) { return "!" + Ex(e); } }
 public static string Fmt(object o) => o switch { null => "null", string s => s, BsonValue b => JsonSerializer.Serialize(b), System.Collections.IEnumerable en => "[" + string.Join(", ", en.Cast<object>().Select(Fmt)) + "]", Order or Cust => JsonSerializer.Serialize(new BsonMapper().ToDocument(o.GetType(), o)), _ => o.ToString() };
 public static void Case(string name, Action<List<string>> body) {
  var l = new List<string>(); var sw = System.Diagnostics.Stopwatch.StartNew();
  var t = new Thread(() => { try { body(l); } catch (Exception e) { l.Add("ESCAPED " + Ex(e)); } }) { IsBackground = true };
  t.Start(); if (!t.Join(30000)) l.Add("HANG>30s");
  Console.WriteLine($"## {name}{(sw.ElapsedMilliseconds>1500 ? $" ({sw.ElapsedMilliseconds/1000}s)":"")}"); foreach (var x in l.ToArray()) Console.WriteLine("   " + x);
 }
 public static void On(Action a) { Exception f = null; var t = new Thread(() => { try { a(); } catch (Exception e) { f = e; } }); t.Start(); t.Join(); if (f != null) throw f; }
}
public class Fwd : ILiteEngine { readonly ILiteEngine i; public Fwd(ILiteEngine e) { i = e; }
 public int Checkpoint()=>i.Checkpoint(); public long Rebuild(RebuildOptions o)=>i.Rebuild(o); public bool BeginTrans()=>i.BeginTrans(); public bool Commit()=>i.Commit(); public bool Rollback()=>i.Rollback();
 public IBsonDataReader Query(string c, Query q)=>i.Query(c,q); public int Insert(string c, IEnumerable<BsonDocument> d, BsonAutoId a)=>i.Insert(c,d,a); public int Update(string c, IEnumerable<BsonDocument> d)=>i.Update(c,d);
 public int UpdateMany(string c, BsonExpression t, BsonExpression p)=>i.UpdateMany(c,t,p); public int Upsert(string c, IEnumerable<BsonDocument> d, BsonAutoId a)=>i.Upsert(c,d,a); public int Delete(string c, IEnumerable<BsonValue> d)=>i.Delete(c,d);
 public int DeleteMany(string c, BsonExpression p)=>i.DeleteMany(c,p); public bool DropCollection(string n)=>i.DropCollection(n); public bool RenameCollection(string n,string m)=>i.RenameCollection(n,m);
 public bool EnsureIndex(string c,string n,BsonExpression e,bool u)=>i.EnsureIndex(c,n,e,u); public bool DropIndex(string c,string n)=>i.DropIndex(c,n); public BsonValue Pragma(string n)=>i.Pragma(n); public bool Pragma(string n, BsonValue v)=>i.Pragma(n,v);
#if !V5
 public bool EnsureVectorIndex(string c,string n,BsonExpression e,LiteDB.Vector.VectorIndexOptions o)=>i.EnsureVectorIndex(c,n,e,o);
#endif
 public void Dispose()=>i.Dispose(); }
public static class Legacy {
 static Order O(int i) => new Order { Id = i, Name = "n"+i, Age = i };
 public static void Run(string mode) {
  LiteDatabase Open(string f) => new LiteDatabase($"Filename={f};Connection={mode}");
  T.Case("begin/commit basics", l => { using var db = Open(T.File()); var c = db.GetCollection<Order>("o");
   l.Add(T.Do(()=>db.Commit())); l.Add(T.Do(()=>db.Rollback())); l.Add(T.Do(()=>db.BeginTrans())); l.Add(T.Do(()=>db.BeginTrans())); c.Insert(O(1)); l.Add(T.Do(()=>c.Count())); l.Add(T.Do(()=>db.GetCollectionNames())); l.Add(T.Do(()=>db.CollectionExists("o")));
   l.Add(T.Do(()=>db.Rollback())); l.Add(T.Do(()=>c.Count())); l.Add(T.Do(()=>db.GetCollectionNames())); db.BeginTrans(); c.Insert(O(1)); l.Add(T.Do(()=>db.Commit())); l.Add(T.Do(()=>c.Count())); });
  T.Case("dup key then catch-rollback", l => { using var db = Open(T.File()); var c = db.GetCollection<Order>("o"); c.Insert(O(1));
   db.BeginTrans(); l.Add(T.Do(()=>{ try { c.Insert(O(2)); c.Insert(O(1)); return db.Commit(); } catch { l.Add("rb="+T.Do(()=>db.Rollback())); throw; } })); l.Add(T.Do(()=>c.Count())); });
  T.Case("dup key swallowed then more", l => { using var db = Open(T.File()); var c = db.GetCollection<Order>("o"); c.Insert(O(1));
   db.BeginTrans(); c.Insert(O(2)); l.Add(T.Do(()=>c.Insert(O(1)))); l.Add(T.Do(()=>c.Insert(O(3)))); l.Add(T.Do(()=>db.Commit())); l.Add(T.Do(()=>c.Count())); });
  T.Case("client errors in trans", l => { using var db = Open(T.File()); var c = db.GetCollection<Order>("o");
   db.BeginTrans(); c.Insert(O(2)); l.Add(T.Do(()=>c.Query().Where(x=>x.Id==99).First())); l.Add(T.Do(()=>c.FindById(null))); l.Add(T.Do(()=>c.Query().Single())); l.Add(T.Do(()=>c.Find("bad syntax ((").ToList())); l.Add(T.Do(()=>c.EnsureIndex("a b","$.x")));
   l.Add(T.Do(()=>c.Insert(new Order{Id=2}))); l.Add(T.Do(()=>db.Commit())); l.Add(T.Do(()=>c.Count())); });
  T.Case("client errors only, commit", l => { using var db = Open(T.File()); var c = db.GetCollection<Order>("o");
   db.BeginTrans(); c.Insert(O(2)); l.Add(T.Do(()=>c.Query().Where(x=>x.Id==99).First())); l.Add(T.Do(()=>c.FindById(null))); l.Add(T.Do(()=>db.Commit())); l.Add(T.Do(()=>c.Count())); });
  T.Case("lazy source", l => { using var db = Open(T.File()); var a = db.GetCollection<Order>("a"); var b = db.GetCollection<Order>("b"); a.Insert(Enumerable.Range(1,5).Select(O));
   db.BeginTrans(); l.Add(T.Do(()=>b.Insert(a.FindAll()))); l.Add(T.Do(()=>b.Upsert(a.FindAll().Select(x=>{x.Name="z";return x;})))); l.Add(T.Do(()=>b.Find(x=>x.Id==a.FindOne(y=>y.Id==3).Id).Count())); l.Add(T.Do(()=>db.Commit())); l.Add(T.Do(()=>b.Count())); });
  T.Case("foreach update self", l => { using var db = Open(T.File()); var a = db.GetCollection<Order>("a"); a.Insert(Enumerable.Range(1,300).Select(O));
   db.BeginTrans(); int k=0; l.Add(T.Do(()=>{ foreach (var x in a.FindAll()) { x.Name="u"; a.Update(x); k++; } return k; })); l.Add(T.Do(()=>db.Commit())); l.Add(T.Do(()=>a.Count(x=>x.Name=="u"))); });
  T.Case("commit in foreach", l => { using var db = Open(T.File()); var a = db.GetCollection<Order>("a"); a.Insert(Enumerable.Range(1,300).Select(O));
   db.BeginTrans(); int k=0; l.Add(T.Do(()=>{ foreach (var x in a.FindAll()) { if (k++==3) l.Add("c="+T.Do(()=>db.Commit())); } return k; })); l.Add(T.Do(()=>a.Count())); l.Add(T.Do(()=>db.BeginTrans())); l.Add(T.Do(()=>a.Insert(O(1000)))); l.Add(T.Do(()=>db.Commit())); });
  T.Case("drop/rename/pragma/checkpoint/rebuild in trans", l => { using var db = Open(T.File()); var a = db.GetCollection<Order>("a"); a.Insert(O(1));
   db.BeginTrans(); a.Insert(O(2)); l.Add(T.Do(()=>db.DropCollection("a"))); l.Add(T.Do(()=>db.RenameCollection("a","b"))); l.Add(T.Do(()=>{db.UserVersion=3;return 1;})); l.Add(T.Do(()=>{db.Checkpoint();return 1;})); l.Add(T.Do(()=>a.Count())); l.Add(T.Do(()=>db.Commit())); l.Add(T.Do(()=>a.Count())); });
  T.Case("sql trans", l => { using var db = Open(T.File()); string X(string s)=>T.Do(()=>{ using var r=db.Execute(s); return r.ToList(); });
   foreach (var s in new[]{"BEGIN","INSERT INTO a VALUES {_id:1,x:1}","SELECT $ FROM a","ROLLBACK","SELECT $ FROM a","BEGIN TRANSACTION","INSERT INTO a:INT VALUES {x:1},{x:2}","UPDATE a SET x=5 WHERE x=1","DELETE a WHERE x=2","COMMIT","SELECT $ FROM a","COMMIT","ROLLBACK","BEGIN","SELECT $ INTO b FROM a","SELECT COUNT(*) FROM b","COMMIT","SELECT $ FROM $cols","BEGIN","INSERT INTO a VALUES {_id:1}","ROLLBACK","SELECT COUNT(*) FROM a"}) l.Add(s+" => "+X(s)); });
  T.Case("mixed sql/api trans", l => { using var db = Open(T.File()); l.Add(T.Do(()=>db.BeginTrans())); db.Execute("INSERT INTO a VALUES {_id:1}"); db.GetCollection("a").Insert(new BsonDocument{["_id"]=2}); l.Add(T.Do(()=>db.Execute("COMMIT").ToList())); l.Add(T.Do(()=>db.GetCollection("a").Count())); });
  T.Case("filestorage in trans", l => { using var db = Open(T.File()); db.BeginTrans(); db.FileStorage.Upload("x","x.bin",new MemoryStream(new byte[700000])); l.Add(T.Do(()=>db.FileStorage.FindById("x").Length)); db.Rollback(); l.Add(T.Do(()=>db.FileStorage.Exists("x"))); db.BeginTrans(); db.FileStorage.Upload("x","x.bin",new MemoryStream(new byte[700000])); db.Commit(); l.Add(T.Do(()=>{ using var m=new MemoryStream(); db.FileStorage.Download("x",m); return m.Length;})); });
  T.Case("repository", l => { using var r = new LiteRepository($"Filename={T.File()};Connection={mode}"); r.Database.BeginTrans(); r.Insert(O(1)); r.Upsert(O(2)); r.Insert<Order>(new List<Order>{O(3)}); l.Add(T.Do(()=>r.Query<Order>().ToList().Count)); r.Database.Rollback(); l.Add(T.Do(()=>r.Query<Order>().ToList().Count)); });
  T.Case("foreign thread commit", l => { using var db = Open(T.File()); var a = db.GetCollection<Order>("a"); db.BeginTrans(); a.Insert(O(1)); T.On(()=>l.Add(T.Do(()=>db.Commit()))); T.On(()=>l.Add(T.Do(()=>db.Rollback()))); l.Add(T.Do(()=>db.Commit())); l.Add(T.Do(()=>a.Count())); });
  T.Case("dispose with open trans", l => { var f=T.File(); var db = Open(f); var a = db.GetCollection<Order>("a"); a.Insert(O(1)); db.BeginTrans(); a.Insert(O(2)); l.Add(T.Do(()=>{db.Dispose();return 1;})); l.Add(T.Do(()=>{db.Dispose();return 1;})); l.Add(T.Do(()=>a.Count())); l.Add(T.Do(()=>db.Commit())); l.Add(T.Do(()=>db.Rollback())); l.Add(T.Do(()=>db.BeginTrans())); using var d2=Open(f); l.Add(T.Do(()=>d2.GetCollection("a").Count())); });
  T.Case("readonly", l => { var f=T.File(); using (var d=Open(f)) d.GetCollection<Order>("a").Insert(O(1)); using var db=new LiteDatabase($"Filename={f};Connection={mode};ReadOnly=true"); var a=db.GetCollection<Order>("a"); l.Add(T.Do(()=>db.BeginTrans())); l.Add(T.Do(()=>a.Count())); l.Add(T.Do(()=>db.Commit())); });
 }
 public static void Engines() {
  foreach (var own in new[]{true,false}) foreach (var kind in new[]{"plain","fwd"}) T.Case($"engine {kind} disposeOnClose={own}", l => {
   ILiteEngine e = new LiteEngine(T.File()); if (kind=="fwd") e=new Fwd(e); var db=new LiteDatabase(e, disposeOnClose: own); var a=db.GetCollection<Order>("a");
   l.Add(T.Do(()=>db.BeginTrans())); a.Insert(O(1)); l.Add(T.Do(()=>e.Commit())); l.Add(T.Do(()=>a.Count())); e.BeginTrans(); a.Insert(O(2)); l.Add(T.Do(()=>db.Rollback()));
   var en=a.FindAll().GetEnumerator(); en.MoveNext(); en.Dispose();
   db.Dispose(); l.Add("after dispose:"); l.Add(T.Do(()=>a.Count())); l.Add(T.Do(()=>db.GetCollectionNames())); l.Add(T.Do(()=>{db.UserVersion=1;return db.UserVersion;})); l.Add(T.Do(()=>db.Execute("SELECT $ FROM a").ToList())); l.Add(T.Do(()=>{ using var d2=new LiteDatabase(e,disposeOnClose:false); return d2.GetCollection("a").Count(); })); try{e.Dispose();}catch(Exception x){l.Add(T.Ex(x));} });
  T.Case("memory", l => { using var db=new LiteDatabase(":memory:"); var a=db.GetCollection<Order>("a"); db.BeginTrans(); a.Insert(O(1)); l.Add(T.Do(()=>db.Rollback())); l.Add(T.Do(()=>a.Count())); });
  T.Case("stream", l => { var ms=new MemoryStream(); using (var db=new LiteDatabase(ms)) { var a=db.GetCollection<Order>("a"); db.BeginTrans(); a.Insert(O(1)); l.Add(T.Do(()=>db.Commit())); } l.Add(T.Do(()=>{ using var db=new LiteDatabase(ms); return db.GetCollection("a").Count(); })); });
 }
}
public static class P { public static int Main(string[] args) { Directory.CreateDirectory(T.Dir); try { if (args.Length>0) { P2.Run(); return 0; } if (args.Length>0) { P2.Run(); return 0; }
  foreach (var m in new[]{"Direct","Shared"}) { Console.WriteLine($"#### legacy {m}"); Legacy.Run(m); } Console.WriteLine("#### engines"); Legacy.Engines();
#if !V5
  Handles.Run();
#endif
 } finally { try { Directory.Delete(T.Dir, true); } catch {} } return 0; } }
