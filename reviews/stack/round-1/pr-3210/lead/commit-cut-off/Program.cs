using LiteDB; using LiteDB.Engine;
var tally = new SortedDictionary<string,int>(); int lost = 0;
for (var round = 0; round < 120; round++)
{
    var path = Path.Combine(Path.GetTempPath(), "cut-" + Guid.NewGuid().ToString("n") + ".db");
    var db = new LiteDatabase(path); db.GetCollection("a").Insert(new BsonDocument { ["_id"] = 0 });
    int ok = 0, tried = 0; Exception? error = null; var explicitTx = round % 2 == 1;
    var t = new Thread(() => { try { while (true) { tried++;
        if (explicitTx) db.BeginTrans();
        db.GetCollection("a").Insert(new BsonDocument { ["_id"] = tried });
        if (explicitTx) db.Commit();
        ok = tried; } } catch (Exception e) { error = e; } });
    t.Start(); Thread.Sleep(5 + round % 5); db.Dispose(); t.Join();
    bool saved; using (var again = new LiteDatabase(path)) { saved = again.GetCollection("a").Exists(Query.EQ("_id", tried)); if (again.GetCollection("a").Count(Query.LTE("_id", ok)) != ok + 1) lost++; }
    foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileNameWithoutExtension(path) + "*")) File.Delete(f);
    var inner = error!.InnerException is LiteException l ? $" (inner LiteException {l.ErrorCode})" : error.InnerException == null ? "" : $" (inner {error.InnerException.GetType().Name})";
    var where = (error.InnerException?.StackTrace ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Contains("FlushCommitGroup") || x.Contains("EnsureDurable")).Select(x => x.Split('(')[0].Split('.').Last()).FirstOrDefault();
    var key = $"{(explicitTx ? "BeginTrans" : "autocommit")}: {error.GetType().Name}{(error is LiteException e2 ? " " + e2.ErrorCode : "")} \"{error.Message.Split('.')[0]}\"{inner} at {where}, saved={saved}";
    tally[key] = tally.GetValueOrDefault(key) + 1;
}
Console.WriteLine($"{args[0]}: acknowledged writes lost in {lost} rounds"); foreach (var p in tally) Console.WriteLine($"  {p.Value,3} x {p.Key}");
