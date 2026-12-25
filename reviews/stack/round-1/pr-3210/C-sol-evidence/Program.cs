using LiteDB;
foreach (var mode in new[] { "Direct", "Shared" })
{
    var file = Path.Combine(Path.GetTempPath(), "review3210c-legacy-" + Guid.NewGuid() + ".db");
    try
    {
        using (var db = new LiteDatabase($"Filename={file};Connection={mode}"))
        {
            var rows = db.GetCollection("rows");
            if (!db.BeginTrans()) throw new Exception("begin");
            rows.Insert(new BsonDocument { ["_id"] = 1 });
            if (!db.Rollback() || rows.Count() != 0) throw new Exception("rollback");
            if (!db.BeginTrans()) throw new Exception("begin 2");
            rows.Insert(new BsonDocument { ["_id"] = 2 });
            if (!db.Commit() || rows.Count() != 1) throw new Exception("commit");
            foreach (var system in new[] { "$dump", "$indexes", "$transactions", "$snapshots", "$page_list" })
                using (var result = db.Execute("select $ from " + system)) while (result.Read()) { }
        }
        using (var db = new LiteDatabase($"Filename={file};Connection={mode};ReadOnly=true"))
        {
            if (!db.BeginTrans() || db.GetCollection("rows").Count() != 1 || !db.Commit()) throw new Exception("read-only commit");
            if (!db.BeginTrans() || !db.Rollback()) throw new Exception("read-only rollback");
        }
        Console.WriteLine(mode + ": transactions, system collections, read-only transactions PASS");
    }
    finally { foreach (var path in Directory.GetFiles(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "*")) File.Delete(path); }
}
using (var data = new MemoryStream())
{
    using (var db = new LiteDatabase(data)) db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 });
    if (!data.CanRead) throw new Exception("caller stream closed");
    using (var db = new LiteDatabase(data)) if (db.GetCollection("rows").Count() != 1) throw new Exception("caller stream reopen");
}
Console.WriteLine("Caller stream ownership/reopen PASS");
