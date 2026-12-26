using System;using System.IO;using System.Linq;using LiteDB;
class P{static void Main(string[] a){using(var db=new LiteDatabase("filename="+a[0])){
 if(a[1]=="mk"){var c=db.GetCollection("c");for(int h=0;h<4;h++)c.Insert(new BsonDocument{["_id"]=h,["t"]=new DateTime(2020,10,24,23,30,0,DateTimeKind.Utc).AddHours(h)});}
 if(a[1]=="rb")db.Rebuild();
 foreach(var d in db.GetCollection("c").FindAll())Console.Write($"  {d["t"].AsDateTime.ToUniversalTime():HH:mm}Z");Console.WriteLine();}}}
