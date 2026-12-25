using LiteDB;
ulong[] ids={ 5UL, 175928847299117063UL, 1234567890123456789UL, 1012345678901234567UL };
using var db=new LiteDatabase(args[1]); var c=db.GetCollection("u"); var g=db.GetCollection("g"); var p=db.GetCollection<P>("p");
if(args[0]=="w"){ foreach(var i in ids){ c.Insert(new BsonDocument{["_id"]=i,["name"]="n"+i}); g.Insert(new BsonDocument{["user"]=i}); p.Insert(new P{Id=i}); } g.EnsureIndex("user"); }
foreach(var i in ids) Console.WriteLine($"{i}: raw FindById={c.FindById(i)!=null} EQ={g.Count(Query.EQ("user",i))} mapped FindById={p.FindById(i)!=null} mapped LINQ={p.Exists(x=>x.Id==i)}" + (args[0]=="r"? $" Update={c.Update(new BsonDocument{["_id"]=i,["name"]="n"+i})} UpsertInserted={c.Upsert(new BsonDocument{["_id"]=i,["name"]="n"+i})}":""));
Console.WriteLine("count "+c.Count());
public class P{ public ulong Id{get;set;} }
