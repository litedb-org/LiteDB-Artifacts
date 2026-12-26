using System; using System.IO; using System.Linq; using System.Collections.Generic;
using LiteDB;
foreach (var op in new[]{"delete","deleteall","deletemany","update","input"}) foreach (var scan in new[]{"pk","range","v","vrange"})
{
  var f = Path.GetTempFileName(); File.Delete(f);
  var seen = new List<int>(); string err=null, commit=null, after=null;
  try {
  using (var db = new LiteDatabase(f)) {
    db.GetCollection("a").EnsureIndex("v");
    db.GetCollection("a").Insert(Enumerable.Range(1, 200).Select(x => new BsonDocument { ["_id"] = x, ["v"] = x, ["p"] = new string('x', 200) }));
    db.GetCollection("keep").Insert(new BsonDocument { ["_id"] = 1 });
    db.BeginTrans(); var rows = db.GetCollection("a");
    rows.Insert(new BsonDocument { ["_id"] = 1000, ["v"] = 1000 });
    IEnumerable<BsonDocument> Q() => scan == "pk" ? rows.FindAll() : scan == "range" ? rows.Find("_id >= 1") : scan == "v" ? rows.Find(Query.All("v")) : rows.Find("v >= 1");
    try {
      if (op=="input") rows.Update(Q().Select(d => { var id = d["_id"].AsInt32; seen.Add(id); return new BsonDocument { ["_id"] = id + 1, ["v"] = -id }; }).Take(500));
      else foreach (var d in Q()) { var id = d["_id"].AsInt32; seen.Add(id); if (seen.Count>1000) throw new Exception("endless"); if (id>=100) continue;
        if (op=="delete") rows.Delete(id+1); else if (op=="deletemany") rows.DeleteMany("_id > "+id+" AND _id <= "+(id+3)); else if (op=="deleteall") { if (id==5) rows.DeleteAll(); }
        else rows.Update(new BsonDocument { ["_id"] = id + 1, ["v"] = 5000 + id }); }
    } catch(Exception e){err=e.GetType().Name+" "+e.Message;}
    try{commit=db.Commit().ToString();}catch(Exception e){commit=e.Message;}
    try{after=db.GetCollection("keep").Count().ToString();}catch(Exception e){after=e.Message;}
  } } catch(Exception e){after+=" dispose:"+e.Message;}
  Console.WriteLine($"{op}/{scan} seen={seen.Count} err={err} commit={commit} after={after} flag={File.ReadAllBytes(f)[191]}");
}
