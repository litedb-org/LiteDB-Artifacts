using System;
using System.IO;
using LiteDB;
using LiteDB.Engine;
using LiteDB.Client.Shared;
class Program
{
 static int Main()
 {
  var dir = Path.Combine(Path.GetTempPath(), "B-sol-rebuild-" + Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(dir);
  var path = Path.Combine(dir, "test.db");
  DatabaseFileIdentity.ForcedVolume = p => p.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? new StorageVolume(StorageClass.Network, "nfs4") : null;
  try
  {
   using (var db = new LiteDatabase(new ConnectionString { Filename=path, Admission=AdmissionMode.UnsafeSharedStorage }))
   {
    db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
    Console.WriteLine("CONTROL: opt-in open and insert succeeded");
    try { db.Rebuild(); Console.WriteLine("REBUILD SUCCEEDED"); }
    catch(Exception e) { Console.WriteLine("REBUILD FAILED: " + e); }
   }
   using(var db = new LiteDatabase(new ConnectionString { Filename=path, Admission=AdmissionMode.UnsafeSharedStorage }))
    Console.WriteLine("REOPEN COUNT: " + db.GetCollection("docs").Count());
   return 0;
  }
  finally { DatabaseFileIdentity.ForcedVolume = null; Directory.Delete(dir,true); }
 }
}
