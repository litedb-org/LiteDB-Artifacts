using LiteDB;
// walleft <conn>: one connection writes on a thread, the connection is disposed, then the WAL and a copy of the bare .db are checked.
// alive = the writing thread still runs at Dispose (control), ended = it has returned.
foreach (var conn in args) foreach (var ended in new[] { false, true }) foreach (var pause in new[] { 0, 50 })
{
    int left = 0, missing = 0, runs = 20;
    for (var r = 0; r < runs; r++)
    {
        var dir = Directory.CreateTempSubdirectory("dwal").FullName; var file = Path.Combine(dir, "t.db"); var log = Path.Combine(dir, "t-log.db");
        var db = new LiteDatabase("filename=" + file + ";" + conn);
        var wrote = new ManualResetEventSlim(); var end = new ManualResetEventSlim();
        var t = new Thread(() => { for (var i = 0; i < 10; i++) db.GetCollection("a").Insert(new BsonDocument { ["p"] = new string('x', 300) }); wrote.Set(); if (!ended) end.Wait(); });
        t.Start(); wrote.Wait(); if (ended) t.Join();
        Thread.Sleep(pause);
        db.Dispose(); end.Set(); t.Join();
        if (!conn.Contains("linger=0")) LiteDatabase.ReleaseIdle(file);
        if (File.Exists(log) && new FileInfo(log).Length > 0) left++;
        var copy = Path.Combine(dir, "copy.db"); File.Copy(file, copy);
        using (var c = new LiteDatabase(copy)) if (c.GetCollection("a").Count() != 10) missing++;
        Directory.Delete(dir, true);
    }
    Console.WriteLine($"{conn} | writer thread {(ended ? "ended" : "alive")} | pause {pause} ms | WAL left {left}/{runs} | bare copy incomplete {missing}/{runs}");
}
