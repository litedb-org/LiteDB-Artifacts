using System;
using System.IO;
using System.Linq;
using LiteDB;
public sealed class Payload { public int Id {get;set;} public string Name {get;set;} }
public static class Program
{
 public static void Main(string[] args)
 {
  var mapper = new BsonMapper();
  using var db = new LiteDatabase(new MemoryStream(), mapper);
  var col = db.GetCollection("docs");
  col.Insert(new BsonDocument { ["_id"] = 1, ["Name"] = "Ada" });
  try { var row = col.Query().Select(x => (Payload)(object)x).First(); Console.WriteLine("projection="+row.Id+":"+row.Name); } catch(Exception e) {Console.WriteLine("projection error="+e);}
  mapper.RegisterType<int>(v => v * 10, v => v.AsInt32 / 10);
  var values = new System.Collections.Generic.List<int> { 2 };
  col.Insert(new BsonDocument { ["_id"] = 2, ["n"] = 20 });
  Console.WriteLine("native-converter-match="+col.Count(x => values.Contains(x["n"].AsInt32)));
  mapper.RegisterType<string>(v => "encoded:"+v, v=> v.AsString.Substring(8));
  db.FileStorage.Upload("key", "a.txt", new MemoryStream(new byte[]{1,2}));
  var file = db.FileStorage.FindById("key");
  Console.WriteLine("filename="+file.Filename);
  Console.WriteLine("stored="+db.GetCollection("_files").FindAll().Single().ToString());
#if REFLECTION_COMPARE
  Console.WriteLine("reflected="+mapper.ToDocument(file).ToString());
#endif
 }
}
