using System;using System.Collections.Generic;using System.IO;using System.Linq;using LiteDB;
class P{ // make <f> <pw> | tx <f> <pw> | dump <f> <pw> <out>
 static byte[] B(int n,int s){var b=new byte[n];new Random(s).NextBytes(b);return b;}
 static BsonDocument D(int i,string t)=>new BsonDocument{["_id"]=i,["name"]=t+(i%17),["n"]=i,["tags"]=new BsonArray{new BsonValue("t"+i%5),new BsonValue(t)},["pad"]=new string('x',i%20==0?9000:(i*37)%400)};
 static LiteDatabase O(string f,string pw,string x="")=>new LiteDatabase("filename="+f+";mode=exclusive"+(pw=="-"?"":";password="+pw)+x);
 static int Main(string[] a){var f=a[1];var pw=a[2];
  if(a[0]=="make"){File.Delete(f);using(var db=O(f,pw)){var c=db.GetCollection("items");c.EnsureIndex("name");c.EnsureIndex("n",true);c.EnsureIndex("tags","$.tags[*]");c.Insert(Enumerable.Range(1,120).Select(i=>D(i,"old")));using(var m=new MemoryStream(B(300000,1)))db.FileStorage.Upload("f1","f1",m);db.Engine.UserVersion=42;}}
  if(a[0]=="tx"){using(var db=O(f,pw)){db.GetCollection("items").Upsert(Enumerable.Range(61,120).Select(i=>D(i,"new")));}}
  if(a[0]=="dump"){try{using(var db=O(f,pw)){var l=Dump.All(db,true);l.AddRange(Dump.Files(db.FileStorage.FindAll().Select(x=>x.Id),i=>db.FileStorage.OpenRead(i)));foreach(var c in db.GetCollectionNames())foreach(var i in db.GetCollection(c).GetIndexes())l.Add("I\t"+c+"\t"+i.Field+"\t"+i.Expression+"\t"+i.Unique);File.WriteAllLines(a[3],l);}Console.WriteLine("dumped");}catch(Exception e){Console.WriteLine("V4 ERR "+e.Message);return 3;}}
  return 0;}}
