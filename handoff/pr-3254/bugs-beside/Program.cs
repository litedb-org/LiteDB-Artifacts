// Shows bugs found beside litedb-org/LiteDB#3254. Run: dotnet run -c Release -p:LiteDBRepo=/path/to/LiteDB
// Each line says whether the engine is still usable afterwards.
using LiteDB;
using LiteDB.Engine;

Run("1 many new collections in one transaction", db =>
{
    db.BeginTrans();
    for (var i = 0; i < 400; i++) db.GetCollection("collection_with_a_long_name_" + i).Insert(new BsonDocument { ["_id"] = 1 });
    db.Commit();
});
foreach (var variant in new[] { "plain", "insert after the drop", "create the index again", "index made in the same transaction", "small transaction" })
{
    Run("2a DropIndex beside an open query over that index, " + variant, db =>
    {
        var c = Fill(db);
        db.BeginTrans();
        if (variant.StartsWith("index made")) { c.DropIndex("x"); c.EnsureIndex("x"); }
        var read = 0;
        using (var rows = c.Find(Query.GT("x", 0)).GetEnumerator())
        {
            rows.MoveNext();
            c.DropIndex("x");
            if (variant.StartsWith("insert")) for (var i = 6000; i < 9000; i++) c.Insert(new BsonDocument { ["_id"] = i, ["x"] = i, ["y"] = new string('y', 500) });
            if (variant.StartsWith("create")) c.EnsureIndex("x", "$.y");
            read = 1;
            while (rows.MoveNext()) read++;
        }
        Console.WriteLine("   rows read: " + read + " of 5000");
        db.Commit();
    }, pages: variant.StartsWith("small") ? 10 : 0);
}
Run("2b delete ahead of an open query over an index (fixed on dev by #3248)", db =>
{
    var c = Fill(db);
    db.BeginTrans();
    foreach (var row in c.Find(Query.GT("x", 0))) c.Delete(row["_id"].AsInt32 + 1);
    db.Commit();
});
Run("3 file replaced between the first reads of a transaction", db =>
{
    db.FileStorage.Upload("f", "old.bin", new MemoryStream(Enumerable.Repeat((byte)1, 1000).ToArray()));
    db.BeginTrans();
    var info = db.FileStorage.FindById("f");
    Task.Run(() => db.FileStorage.Upload("f", "new.bin", new MemoryStream(Enumerable.Repeat((byte)2, 1000).ToArray()))).Wait();
    var content = new MemoryStream();
    try { db.FileStorage.OpenRead("f").CopyTo(content); Console.WriteLine($"   record: {info.Filename}, first byte of the content: {content.ToArray()[0]} (1 is old, 2 is new)"); }
    finally { db.Commit(); }
});
Run("4 I/O error of the caller's TempStream during a sort", db =>
{
    var c = db.GetCollection("t");
    c.Insert(Enumerable.Range(0, 60000).Select(i => new BsonDocument { ["_id"] = i, ["t"] = new string((char)('a' + i % 26), 200) + i }));
    c.Find(Query.All("t")).Count();
}, new FailingStream());

ILiteCollection<BsonDocument> Fill(LiteDatabase db)
{
    var c = db.GetCollection("t");
    c.Insert(Enumerable.Range(1, 5000).Select(i => new BsonDocument { ["_id"] = i, ["x"] = i }));
    c.EnsureIndex("x");
    return c;
}

void Run(string name, Action<LiteDatabase> action, Stream? temp = null, int pages = 0)
{
    var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
    var error = "no error"; var after = "usable";
    try
    {
        using var db = new LiteDatabase(new LiteEngine(new EngineSettings { Filename = file, TempStream = temp }));
        if (pages > 0) db.Pragma("CHECKPOINT", pages);
        db.GetCollection("ok").Insert(new BsonDocument { ["_id"] = 1 });
        try { action(db); } catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
        try { db.GetCollection("ok").Count(); db.GetCollection("ok").Insert(new BsonDocument { ["_id"] = 2 }); }
        catch (Exception ex) { after = "STOPPED (" + ex.Message + ")"; }
    }
    catch (Exception ex) { after += ", close failed: " + ex.Message; }
    Console.WriteLine($"{name}\n   error: {error}\n   engine: {after}");
    File.Delete(file);
}

class FailingStream : MemoryStream
{
    public override void Write(byte[] buffer, int offset, int count) => throw new IOException("of the caller");
    public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("of the caller");
}
