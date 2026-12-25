using System; using System.IO; using System.Threading; using LiteDB;
// Copies .db, waits for the linger interval to end, then copies -log if it exists.
foreach (var durable in new[] { true, false }) foreach (var linger in new[] { 1000, 0 })
{
    var dir = Path.Combine(Path.GetTempPath(), "lead-copy-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    var file = Path.Combine(dir, "a.db"); var log = Path.Combine(dir, "a-log.db"); var copy = Path.Combine(dir, "b.db");
    using (var db = new LiteDatabase($"filename={file};connection=shared;durable commits={durable};shared linger={linger}"))
        db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 });
    var before = File.Exists(log) ? new FileInfo(log).Length : -1;
    File.Copy(file, copy); Thread.Sleep(1500);
    var had = File.Exists(log); if (had) File.Copy(log, Path.Combine(dir, "b-log.db"));
    using (var saved = new LiteDatabase(copy)) Console.WriteLine($"durable={durable} linger={linger}: log at Dispose {before}, at copy {had}; rows in the copy {saved.GetCollection("rows").Count()} of 1");
    LiteDatabase.ReleaseAllIdle(); Directory.Delete(dir, true);
}
