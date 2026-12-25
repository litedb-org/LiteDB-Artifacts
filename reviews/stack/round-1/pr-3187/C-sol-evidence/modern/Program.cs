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
   try
   {
    using var directControl = new LiteDatabase(new ConnectionString { Filename=Path.Combine(root,"direct-mode2.db"), Admission=AdmissionMode.UnsafeSharedStorage, CheckpointSyncs=2, CheckpointSyncsExperimental=true });
    Console.WriteLine("DIRECT MODE 2 CONTROL: ACCEPTED");
   }
   catch(Exception e) { Console.WriteLine("DIRECT MODE 2 CONTROL: " + e.GetType().Name + " " + e.Message); }
   try
   {
    using var engine = new CoordinatedEngine(new EngineSettings { Filename=Path.Combine(root,"coordinator.db"), Admission=AdmissionMode.UnsafeSharedStorage, CheckpointSyncs=2, CheckpointSyncsExperimental=true });
    engine.Insert("docs", new[] { new BsonDocument { ["_id"]=1 } }, BsonAutoId.Int32);
    Console.WriteLine("COORDINATOR MODE 2: ACCEPTED INSERT");
   }
   catch(Exception e) { Console.WriteLine("COORDINATOR MODE 2: " + e); }
   DatabaseFileIdentity.ForcedVolume = null;
   try
   {
    using var localControl = new CoordinatedEngine(new EngineSettings { Filename=Path.Combine(root,"coordinator-local.db"), CheckpointSyncs=2, CheckpointSyncsExperimental=true });
    localControl.Insert("docs", new[] { new BsonDocument { ["_id"]=1 } }, BsonAutoId.Int32);
    Console.WriteLine("LOCAL COORDINATOR MODE 2 CONTROL: ACCEPTED INSERT");
   }
   catch(Exception e) { Console.WriteLine("LOCAL COORDINATOR MODE 2 CONTROL: " + e); }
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
