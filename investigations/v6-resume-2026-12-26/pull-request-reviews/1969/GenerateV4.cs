using LiteDB; using System; using System.Linq;
var path=args[0]; int n=int.Parse(args[1]), size=int.Parse(args[2]); System.IO.File.Delete(path);
using var db=new LiteDatabase($"filename={path};journal=false");
db.Engine.UserVersion=7;
var c=db.GetCollection("docs"); c.EnsureIndex("name");
var pay=new byte[size]; new Random(1).NextBytes(pay);
for(int b=0;b<n;b+=50) c.InsertBulk(Enumerable.Range(b,Math.Min(50,n-b)).Select(i=>new BsonDocument{["_id"]=i,["name"]="n"+i,["when"]=new DateTime(2020,7,1,12,0,0,DateTimeKind.Utc),["pay"]=pay}));
Console.WriteLine(path+" "+c.Count());
