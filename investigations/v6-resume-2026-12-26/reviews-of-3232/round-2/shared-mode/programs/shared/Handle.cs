using System; using System.IO; using System.Linq; using System.Threading; using System.Threading.Tasks; using System.Diagnostics; using LiteDB;
static class Handle { internal static int Run() {
  foreach (var mode in new[]{"direct","shared"}) { var dir=Path.Combine(Path.GetTempPath(),"b-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    using var db=new LiteDatabase($"filename={dir}/x.db;connection={mode}"); db.Timeout=TimeSpan.FromSeconds(3); using var db2=new LiteDatabase($"filename={dir}/x.db;connection={mode}"); var c=db.GetCollection("c"); c.Insert(new BsonDocument{["_id"]=1}); c.Count(); Thread.Sleep(200);
    void T(string n, Action a){ var s=Stopwatch.StartNew(); string r="ok"; try{a();}catch(Exception e){r=e.GetType().Name+": "+e.Message;} Console.WriteLine($"{mode} {n}: {s.ElapsedMilliseconds}ms {r}"); }
    using (var tx=db.BeginTransaction()) { tx.GetCollection("c").Insert(new BsonDocument{["_id"]=2});
      T("same thread, same db, read",()=>c.Count()); T("other thread, same db, read",()=>Task.Run(()=>c.Count()).GetAwaiter().GetResult()); T("same thread, other db, read",()=>db2.GetCollection("c").Count()); T("same thread, same db, write",()=>c.Insert(new BsonDocument{["_id"]=3})); T("same thread, other db write",()=>db2.GetCollection("c").Insert(new BsonDocument{["_id"]=4})); tx.Commit(); }
    T("after",()=>Console.Write(c.Count()+" ")); }
  return 0; } }
