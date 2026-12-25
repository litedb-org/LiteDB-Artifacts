using System.Linq; using LiteDB;
if(args[0]!="seed")return; 
BsonDocument B(int i)=>new BsonDocument{["_id"]=i,["v"]=i,["s"]=new string('x',200)};
using(var d=new LiteDatabase("seed/c.db"))d.GetCollection("a").InsertBulk(Enumerable.Range(1,2000).Select(B));
var w=new LiteDatabase("seed/w.db"); w.GetCollection("a").InsertBulk(Enumerable.Range(1,1999).Select(B)); w.Checkpoint(); w.GetCollection("a").Insert(B(2000)); System.Diagnostics.Process.GetCurrentProcess().Kill();
