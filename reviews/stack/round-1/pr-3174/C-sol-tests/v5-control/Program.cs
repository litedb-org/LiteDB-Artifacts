using LiteDB;
var dir=Path.Combine(Path.GetTempPath(),"review-C-v5-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
var file=Path.Combine(dir,"original.db"); var backup=Path.Combine(dir,"backup.db");
using(var db=new LiteDatabase(new ConnectionString {Filename=file,Connection=ConnectionType.Shared})) db.GetCollection("rows").Insert(new BsonDocument {["_id"]=1});
File.Copy(file,backup); Thread.Sleep(1500);
var log=Path.Combine(dir,"original-log.db"); if(File.Exists(log))File.Copy(log,Path.Combine(dir,"backup-log.db"));
using(var db=new LiteDatabase(backup)) Console.WriteLine("V5 BACKUP saved count="+db.GetCollection("rows").Count());
Directory.Delete(dir,true);
