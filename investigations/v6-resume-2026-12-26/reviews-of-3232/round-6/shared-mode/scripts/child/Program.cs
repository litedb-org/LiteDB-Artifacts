using System; using LiteDB;
Console.WriteLine("opening"); Console.Out.Flush();
var w = System.Diagnostics.Stopwatch.StartNew();
using (var db = new LiteDatabase("Filename=" + args[0] + ";Connection=shared")) db.GetCollection("child").Insert(new BsonDocument { ["_id"] = 1 });
Console.WriteLine("inserted after " + w.ElapsedMilliseconds + " ms");
