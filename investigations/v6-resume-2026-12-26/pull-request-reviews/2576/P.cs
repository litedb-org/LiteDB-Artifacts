using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Threading; using System.Threading.Tasks; using LiteDB; using LiteDB.Engine;
class Bad { public string S="x"; public override string ToString()=>throw new Exception("user ToString"); }
class D { public int Id {get;set;} public string N {get;set;} }
static class P {
 static string F(string n){ var f=Path.Combine(Path.GetTempPath(),"pr2576-"+n+"-"+Guid.NewGuid().ToString("N")+".db"); return f; }
 static BsonDocument Doc(int i)=>new BsonDocument{["_id"]=i,["v"]=new string('x',200)};
 static string Err(Action a){ try{a();return "ok";}catch(Exception e){return e.GetType().Name+": "+e.Message;} }
 static void Main(string[] a){
  switch(a[0]){
  case "alloc":{
    using var db=new LiteDatabase(F("alloc")); var c=db.GetCollection("c"); c.Insert(Enumerable.Range(1,20000).Select(Doc));
    db.Checkpoint();
    var rnd=new Random(1); var ids=Enumerable.Range(0,20000).Select(_=>(BsonValue)rnd.Next(1,20001)).ToArray();
    foreach(var i in ids) c.FindById(i);
    for(int r=0;r<3;r++){ var b=GC.GetAllocatedBytesForCurrentThread(); foreach(var i in ids) c.FindById(i); Console.WriteLine($"FindById bytes/op {(GC.GetAllocatedBytesForCurrentThread()-b)/(double)ids.Length:F1}"); }
    break;}
#if !L_base && !L_dev
  case "reenter-ok":{ // subscriber writes to the same db on the same thread
    var f=F("re"); using(var db=new LiteDatabase(f)){ int n=0;
    Action<LogEventArgs> s=e=>{ if(e.Message!=null&&e.Message.StartsWith(a[1])) db.GetCollection("logs").Insert(new BsonDocument{["_id"]=++n,["m"]=e.Message}); };
    Logging.LogCallback+=s; for(int i=1;i<=5;i++){int k=i; Console.WriteLine($"insert {k}: "+Err(()=>db.GetCollection("docs").Insert(Doc(k))));} Logging.LogCallback-=s;}
    using(var db=new LiteDatabase(f)) Console.WriteLine($"reopen docs={db.GetCollection("docs").Count()} logs={db.GetCollection("logs").Count()}");
    break;}
  case "reenter-fail":{ // nested write fails; dispatcher swallows it
    var f=F("rf"); using(var db=new LiteDatabase(f)){ db.GetCollection("logs").Insert(new BsonDocument{["_id"]=1}); string inner=null;
    Action<LogEventArgs> s=e=>{ if(e.Message!=null&&e.Message.StartsWith(a[1])) { inner=Err(()=>db.GetCollection("logs").Insert(new BsonDocument{["_id"]=1})); } };
    db.GetCollection("docs").Insert(Doc(100));
    Logging.LogCallback+=s; 
    for(int i=1;i<=3;i++){int k=i; Console.WriteLine($"docs insert {k}: "+Err(()=>db.GetCollection("docs").Insert(Doc(k)))+"   [subscriber: "+inner+"]");}
    Logging.LogCallback-=s;
    Console.WriteLine("same db afterwards docs: "+string.Join(",",db.GetCollection("docs").FindAll().Select(d=>d["_id"].ToString()))); 
    Console.WriteLine("later insert: "+Err(()=>db.GetCollection("docs").Insert(Doc(50))));}
    using(var db=new LiteDatabase(f)) Console.WriteLine($"reopen docs="+string.Join(",",db.GetCollection("docs").FindAll().Select(d=>d["_id"].ToString())));
    break;}
  case "deadlock":{ // sink runs on another thread, subscriber waits for it (bounded queue)
    var f=F("dl"); var db=new LiteDatabase(f); db.GetCollection("logs").Insert(Doc(1)); string where=null;
    Action<LogEventArgs> s=e=>{ if(e.Category!=a[1]) return; var t=new Thread(()=>{ db.GetCollection("logs").Insert(new BsonDocument{["m"]=e.Message}); }){IsBackground=true}; t.Start(); where=e.Category+": "+e.Message; if(!t.Join(int.Parse(a[2])*1000)) Console.WriteLine($"  sink still blocked after {a[2]}s, message '{where}'"); else Console.WriteLine($"  sink finished for '{where}'"); };
    Logging.LogCallback+=s; var sw=System.Diagnostics.Stopwatch.StartNew();
    Console.WriteLine("work: "+Err(()=>{ db.BeginTrans(); db.GetCollection("docs").Insert(Enumerable.Range(1,20000).Select(Doc)); db.Commit(); if(a[1]=="WAL") db.Checkpoint();})+$" after {sw.Elapsed.TotalSeconds:F1}s"); Environment.Exit(0);
    break;}
  case "loop":{ // background sink into the same db
    var db=new LiteDatabase(F("loop")); var logDb=a.Length>1?new LiteDatabase(F("looplog")):db; var q=new System.Collections.Concurrent.BlockingCollection<string>(); int sunk=0;
    Logging.LogCallback+=e=>q.Add(e.Message??e.Exception.Message);
    new Thread(()=>{ foreach(var m in q.GetConsumingEnumerable()){ logDb.GetCollection("logs").Insert(new BsonDocument{["m"]=m}); sunk++; } }){IsBackground=true}.Start();
    db.GetCollection("docs").Insert(Doc(1)); for(int i=1;i<=4;i++){Thread.Sleep(1000); Console.WriteLine($"{i}s after ONE insert: written={sunk} queued={q.Count}");} Environment.Exit(0); break;}
  case "errors":{
    var f=F("er"); var l=new List<LogEventArgs>(); using(var db=new LiteDatabase(f)){ Logging.LogCallback+=l.Add;
    void Show(string n,Action x){ l.Clear(); var r=Err(x); Console.WriteLine($"{n} => {r}"); foreach(var e in l) Console.WriteLine($"    [{e.Category}] Message={(e.Message??"<null>")} Ex={(e.Exception?.Message??"-")}"); }
    db.GetCollection("c").Insert(Doc(1));
    Show("duplicate key",()=>db.GetCollection("c").Insert(Doc(1)));
    Show("query failure",()=>db.GetCollection("c").Find("$.v = 1 / 0 OR SUBSTRING($.v, 500, 5) = 'a'").ToList());
    Show("literal in query",()=>db.Execute("SELECT $ FROM c WHERE email = 'jane@example.com'").ToList());
    Show("param in query",()=>db.GetCollection<D>("d").Find(x=>x.N=="secret-value").ToList());
    }
    var g=F("bad"); File.WriteAllBytes(g,new byte[8192].Select((_,i)=>i==0?(byte)1:(byte)0).ToArray()); l.Clear(); Console.WriteLine("bad open => "+Err(()=>new LiteDatabase(g))); foreach(var e in l) Console.WriteLine($"    [{e.Category}] Message={(e.Message??"<null>")} Ex={(e.Exception?.Message??"-")}");
    l.Clear(); using(var d1=new LiteDatabase(F("one"))) using(var d2=new LiteDatabase(F("two"))){ l.Clear(); d1.GetCollection("c").Insert(Doc(1)); d2.GetCollection("c").Insert(Doc(1)); Console.WriteLine("two databases:"); foreach(var e in l) Console.WriteLine($"    [{e.Category}] {e.Message}"); }
    break;}
  case "tostring":{ using var db=new LiteDatabase(F("ts")); var c=db.GetCollection<D>("d"); c.Insert(new D{Id=1,N="x"});
    var p=System.Linq.Expressions.Expression.Parameter(typeof(D),"x"); var bad=new Bad();
    System.Linq.Expressions.Expression<Func<D,bool>> ex=System.Linq.Expressions.Expression.Lambda<Func<D,bool>>(System.Linq.Expressions.Expression.Equal(System.Linq.Expressions.Expression.Property(p,"N"),System.Linq.Expressions.Expression.Field(System.Linq.Expressions.Expression.Constant(bad),"S")),p);
    Console.WriteLine("no subscriber: "+Err(()=>Console.Write(c.Find(ex).Count()+" "))); Logging.LogCallback+=_=>{}; Console.WriteLine("empty subscriber: "+Err(()=>Console.Write(c.Find(ex).Count()+" "))); break;}
  case "silentloss":{ // explicit transaction, failing nested write while a QUERY message is delivered
    var f=F("sl"); using(var db=new LiteDatabase(f)){ db.GetCollection("logs").Insert(new BsonDocument{["_id"]=1}); db.GetCollection("docs").Insert(Doc(100)); string inner=null;
    Action<LogEventArgs> s=e=>{ if(e.Category=="QUERY"){ inner=Err(()=>db.GetCollection("logs").Insert(new BsonDocument{["_id"]=1})); throw new Exception(inner);} };
    if(a[1]=="on") Logging.LogCallback+=s;
    Console.WriteLine("begin="+db.BeginTrans()); Console.WriteLine("insert 1: "+Err(()=>db.GetCollection("docs").Insert(Doc(1))));
    Console.WriteLine("read: "+Err(()=>Console.Write(db.GetCollection("docs").FindAll().Count()+" rows ")));
    Console.WriteLine("insert 2: "+Err(()=>db.GetCollection("docs").Insert(Doc(2)))); Console.WriteLine("commit: "+Err(()=>Console.Write(db.Commit()+" "))); Logging.LogCallback-=s; }
    using(var db=new LiteDatabase(f)) Console.WriteLine("reopen docs="+string.Join(",",db.GetCollection("docs").FindAll().Select(d=>d["_id"].ToString()))); break;}
  case "poollock":{ // subscriber waits on CACHE; sink's own messages ignored; unrelated reader measured
    var pf=F("pl"); using(var d0=new LiteDatabase(pf)){ d0.GetCollection("logs").Insert(Doc(1)); d0.GetCollection("other").Insert(Enumerable.Range(1,20000).Select(Doc)); } var db=new LiteDatabase(pf); int wait=a[1]=="forever"?-1:int.Parse(a[1])*1000; int main=Environment.CurrentManagedThreadId; bool sink=a[2]=="sink"; int hit=0;
    var inside=new ManualResetEventSlim();
    Action<LogEventArgs> s=e=>{ if(e.Category!="CACHE"||Environment.CurrentManagedThreadId!=main||Interlocked.Increment(ref hit)>1) return; inside.Set();
      if(sink){ var t=new Thread(()=>db.GetCollection("logs").Insert(new BsonDocument{["m"]=e.Message})){IsBackground=true}; t.Start(); Console.WriteLine("sink finished in time: "+t.Join(wait)); } else Thread.Sleep(wait); };
    Logging.LogCallback+=s; 
    var rd=new Thread(()=>{ inside.Wait(); var sw=System.Diagnostics.Stopwatch.StartNew(); var n=db.GetCollection("other").FindById(12345); Console.WriteLine($"unrelated FindById on another thread took {sw.ElapsedMilliseconds} ms"); }){IsBackground=true}; rd.Start();
    var w=System.Diagnostics.Stopwatch.StartNew(); db.BeginTrans(); db.GetCollection("docs").Insert(Enumerable.Range(1,20000).Select(Doc)); db.Commit(); Console.WriteLine($"work finished {w.Elapsed.TotalSeconds:F1}s"); rd.Join(5000); Environment.Exit(0); break;}
#endif
 }}}
