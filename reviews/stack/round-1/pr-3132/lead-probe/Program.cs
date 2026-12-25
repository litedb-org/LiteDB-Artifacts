using System; using System.IO; using LiteDB;
class P { static int Main(string[] a) {
  try { switch (a[0]) {
    case "write": using (var db = new LiteDatabase($"Filename={a[1]};Connection=shared" + (a.Length>2?";"+a[2]:""))) { db.GetCollection("c").Insert(new BsonDocument{["x"]=1}); Console.WriteLine("count " + db.GetCollection("c").Count()); } break;
  } LiteDatabase.ReleaseAllIdle(); return 0; } catch (Exception e) { Console.WriteLine("ERR " + e.GetType().Name + ": " + e.Message); return 1; } } }
