// Writes the 5.0.21 file: writer <file>
using LiteDB;
File.Delete(args[0]);
using var db = new LiteDatabase(args[0]);
var c = db.GetCollection("d");
c.Insert(Enumerable.Range(1, 1500).Select(i => new BsonDocument { ["_id"] = i, ["Name"] = "name" + i, ["Text"] = new string('x', 150) }));
c.EnsureIndex("k", "KEYS($)");
c.EnsureIndex("u", "UPPER($.Name)");
db.Checkpoint();
