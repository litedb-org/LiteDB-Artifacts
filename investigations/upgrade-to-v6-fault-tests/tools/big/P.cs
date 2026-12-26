using System;using System.IO;using System.Linq;using LiteDB;
class P{static void Main(string[] a){var f=a[0];int n=int.Parse(a[1]);long stop=long.Parse(a[2]);File.Delete(f);var b=new byte[900000];int k=0;
 using(var db=new LiteDatabase("filename="+f+";mode=exclusive;journal=false;cache size=2000")){var s=db.GetCollection("small");s.EnsureIndex("v");
  var c=db.GetCollection("big");for(int i=1;i<=n;i++){new Random(i).NextBytes(b);c.Insert(new BsonDocument{["_id"]=i,["b"]=b});}
  while(new FileInfo(f).Length<stop)s.Insert(new BsonDocument{["_id"]=++k,["v"]=k,["p"]=new string('x',3900)});}
 using(var db=new LiteDatabase("filename="+f+";mode=exclusive;journal=false"))Console.WriteLine($"v4: len={new FileInfo(f).Length} big={db.GetCollection("big").FindAll().Count()} small={db.GetCollection("small").FindAll().Count()}");
}}
