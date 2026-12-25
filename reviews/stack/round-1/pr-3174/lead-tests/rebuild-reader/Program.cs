using System; using System.Collections.Generic; using System.Diagnostics; using System.Threading; using LiteDB; using LiteDB.Engine;
// "rebuild <file>": open Shared, Rebuild, dispose, pause 100 ms, for 15 s. "read <file>": open Shared, count, dispose, for 15 s.
var file = args[1]; var cs = $"filename={file};connection=shared"; var clock = Stopwatch.StartNew(); var seen = new SortedDictionary<string, int>(); var ok = 0; var wrong = 0;
if (args[0] == "seed") { using var db = new LiteDatabase(cs); for (var i = 0; i < 2000; i++) { if (i == 0) db.BeginTrans(); db.GetCollection("x").Insert(new BsonDocument { ["_id"] = i, ["t"] = new string('a', 500) }); } db.Commit(); return; }
while (clock.Elapsed < TimeSpan.FromSeconds(15)) {
  try { using var db = new LiteDatabase(cs); if (args[0] == "rebuild") db.Rebuild(new RebuildOptions()); else if (db.GetCollection("x").Count() != 2000) wrong++; ok++; }
  catch (Exception e) { var k = e.GetType().Name + ": " + e.Message.Split('\n')[0].Replace(file, "<file>"); seen[k] = seen.GetValueOrDefault(k) + 1; }
  Thread.Sleep(args[0] == "rebuild" ? 100 : 1);
}
Console.WriteLine($"{args[0]}: ok {ok}, wrong {wrong}"); foreach (var p in seen) Console.WriteLine($"   {p.Value} x {p.Key}");
