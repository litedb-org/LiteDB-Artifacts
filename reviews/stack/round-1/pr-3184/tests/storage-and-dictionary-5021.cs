// Run once against the LiteDB 5.0.21 package and once against the top of the stack.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using LiteDB;
void T(string n, Func<object> f) { try { Console.WriteLine(n + ": " + f()); } catch (Exception e) { Console.WriteLine(n + ": THROWS " + e.GetType().Name + " " + e.Message.Split('\n')[0]); } }
Console.WriteLine("== " + typeof(LiteDatabase).Assembly.Location);
using (var db = new LiteDatabase(new MemoryStream(), new BsonMapper()))
{
    var fs = db.GetStorage<Key>();
    var id = new Key { Tenant = 1, Name = "a" };
    fs.Upload(id, "a", new MemoryStream(new byte[] { 1 })); fs.Upload(new Key { Tenant = 2, Name = "b" }, "b", new MemoryStream(new byte[] { 1 }));
    T("Find member of id", () => fs.Find(f => f.Id.Tenant == 1).Count());
    T("Find id == captured", () => fs.Find(f => f.Id == id).Count());
    T("Find string", () => fs.Find("_id.Tenant = 1").Count());
}
using (var db = new LiteDatabase(new MemoryStream(), new BsonMapper()))
{
    T("ordinary dictionary a/A", () => { db.GetCollection<Bag>("c").Insert(new Bag { Id = 1, Data = new() { ["a"] = 1, ["A"] = 2 } }); return db.GetCollection("c").FindAll().First(); });
}
using (var db = new LiteDatabase(new MemoryStream(), new BsonMapper()))
{
    var m = new BsonMapper(); m.RegisterType<string>(v => "encoded:" + v, v => v.AsString.Substring(8));
    using var d = new LiteDatabase(new MemoryStream(), m);
    d.GetCollection("_files").Insert(new BsonDocument { ["_id"] = "encoded:k", ["filename"] = "encoded:a.txt", ["mimeType"] = "encoded:text/plain", ["length"] = 0L, ["chunks"] = 0, ["uploadDate"] = DateTime.UtcNow, ["metadata"] = new BsonDocument() });
    T("filename written by 5.0.21 with a string converter", () => d.FileStorage.FindById("k").Filename);
}
var x = new BsonDocument { ["_id"] = 1L, ["n"] = 5L }; var y = new BsonDocument { ["_id"] = 1m, ["n"] = 5.0 };
Console.WriteLine("documents with other number types are Equal: " + x.Equals(y));
public class Key { public int Tenant { get; set; } public string Name { get; set; } }
public class Bag { public int Id { get; set; } public Dictionary<string, object> Data { get; set; } }
