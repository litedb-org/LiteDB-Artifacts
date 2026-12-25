using System; using System.IO; using System.Linq; using System.Collections.Generic; using System.Threading; using LiteDB; using LiteDB.Engine;
public static class P2 {
 public static void Run() {
  foreach (var x in new[]{"Direct","Shared",
#if !V5
   "Shared;Shared One File=true","Shared;Shared One File=false",
#endif
  }) {
   string f=T.File(); LiteDatabase Open() { var d=new LiteDatabase($"Filename={f};Connection={x}"); d.Timeout=TimeSpan.FromSeconds(2); return d; }
   T.Case("order "+x, l=>{ for (int k=0;k<4;k++) { using var d=new LiteDatabase($"Filename={T.File()};Connection={x}"); var c=d.GetCollection("o"); c.Insert(Enumerable.Range(1,20).Select(i=>new BsonDocument{["_id"]=i,["Age"]=i%7})); c.EnsureIndex("Age"); l.Add(T.Do(()=>c.Find("Age=1").Select(q=>q["_id"]))); } });
   if (x=="Direct") continue;
   T.Case("legacy trans, reads elsewhere "+x, l=>{ using var a=Open(); using var b=Open(); a.GetCollection("o").Insert(new BsonDocument{["_id"]=1}); b.GetCollection("o").Count(); a.BeginTrans(); a.GetCollection("o").Insert(new BsonDocument{["_id"]=2});
     l.Add("same thread same db "+T.Do(()=>a.GetCollection("o").Count())); var t=new Thread(()=>{ l.Add("other thread same db "+T.Do(()=>a.GetCollection("o").Count())); l.Add("other thread peer "+T.Do(()=>b.GetCollection("o").Count())); }){IsBackground=true}; t.Start(); if(!t.Join(6000)) l.Add("BLOCKED>6s"); a.Commit(); t.Join(5000); });
#if !V5
   T.Case("handle, reads elsewhere "+x, l=>{ using var a=Open(); using var b=Open(); b.GetCollection("o").Count(); using var tx=a.BeginTransaction(); l.Add("tx read "+tx.GetCollection("o").Count());
     void R(string w){ l.Add(w+" same db "+T.Do(()=>a.GetCollection("o").Count())); l.Add(w+" peer "+T.Do(()=>b.GetCollection("o").Count())); l.Add(w+" same db Timeout "+T.Do(()=>a.Timeout)); } R("same thread"); T.On(()=>R("other thread")); tx.Commit(); });
#endif
  }
#if !V5
  T.Case("original error lost", l=>{ using var db=new LiteDatabase(":memory:"); db.GetCollection("o").Insert(new BsonDocument{["_id"]=1}); 
   object Save(bool handle) { try { if (!handle) { db.BeginTrans(); try { db.GetCollection("o").Insert(new BsonDocument{["_id"]=1}); db.Commit(); } catch { db.Rollback(); throw; } } else { using var tx=db.BeginTransaction(); try { tx.GetCollection("o").Insert(new BsonDocument{["_id"]=1}); tx.Commit(); } catch { tx.Rollback(); throw; } } return "saved"; } catch (LiteException e) when (e.ErrorCode==LiteException.INDEX_DUPLICATE_KEY) { return "already exists"; } }
   l.Add("legacy: "+T.Do(()=>Save(false))); l.Add("handle: "+T.Do(()=>Save(true))); });
  T.Case("141 text same facade", l=>{ using var db=new LiteDatabase(T.File()); db.BeginTrans(); l.Add(T.Do(()=>db.BeginTransaction())); });
#endif
 }
}
