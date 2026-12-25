using System;
using System.IO;
using System.Linq;
using LiteDB;
using LiteDB.Vector;
class Program
{
 static void Main()
 {
  foreach (var mode in new[]{"Direct", "Shared"})
  {
   var path = Path.Combine(Path.GetTempPath(), "review-c-"+Guid.NewGuid()+".db");
   using(var db = new LiteDatabase($"Filename={path};Connection={mode}"))
   {
    using(var tx = db.BeginTransaction())
    {
     var c = tx.GetCollection("brandnew");
     c.Insert(new BsonDocument { ["_id"]=1, ["value"]=42 });
     c.EnsureIndex("value");
     Console.WriteLine(mode+" names="+string.Join(",",tx.GetCollectionNames()));
     Console.WriteLine(mode+" cols="+tx.GetCollection("$cols").Count("name = 'brandnew'"));
     Console.WriteLine(mode+" indexes="+tx.GetCollection("$indexes").Count("collection = 'brandnew' AND name = 'value'"));
     Console.WriteLine(mode+" into="+c.Query().Into("copied"));
     Console.WriteLine(mode+" copied="+tx.GetCollection("copied").Count());
     tx.Commit();
    }
    Console.WriteLine(mode+" committedIndexes="+db.GetCollection("$indexes").Count("collection = 'brandnew' AND name = 'value'"));
   }
   File.Delete(path);
  }
 }
}
