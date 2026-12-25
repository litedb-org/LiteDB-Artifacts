using System;
using System.IO;
using LiteDB;
using LiteDB.Engine;
using LiteDB.Client.Shared;
class Program
{
 static void Main()
 {
  var root = Path.Combine(Path.GetTempPath(), "C-sol-" + Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(root);
  try
  {
   DatabaseFileIdentity.ForcedVolume = _ => new StorageVolume(StorageClass.Network, "nfs4");
   using (var db = new LiteDatabase(new ConnectionString { Filename=Path.Combine(root,"test.db"), Admission=AdmissionMode.UnsafeSharedStorage }))
   {
    db.GetCollection("docs").Insert(new BsonDocument { ["_id"]=1 });
    try { db.Rebuild(); Console.WriteLine("REBUILD: success"); }
    catch(Exception e) { Console.WriteLine("REBUILD: " + e); }
    try { Console.WriteLine("POST REBUILD COUNT: " + db.GetCollection("docs").Count()); }
    catch(Exception e) { Console.WriteLine("POST REBUILD READ: " + e.GetType().Name + " " + e.Message); }
   }
   using (var cold = new LiteDatabase(new ConnectionString { Filename=Path.Combine(root,"test.db"), Admission=AdmissionMode.UnsafeSharedStorage }))
    Console.WriteLine("COLD REOPEN COUNT: " + cold.GetCollection("docs").Count());
   DatabaseFileIdentity.ForcedVolume = null;
   var real = Path.Combine(root,"real");
   var link = Path.Combine(root,"link");
   Directory.CreateDirectory(real);
   Directory.CreateSymbolicLink(link, real);
   DatabaseFileIdentity.UnsupportedPlatform = _ => true;
   DatabaseFileIdentity.ForcedVolume = p => new StorageVolume(p.StartsWith(real) ? StorageClass.Network : StorageClass.Native, p.StartsWith(real) ? "nfs4" : "ext4");
   foreach(var p in new[] { Path.Combine(real,"test.db"), Path.Combine(link,"test.db") })
   {
    try { using var db = new LiteDatabase(p); Console.WriteLine("SYMLINK OPEN ACCEPTED: " + p); }
    catch(Exception e) { Console.WriteLine("SYMLINK OPEN REFUSED: " + p + " " + e.Message); }
   }
  }
  finally { DatabaseFileIdentity.ForcedVolume=null; DatabaseFileIdentity.UnsupportedPlatform=null; Directory.Delete(root,true); }
 }
}
