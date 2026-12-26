using LiteDB; using LiteDB.Engine; using System; using System.Linq; using System.Collections.Generic;
typeof(LiteDatabase).Assembly.GetType("LiteDB.LiteDBPragmas")?.GetMethod("I_AM_AWARE_MY_DATABASE_BREAKS_WHEN_I_USE_THIS")?.Invoke(null,null);
var path="/tmp/k4/tmp/"+Guid.NewGuid()+".db";
void T(string n,Func<string,BsonValue,BsonValue> f){
 using var host=new CoordinatedEngine(new EngineSettings{Filename=path}); using var client=new CoordinatedEngine(new EngineSettings{Filename=path,ReadTransform=f});
 using var db=new LiteDatabase(client,disposeOnClose:false); var c=db.GetCollection<E>("e"); c.DeleteAll();
 c.Insert(Enumerable.Range(1,20).Select(i=>new E{Id=i,List=new List<int>{i,7},Data=new List<string>{new string((char)120,1_000_000)}}));
 db.BeginTrans();
 foreach(var (m,q) in new (string,Func<string>)[]{("list",()=>string.Join(",",c.Query().Where(x=>x.Id<3).Select(x=>x.List).ToList().Select(x=>string.Join("-",x)))),("data >8MiB",()=>c.Query().Select(x=>x.Data).ToList().Count(x=>x?.Count==1 && x[0]?.Length==1_000_000)+" of 20")})
  try{Console.WriteLine($"{n} {m}: {q()}");}catch(Exception e){Console.WriteLine($"{n} {m}: {e.GetType().Name} {e.Message.Split('\n')[0]}");}
 db.Commit(); }
T("none",null); T("replacing",(c,v)=>v is BsonDocument d?new BsonDocument(d.ToDictionary(x=>x.Key,x=>x.Value)):v);
class E{public int Id{get;set;} public List<int> List{get;set;} public List<string> Data{get;set;}}
