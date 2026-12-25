using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Threading; using System.Threading.Tasks; using LiteDB;
foreach (var how in new[]{"one commit","50 commits","50 commits, query beside"}) {
 var ms = new MemoryStream(); var db = new LiteDatabase(ms);
 db.GetCollection("a").Insert(Enumerable.Range(1,2000).Select(i=>new BsonDocument{["_id"]=i,["x"]=new string('x',500)}));
 db.GetCollection("b").Insert(new BsonDocument{["_id"]=0});
 db.Checkpoint();
 using var inside=new ManualResetEventSlim(); using var go=new ManualResetEventSlim();
 IEnumerable<BsonDocument> Lazy(){ yield return new BsonDocument{["_id"]=1}; inside.Set(); go.Wait(3000); yield return new BsonDocument{["_id"]=2}; }
 bool query = how.EndsWith("beside");
 string err=null;
 var t=Task.Factory.StartNew(()=>{ try {
   if(!query) db.GetCollection("c").Insert(Lazy());
   else while(true){ foreach(var d in db.GetCollection("a").Query().Where("LENGTH(x) > 1").ToList()){} inside.Set(); }
 } catch(Exception e){err=e.GetType().Name+": "+e.Message;} },TaskCreationOptions.LongRunning);
 inside.Wait();
 int n = how=="one commit"?1:50;
 for(int i=1;i<=n;i++) db.GetCollection("b").Insert(new BsonDocument{["_id"]=i,["v"]="new"});
 var before=db.GetCollection("b").Count();
 var dt=Task.Run(()=>{ try{db.Dispose();return "ok";}catch(Exception e){return e.GetType().Name+": "+e.Message;} });
 if(!dt.Wait(1000)) { go.Set(); dt.Wait(); }
 go.Set(); t.Wait(5000);
 try { using var next=new LiteDatabase(new MemoryStream(ms.ToArray(),0,(int)ms.Length,true,true)); Console.WriteLine($"{how}: Dispose {dt.Result}; before {before}, after reopen {next.GetCollection("b").Count()}; call: {err}"); }
 catch(Exception e){ Console.WriteLine($"{how}: Dispose {dt.Result}; before {before}, REOPEN FAILED {e.GetType().Name}: {e.Message}; call: {err}"); }
}
