using LiteDB;
using NSubstitute;
using System.Linq.Expressions;
public class Row { public int Id {get;set;} public string Name {get;set;} public int? N {get;set;} public decimal Price {get;set;} public Level Level {get;set;} }
public enum Level { Low, Mid, High }
class Program {
static void Run(string name, Func<object> f) {try {Console.WriteLine(name+": "+f());}catch(Exception e){Console.WriteLine(name+": "+e.GetType().Name+" "+e.Message.Split('\n')[0]);}}
static string Ids(IEnumerable<Row> xs)=>string.Join(",",xs.Select(x=>x.Id));
static void Main(string[] args) {
 typeof(LiteDatabase).Assembly.GetType("LiteDB.LiteDBPragmas")?.GetMethod("I_AM_AWARE_MY_DATABASE_BREAKS_WHEN_I_USE_THIS")?.Invoke(null,null);
 Console.WriteLine(typeof(LiteDatabase).Assembly.FullName);
 Console.WriteLine($"Runtime {Environment.Version}; {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
 var dir=Path.Combine(Path.GetTempPath(),"review-C-"+Guid.NewGuid()); Directory.CreateDirectory(dir);
 LegacyFiles(dir);
 foreach(var mode in new[]{"Direct","Shared"}) {Run(mode,()=> {
 var path=Path.Combine(dir,mode+".db");
 using(var db=new LiteDatabase("filename="+path+";connection="+mode)) {
 var c=db.GetCollection<Row>("rows"); c.Insert(new[]{new Row{Id=1,Name="Bob",N=null,Price=31.6m,Level=Level.Low},new Row{Id=2,Name="bob",N=2,Price=1m,Level=Level.Mid},new Row{Id=3,Name="BOB",N=8,Price=2m,Level=Level.High}});
 c.EnsureIndex(x=>x.Name); c.EnsureIndex(x=>x.N); c.EnsureIndex(x=>x.Level);
 var levels=new[]{Level.Mid,Level.High};
 Run("indexed equality",()=>Ids(c.Find(x=>x.Name=="bob")));
 Run("ordered names",()=>Ids(c.Query().OrderBy(x=>x.Name).ToEnumerable()));
 Run("index unique upgrade",()=>c.EnsureIndex(x=>x.Name,true));
 Run("enum OR",()=>Ids(c.Find(x=>x.Level==Level.Mid||x.Level==Level.High)));
 Run("enum Contains",()=>Ids(c.Find(x=>levels.Contains(x.Level))));
 Run("nullable less",()=>Ids(c.Find(x=>x.N<5)));
 Run("nullable suggested fix",()=>Ids(c.Find(x=>x.N<5||x.N==null)));
 Run("Ordinal",()=>Ids(c.Find(x=>x.Name.StartsWith("bob",StringComparison.Ordinal))));
 Run("OrdinalIgnoreCase",()=>Ids(c.Find(x=>x.Name.StartsWith("bob",StringComparison.OrdinalIgnoreCase))));
 Run("decimal fix",()=>Ids(c.Find("Price=DECIMAL(31.6)")));
 Run("SQL",()=>{using var r=db.Execute("SELECT _id, Name FROM rows WHERE N >= 2 ORDER BY N DESC"); return string.Join(";",r.ToEnumerable());});
 Run("CRUD",()=>{var r=c.FindById(2);r.Price=4;c.Update(r);return c.FindById(2).Price;});
 Run("bulk failure atomic",()=>{try{c.Insert(new[]{new Row{Id=9},new Row{Id=1}});}catch{}return c.Exists(x=>x.Id==9);});
 Run("empty min",()=>db.GetCollection<Row>("empty").Min(x=>x.Price));
 Run("threads",()=>{Exception failure=null;var ts=Enumerable.Range(0,2).Select(i=>new Thread(()=>{try{db.BeginTrans();c.Insert(new Row{Id=20+i,Name="thread"});db.Commit();}catch(Exception e){failure=e;}}){IsBackground=true}).ToArray();foreach(var t in ts)t.Start();foreach(var t in ts)if(!t.Join(5000))throw new Exception("join timeout");if(failure!=null)throw failure;return c.Count(x=>x.Id>=20);});
 Run("pragma",()=>{db.UserVersion=7;return db.UserVersion;});
 Run("transaction",()=>{db.BeginTrans();c.Insert(new Row{Id=4,Name="temp"});db.Rollback();return c.Count();});
 Run("filestorage",()=>{db.FileStorage.Upload("x","x.txt",new MemoryStream(new byte[]{1,2,3})); using var target=new MemoryStream();db.FileStorage.Download("x",target);return Convert.ToHexString(target.ToArray());});
 Run("rebuild",()=>db.Rebuild());
 }
 using(var ro=new LiteDatabase("filename="+path+";connection="+mode+";readonly=true")) {Run("readonly transaction",()=>{ro.BeginTrans();var n=ro.GetCollection("rows").Count();ro.Commit();return n;});}
 Run("readonly stream",()=>{using var f=File.OpenRead(path);using var d=new LiteDatabase(f);d.BeginTrans();var n=d.GetCollection("rows").Count();d.Commit();return n;});
 Run("reopen persisted",()=>{using var d=new LiteDatabase("filename="+path+";connection="+mode);return d.GetCollection("rows").Count();});
 return "OK"; }); }
 Run("missing readonly",()=>{using var d=new LiteDatabase("filename="+Path.Combine(dir,"missing.db")+";readonly=true");return 0;});
 Run("disposed",()=>{var d=new LiteDatabase(new MemoryStream());var c=d.GetCollection("x");d.Dispose();return c.Count();});
 Run("stream",()=>{var s=new MemoryStream();using(var d=new LiteDatabase(s)){d.GetCollection("x").Insert(new BsonDocument{["_id"]=1});}return s.CanRead;});
 Run("ulong legacy lookup",()=>{using var db=new LiteDatabase(new MemoryStream());var c=db.GetCollection("u");c.Insert(new BsonDocument{["_id"]=1,["n"]=new BsonValue((double)(1UL<<63))});BsonValue key=1UL<<63;return $"key={key};matches={c.Count(Query.EQ("n",key))}";});
 Run("NSubstitute bulk",()=>{var repo=Substitute.For<ILiteRepository>();repo.Insert(Arg.Any<IEnumerable<Row>>(),Arg.Any<string>()).Returns(7);return repo.Insert<Row>(new[]{new Row{Id=1}});});
 Run("repo explicit",()=>{using var db=new LiteDatabase(new MemoryStream());using var repo=new LiteRepository(db);return repo.Insert<Row>([new Row{Id=1},new Row{Id=2}]);});
 }
static void LegacyFiles(string root) {
 using var zip=System.IO.Compression.ZipFile.OpenRead("LiteDB.Tests/Resources/LegacyWalLarge_5_0_21.zip");
 foreach(var enc in new[]{false,true}) foreach(var mode in new[]{"Direct","Shared"}) {
 var prefix=enc?"encrypted":"plain";var path=Path.Combine(root,prefix+mode+".db");var log=Path.Combine(root,prefix+mode+"-log.db");
 byte[] Bytes(string entry){using var stream=zip.GetEntry(entry).Open();using var ms=new MemoryStream();stream.CopyTo(ms);return ms.ToArray();}
 var data=Bytes(prefix+".db");var wal=Bytes(prefix+"-log.db");File.WriteAllBytes(path,data);File.WriteAllBytes(log,wal);
 var options="filename="+path+";connection="+mode+(enc?";password=wal-secret":"");
 Run("legacy "+prefix+mode+" readonly",()=>{using var db=new LiteDatabase(options+";readonly=true");db.BeginTrans();var c=db.GetCollection("rows");var n=c.FindAll().Count();var value=c.FindById(400)["value"].AsInt32;db.Commit();return n+":"+value+":"+data.SequenceEqual(File.ReadAllBytes(path))+":"+wal.SequenceEqual(File.ReadAllBytes(log));});
 if(!enc) Run("legacy "+prefix+mode+" stream",()=>{using var ds=new MemoryStream(data,false);using var ls=new MemoryStream(wal,false);using var db=new LiteDatabase(ds,logStream:ls);return db.GetCollection("rows").Count();});
 Run("legacy "+prefix+mode+" migrate",()=>{using(var db=new LiteDatabase(options)){var c=db.GetCollection("rows");if(c.Count()!=400)throw new Exception("lost rows");c.Insert(new BsonDocument{["_id"]=401});}using var reopened=new LiteDatabase(options);return reopened.GetCollection("rows").Count();});
 }
}

}
