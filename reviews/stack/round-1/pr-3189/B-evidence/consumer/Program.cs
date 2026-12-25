using LiteDB;
using System.Text;
if (args.Length != 0 && args[0] == "late-field") {
 var m = new BsonMapper(); BsonMapper.Global=m;
 using var d = new LiteDatabase(":memory:");
 var storage=d.FileStorage;
 m.Entity<LiteFileInfo<string>>().Field(x=>x.Filename,"n");
 using var bytes=new MemoryStream(Encoding.UTF8.GetBytes("hello"));
 storage.Upload("file1","private.txt",bytes);
 Console.WriteLine("stored="+d.GetCollection("_files").FindAll().Single().ToString());
 Console.WriteLine("query hits="+storage.Find(x=>x.Filename=="private.txt").Count());
 return;
}
var mapper=new BsonMapper(); BsonMapper.Global=mapper;
using var db=new LiteDatabase(":memory:");
mapper.RegisterType<string>(s => new BsonValue("ENC("+s+")"), b => b.AsString.StartsWith("ENC(") ? b.AsString.Substring(4,b.AsString.Length-5) : "BAD:"+b.AsString);
try {
 using var bytes=new MemoryStream(Encoding.UTF8.GetBytes("hello"));
 db.FileStorage.Upload("file1", "private.txt", bytes);
 var raw=db.GetCollection("_files").FindAll().Single();
 Console.WriteLine("stored filename="+raw["filename"].ToString());
 Console.WriteLine("file filename="+db.FileStorage.FindById("file1").Filename);
} catch(Exception e){Console.WriteLine(e.GetType()+":"+e.Message);}
