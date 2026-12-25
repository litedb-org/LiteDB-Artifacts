using LiteDB; using LiteDB.Engine;
void T(string n, Func<object> f){ try{ Console.WriteLine(n+" => "+f()); }catch(Exception e){ Console.WriteLine(n+" => "+e.GetType().Name+": "+e.Message.Split('\n')[0]); } }
var dir=args[0]; Directory.CreateDirectory(dir); Console.WriteLine("TZ "+TimeZoneInfo.Local.Id);
foreach(var utc in new[]{true,false}){ using var db=new LiteDatabase(":memory:"); db.UtcDate=utc; var c=db.GetCollection<Ev>("e");
 for(int i=0;i<5;i++) c.Insert(new Ev{Id=i+1,At=new DateTime(2024,3,10,12,0,0,DateTimeKind.Utc).AddDays(i)});
 var cutoff=new DateTime(2024,3,12,5,0,0,DateTimeKind.Utc); string I(IEnumerable<Ev> e)=>string.Join(",",e.Select(x=>x.Id));
 T($"1 utc={utc} <",()=>I(c.Find(x=>x.At.Date<cutoff.Date))); T("1 >=",()=>I(c.Find(x=>x.At.Date>=cutoff.Date))); T("1 ==",()=>I(c.Find(x=>x.At.Date==cutoff.Date))); T("1 >",()=>I(c.Find(x=>x.At.Date>cutoff.Date)));
 var d0=cutoff.Date; T("1 == captured date var",()=>I(c.Find(x=>x.At.Date==d0))); 
 T("1 DeleteMany",()=>c.DeleteMany(x=>x.At.Date<cutoff.Date)); }
foreach(var bad in new[]{"UTC_DATE = 1","TIMEOUT = \"60s\"","USER_VERSION = \"v2\""}){ using var db=new LiteDatabase(":memory:"); db.GetCollection("p").Insert(new BsonDocument()); T("2 "+bad,()=>db.Execute("PRAGMA "+bad)); T("2 next",()=>db.GetCollection("p").Count()); }
{ var f=Path.Combine(dir,"r.db"); File.Delete(f); using(var a=new LiteDatabase(f)) using(var b=new LiteDatabase("filename="+f)){ } }
{ var f=Path.Combine(dir,"enc.db"); File.Delete(f); File.Delete(Path.Combine(dir,"enc-log.db")); using(var db=new LiteDatabase($"filename={f};password=pw")){ db.GetCollection("p").Insert(new BsonDocument()); T("3 rebuild",()=>db.Rebuild(new RebuildOptions())); }
 T("3 open without pw",()=>{using var db=new LiteDatabase(f); return db.GetCollection("p").Count();}); T("3 open with pw",()=>{using var db=new LiteDatabase($"filename={f};password=pw"); return db.GetCollection("p").Count();}); }
foreach(var m in new[]{"","; connection=shared"}) T("4 missing ro"+m,()=>{using var db=new LiteDatabase("filename="+Path.Combine(dir,"nope.db")+";readonly=true"+m); return db.GetCollection("p").Count();});
{ using var db=new LiteDatabase(":memory:"); var c=db.GetCollection("m"); c.Insert(new BsonDocument{["p"]=19.99m}); foreach(var o in new[]{">","<",">=","<="}) T("5 p"+o+"19.99",()=>c.Count("p "+o+" 19.99")); }
{ using var db=new LiteDatabase(":memory:"); var c=db.GetCollection("m"); for(int i=1;i<9;i++) c.Insert(new BsonDocument{["_id"]=i}); T("7 IN",()=>string.Join(",",c.Find(Query.In("_id",7,3,5)).Select(d=>d["_id"].AsInt32)));
 T("7 dict",()=>db.GetCollection<Dc>("d").Insert(new Dc{D=new(){["a"]=1,["A"]=2}})); }
{ var f=Path.Combine(dir,"cs.db"); File.Delete(f); using var db=new LiteDatabase(new ConnectionString($"filename={f};collation=en-US/None")); var c=db.GetCollection("m"); c.EnsureIndex("n"); c.Insert(new BsonDocument{["n"]="abc"}); c.Insert(new BsonDocument{["n"]="Abc"}); T("7 LIKE",()=>c.Count("n LIKE 'a%'")); }
public class Ev{ public int Id{get;set;} public DateTime At{get;set;} }
public class Dc{ public int Id{get;set;} public Dictionary<string,int> D{get;set;} }
