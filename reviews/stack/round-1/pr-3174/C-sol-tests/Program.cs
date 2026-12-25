using LiteDB;
using System.Reflection;
foreach(var raw in new[]{"shared linger=0", "shared linger=-1", "shared linger checkpoint=true", "checkpoint syncs=2", "checkpoint syncs=2;checkpoint syncs experimental=true", "admission=unsafe-shared-storage", "tenant=acme", "tenant=acme;region=west"}) {
 try { var c=new ConnectionString(raw); Console.WriteLine($"PARSE {raw}: file=[{c.Filename}], linger={c.SharedLinger}, rendered=[{c.ToStringWithPassword()}]"); }
 catch(Exception e) { Console.WriteLine($"PARSE {raw}: {e.GetType().Name}: {e.Message}"); }
}
foreach(var shared in new[]{false,true}) {
 var dir=Path.Combine(Path.GetTempPath(), "review-C-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
 var file=Path.Combine(dir,"data.db");
 var db=new LiteDatabase(new ConnectionString {Filename=file,Connection=shared?ConnectionType.Shared:ConnectionType.Direct});
 var col=db.GetCollection("rows"); col.Insert(new BsonDocument { ["_id"]=1 }); db.Dispose();
 foreach(var op in new (string,Action)[]{("Count",()=>col.Count()),("Commit",()=>db.Commit()),("BeginTransaction",()=>db.BeginTransaction())}) {
 try{op.Item2(); Console.WriteLine($"DISPOSE shared={shared} {op.Item1}: OK");}catch(Exception e){Console.WriteLine($"DISPOSE shared={shared} {op.Item1}: {e.GetType().Name} {(e as LiteException)?.ErrorCode}");}
 }
 LiteDatabase.ReleaseIdle(file); Directory.Delete(dir,true);
}
{
 var dir=Path.Combine(Path.GetTempPath(), "review-C-backup-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
 var file=Path.Combine(dir,"original.db"); var backup=Path.Combine(dir,"backup.db");
 using(var db=new LiteDatabase(new ConnectionString {Filename=file,Connection=ConnectionType.Shared,SharedOneFile=true,DurableCommits=false})) {
  db.GetCollection("rows").Insert(new BsonDocument { ["_id"]=1, ["value"]="acknowledged" });
 }
 var log=Path.Combine(dir,"original-log.db"); var backupLog=Path.Combine(dir,"backup-log.db");
 Console.WriteLine($"BACKUP before copy: log length={(File.Exists(log)?new FileInfo(log).Length:-1)}");
 File.Copy(file,backup);
 // The ordinary background linger expiry may run between the two file copies.
 Thread.Sleep(1500);
 if(File.Exists(log))File.Copy(log,backupLog);
 using(var saved=new LiteDatabase(backup)) Console.WriteLine($"BACKUP saved count={saved.GetCollection("rows").Count()}");
 using(var original=new LiteDatabase(file)) Console.WriteLine($"BACKUP original count={original.GetCollection("rows").Count()}");
 LiteDatabase.ReleaseIdle(file); Directory.Delete(dir,true);
}
