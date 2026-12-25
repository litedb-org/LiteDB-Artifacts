using System; using System.Collections.Generic; using System.Linq; using LiteDB;
public static class Small {
  public static BsonDocument R(int i)=>new BsonDocument{["_id"]=i,["s"]=Common.Strs[i%Common.Strs.Length],["n"]=i*0.5,["u"]="u"+i,["tags"]=new BsonArray("t"+i%3,"T"+i%3,i),["pad"]=new string('p',i%7==0?9000:100)};
  public static void Build(LiteDatabase db, Action beforeLog, int n=40) {
    var a=db.GetCollection("a"); a.EnsureIndex("s","$.s"); a.EnsureIndex("u","$.u",true); a.EnsureIndex("low","LOWER($.s)"); a.EnsureIndex("tags","$.tags[*]"); a.EnsureIndex("doc","{x:$.n,y:$.s}");
    a.Insert(Enumerable.Range(1,n).Select(R)); var b=db.GetCollection("b"); b.Insert(Enumerable.Range(1,10).Select(i=>new BsonDocument{["_id"]="k"+Common.Strs[i+20]+i,["v"]=i}));
    db.GetCollection("dropme").Insert(Enumerable.Range(1,50).Select(R)); db.DropCollection("dropme");
    beforeLog?.Invoke(); if(beforeLog==null) return;
    a.Insert(Enumerable.Range(1001,n).Select(R)); a.DeleteMany("_id < 5"); a.UpdateMany("{n: 7.5}","_id > 1010"); db.GetCollection("c").Insert(new BsonDocument{["_id"]=1}); db.UserVersion=9;
  }
  // returns canonical content; throws on inconsistency between index and scan
  public static string Check(LiteDatabase db) {
    var o=new List<string>(); foreach(var n in db.GetCollectionNames().OrderBy(x=>x,StringComparer.Ordinal)) { var l=db.GetCollection(n).FindAll().Select(d=>JsonSerializer.Serialize(d)).OrderBy(x=>x,StringComparer.Ordinal).ToList(); if(l.Count>0) o.Add(n+":"+string.Join("|",l)); }
    var a=db.GetCollection("a"); if(db.CollectionExists("a")) foreach(var d in a.FindAll().ToList()) { 
      if(a.FindById(d["_id"])==null) throw new Exception("lost by id "+d["_id"]); 
      if(!a.Find(Query.EQ("s",d["s"])).Any(x=>x["_id"]==d["_id"])) throw new Exception("lost by s "+d["_id"]);
      if(a.Find(Query.EQ("u",d["u"])).Count()!=1) throw new Exception("lost by u "+d["_id"]);
      if(!a.Find(BsonExpression.Create("LOWER($.s) = @0",BsonExpression.Create("LOWER($.s)").ExecuteScalar(d))).Any(x=>x["_id"]==d["_id"])) throw new Exception("lost by low "+d["_id"]);
      if(!a.Find(BsonExpression.Create("$.tags[*] ANY = @0",d["tags"][2])).Any(x=>x["_id"]==d["_id"])) throw new Exception("lost by tags "+d["_id"]); }
    o.Add("uv"+db.UserVersion); return string.Join("\n",o); }
}
