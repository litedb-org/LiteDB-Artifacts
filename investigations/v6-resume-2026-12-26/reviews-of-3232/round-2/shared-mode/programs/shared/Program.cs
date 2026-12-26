using System; using System.IO; using System.Linq; using System.Threading; using System.Collections.Generic; using System.Diagnostics;
using LiteDB;
static class P {
  internal static string Dir;
  static int Main(string[] a) {
    return a[0] switch { "parked" => Parked(a), "handle" => Handle.Run(), "stress" => Stress.Run(a), "child" => Stress.Child(a), "starve" or "starvepeer" => Starve.Run(a), _ => 2 };
  }
  // stale parked snapshot: durable commits off, owner thread exits inside a transaction
  static int Parked(string[] a) {
    foreach (var (durable, readBetween, trans) in new[]{(false,true,true),(false,false,true),(true,true,true),(false,true,false)}) {
      var dir = Path.Combine(Path.GetTempPath(), "b-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
      var cs = $"filename={dir}/x.db;connection=shared;durable commits={durable}";
      using var db = new LiteDatabase(cs);
      var c = db.GetCollection("c");
      var t = new Thread(() => {
        c.Insert(new BsonDocument{["_id"]=1});
        if (readBetween) c.FindAll().ToList();
        c.Insert(new BsonDocument{["_id"]=2});
        if (trans) { db.BeginTrans(); c.Insert(new BsonDocument{["_id"]=3}); }
      });
      t.Start(); t.Join();
      Thread.Sleep(500);
      var got = string.Join(",", c.FindAll().Select(d => d["_id"].AsInt32));
      using var other = new LiteDatabase(cs);
      var got2 = string.Join(",", other.GetCollection("c").FindAll().Select(d => d["_id"].AsInt32));
      Console.WriteLine($"durable={durable} readBetween={readBetween} abandonedTrans={trans}: same connection sees [{got}], other connection [{got2}], expected [1,2]");
    }
    return 0;
  }
}
