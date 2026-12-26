using LiteDB;
foreach (var n in new[] { 100, 200, 400 })
{
    var f = Path.GetTempFileName(); File.Delete(f);
    var db = new LiteDatabase(f); var rows = db.GetCollection("rows"); rows.EnsureIndex("pos");
    rows.Insert(Enumerable.Range(1, n).Select(i => new BsonDocument { ["_id"] = i, ["pos"] = i }));
    db.BeginTrans(); rows.Update(new BsonDocument { ["_id"] = 1, ["pos"] = 1 });
    var seen = 0; string m = "ok";
    try { foreach (var d in rows.Query().OrderBy("pos").ToEnumerable()) { seen++; rows.UpdateMany("{ pos: pos + 100000 }", "pos >= 0"); } db.Commit(); } catch (Exception e) { m = e.Message; }
    try { db.GetCollection("keep").Insert(new BsonDocument()); m += " / alive"; } catch (Exception e) { m += " / dead: " + e.Message; }
    Console.WriteLine($"shift n={n} seen={seen} {m}");
}
foreach (var u in new[] { false, true })
{
    var f = Path.GetTempFileName(); File.Delete(f);
    var db = new LiteDatabase(f); var rows = db.GetCollection("rows"); rows.EnsureIndex("k", "k", u);
    rows.Insert(Enumerable.Range(1, 100).Select(i => new BsonDocument { ["_id"] = i, ["k"] = i }));
    db.BeginTrans(); rows.Update(new BsonDocument { ["_id"] = 100, ["k"] = 100 }); string m = "ok"; var n = 0;
    try { using var r = rows.Query().Where("k IN [1,2,3,4,5]").ExecuteReader(); r.Read(); n++; rows.DropIndex("k"); while (r.Read()) n++; } catch (Exception e) { m = e.Message; }
    try { db.Commit(); db.GetCollection("keep").Insert(new BsonDocument()); m += " / alive"; } catch (Exception e) { m += " / dead: " + e.Message; }
    Console.WriteLine($"drop unique={u} rows={n} {m}");
}
{
    var f = Path.GetTempFileName(); File.Delete(f);
    var db = new LiteDatabase(f); var rows = db.GetCollection("rows");
    rows.Insert(Enumerable.Range(1, 50).Select(i => new BsonDocument { ["_id"] = i, ["k"] = i })); var n = 0; string m = "ok";
    db.BeginTrans(); rows.Update(new BsonDocument { ["_id"] = 1, ["k"] = 1 });
    try { rows.Insert(rows.FindAll().Select(x => { if (++n > 200000) throw new Exception("endless, stopped by the test"); return new BsonDocument { ["_id"] = 1000 + n, ["k"] = x["k"] }; })); } catch (Exception e) { m = e.Message; }
    try { db.Rollback(); db.GetCollection("keep").Insert(new BsonDocument()); m += " / alive"; } catch (Exception e) { m += " / dead: " + e.Message; }
    Console.WriteLine($"copy into itself n={n} {m}");
}
foreach (var auto in new[] { "client auto id", "ObjectId" })
{
    var f = Path.GetTempFileName(); File.Delete(f);
    var db = new LiteDatabase(f); var rows = db.GetCollection("rows");
    rows.Insert(Enumerable.Range(1, 50).Select(i => new BsonDocument { ["k"] = i })); var n = 0; string m = "ok";
    try { rows.Insert(rows.FindAll().Select(x => { if (++n > 100000) throw new Exception("endless, stopped by the test"); x.Remove("_id"); return x; })); } catch (Exception e) { m = e.Message; }
    try { db.GetCollection("keep").Insert(new BsonDocument()); m += " / alive, rows " + db.GetCollection("rows").Count(); } catch (Exception e) { m += " / dead: " + e.Message; }
    Console.WriteLine($"duplicate all, no BeginTrans: n={n} {m}"); break;
}
