using System; using System.Collections.Generic; using System.IO; using System.Linq; using LiteDB.Engine; using Xunit; using Xunit.Abstractions;
namespace LiteDB.Internals { public class PCDet_Tests { readonly StringWriter O = new StringWriter();
 static EngineSettings S(Stream d, Stream l, string pw, int mode, bool durable = true) => new EngineSettings { DataStream = d, LogStream = l, Password = pw, CheckpointSyncs = mode, CheckpointSyncsExperimental = mode != 4, DurableCommits = durable };
 static LiteDatabase Db(Stream d, Stream l, string pw, int mode = 4) => new LiteDatabase(new LiteEngine(S(d, l, pw, mode)));
 static MemoryStream M(byte[] b) { var m = new MemoryStream(); m.Write(b, 0, b.Length); m.Position = 0; return m; }
 static string Try(byte[] a, byte[] b, string pw) { var d = M(a); var l = M(b); string res; try { using var db = Db(d, l, pw); res = "opens rows=" + string.Join(",", db.GetCollection("rows").FindAll().Select(x => x["_id"].AsInt32)); } catch (Exception ex) { res = "REFUSED " + ex.GetType().Name + " " + ex.Message.Substring(0, Math.Min(150, ex.Message.Length)) + (d.ToArray().SequenceEqual(a) && l.ToArray().SequenceEqual(b) ? " [unchanged]" : " [CHANGED]"); } return res; }
 [Fact] public void Det() { foreach (var pw in new[] { null, "x" }) {
   // T1 creation killed before its sync, next process commits, power loss before SyncCreatedHeader
   { var r = new Random(1); var c = new MemoryStream(); using (Db(c, new MemoryStream(), pw)) { } var bytes = c.ToArray(); var hidden = pw == null ? 0 : 8192;
     var data = new PC_Tests.Dev(bytes.Take(hidden).ToArray(), r); var log = new PC_Tests.Dev(new byte[0], r); data.Position = hidden; data.Write(bytes, hidden, bytes.Length - hidden);
     byte[] da = null, la = null; data.Kill = () => { if (da == null && log.Length > 8192) { da = data.D.ToArray(); la = log.ToArray(); } };
     using (var db = Db(data, log, pw)) { db.CheckpointSize = 0; db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 }); }
     if (da == null) O.WriteLine("T1 not reachable"); else O.WriteLine($"T1 pw={pw} data={da.Length} log={la.Length}: {Try(da, la, pw)}"); }
   // T3 mode 4: a checkpoint's data sync fails, only the first 4 KB of the header arrive; reopen (cache), commit, power loss
   foreach (var full in new[] { true, false }) foreach (var keep in new[] { 0, 1 }) { var r = new Random(1); var data = new PC_Tests.Dev(new byte[0], r); var log = new PC_Tests.Dev(new byte[0], r); var h = pw == null ? 0 : 2;
     using (var db = Db(data, log, pw)) { for (var i = 0; i < 150; i++) db.GetCollection("collection_with_a_long_name_" + i).Insert(new BsonDocument { ["_id"] = 1 }); db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 }); }
     data.FlushToDisk(); log.FlushToDisk();
     var acked = "1"; var step = "";
     try { using var db = Db(data, log, pw); db.CheckpointSize = 0; for (var i = 0; i < 9; i++) db.GetCollection("another_long_collection_name_" + i).Insert(new BsonDocument { ["_id"] = 1 }); db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 2 }); acked += ",2";
       data.Keep = p => p == h + keep; data.FailSyncAt = data.Syncs + 1; data.Heal = 1;
       if (full) db.Checkpoint(); else { using var q = db.GetCollection("collection_with_a_long_name_1").FindAll().GetEnumerator(); q.MoveNext(); System.Threading.Tasks.Task.Run(() => db.Checkpoint()).GetAwaiter().GetResult(); } } catch (Exception ex) { step = ex.GetType().Name + ":" + ex.Message; }
     data.FailSyncAt = -1; var before = Try(data.D.ToArray(), log.D.ToArray(), pw);
     using (var db = Db(data, log, pw)) { db.CheckpointSize = 0; db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 3 }); acked += ",3"; 
       O.WriteLine($"T3 pw={pw} full={full} keep={keep} ({step}) power loss before reopen: {before}; after reopen+commit acked={acked}: {Try(data.D.ToArray(), log.D.ToArray(), pw)}"); } }
   // T2 mode 2
   { var r = new Random(1); var data = new PC_Tests.Dev(new byte[0], r); var log = new PC_Tests.Dev(new byte[0], r);
     using (var db = Db(data, log, pw)) { db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 }); } data.FlushToDisk(); log.FlushToDisk();
     try { using var db = Db(data, log, pw, 4); db.CheckpointSize = 0; db.GetCollection("other").Insert(new BsonDocument { ["_id"] = 2 }); data.Keep = p => false; data.FailSyncAt = data.Syncs + 1; data.Heal = 1; db.Checkpoint(); } catch (Exception) { } data.FailSyncAt = -1;
     using (var db = Db(data, log, pw, 2)) { db.CheckpointSize = 0; db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 3 }); 
       var n = 0; var res = new List<string>(); log.Kill = () => { n++; var f = log.Dirty.Count; for (var s = 0; s < 40; s++) { var z = Try(data.Lose(r), log.Lose(r), pw); if (z.StartsWith("REF") || !z.Contains("3")) res.Add(z); } };
       db.Checkpoint(); log.Kill = null; O.WriteLine($"T2 pw={pw} power loss inside a 2-sync checkpoint, {n} points: bad={res.Count} {res.FirstOrDefault()}"); } } }
  File.WriteAllText(Environment.GetEnvironmentVariable("IOUT"), O.ToString()); }
} }
