using System;using System.Collections.Generic;using System.IO;using System.Linq;using LiteDB;
class P{ // make <f> <pw> <log?> | dump <f> <pw> <out>
 static byte[] B(int n,int s){var b=new byte[n];new Random(s).NextBytes(b);return b;}
 static BsonDocument D(int i,string t)=>new BsonDocument{["_id"]=i,["name"]=t+(i%17),["n"]=i,["tags"]=new BsonArray{new BsonValue("t"+i%5),new BsonValue(t)},["at"]=new DateTime(2020,10,24,0,0,0,DateTimeKind.Utc).AddHours(i),["dec"]=1.10m*i,["dbl"]=i/3.0,["pad"]=new string('x',i%20==0?9000:(i*37)%400)};
 static LiteDatabase O(string f,string pw)=>new LiteDatabase("filename="+f+(pw=="-"?"":";password="+pw));
 static void DumpTo(LiteDatabase db,string o){var l=Dump.All(db,false);l.AddRange(Dump.Files(db.FileStorage.FindAll().Select(x=>x.Id).ToList(),i=>db.FileStorage.OpenRead(i)));foreach(var i in db.GetCollection("$indexes").FindAll())l.Add("I\t"+i["collection"].AsString+"\t"+i["name"].AsString+"\t"+i["expression"].AsString+"\t"+i["unique"].AsBoolean);l.Add("V\t"+db.UserVersion);File.WriteAllLines(o,l);}
 static int Main(string[] a){var f=a[1];var pw=a[2];
  if(a[0]=="make"){var w=f+".w.db";foreach(var x in new[]{w,f+".w-log.db",f})File.Delete(x);
   var db=O(w,pw);{var c=db.GetCollection("items");c.EnsureIndex("name");c.EnsureIndex("n","$.n",true);c.EnsureIndex("tags","$.tags[*]");c.EnsureIndex("up","UPPER($.name)");c.Insert(Enumerable.Range(1,120).Select(i=>D(i,"old")));c.Delete(5);
    using(var m=new MemoryStream(B(300000,1)))db.FileStorage.Upload("f1","f1",m);
    var o=db.GetCollection("other");o.Insert(Enumerable.Range(1,30).Select(i=>new BsonDocument{["_id"]=new ObjectId(i,2,3,4),["v"]="Ab"+i}));o.EnsureIndex("v","$.v",true);db.UserVersion=42;
    if(a[3]=="log"){db.Checkpoint();c.Insert(Enumerable.Range(300,60).Select(i=>D(i,"wal")));for(int i=10;i<40;i++)c.Update(D(i,"upd"));c.Delete(50);db.GetCollection("onlylog").Insert(Enumerable.Range(1,10).Select(i=>D(i,"L")));DumpTo(db,f+".exp");
      // uncommitted tail, big enough to spill to the log
      db.BeginTrans();try{c.Insert(Enumerable.Range(5000,int.Parse(a[4])).Select(i=>D(i,"UNCOMMITTED")));}catch(Exception e){Console.WriteLine(e.Message);}
      File.Copy(w,f,true);File.Copy(f+".w-log.db",f[..^3]+"-log.db",true);Environment.Exit(0);}
    DumpTo(db,f+".exp");db.Dispose();File.Move(w,f);}}
  if(a[0]=="tx"){using(var db=O(f,pw)){var c=db.GetCollection("items");c.Insert(Enumerable.Range(300,40).Select(i=>D(i,"A")));db.BeginTrans();for(int i=10;i<60;i++)c.Update(D(i,"B"));c.Delete(70);db.GetCollection("extra").Insert(Enumerable.Range(1,10).Select(i=>D(i,"X")));db.Commit();db.Checkpoint();
   c.DropIndex("name");c.EnsureIndex("name2","$.name");db.DropCollection("other");c.Insert(Enumerable.Range(500,40).Select(i=>D(i,"C")));using(var m=new MemoryStream(B(100000,2)))db.FileStorage.Upload("f2","f2",m);}}
  if(a[0]=="dump")try{using(var db=O(f,pw))DumpTo(db,a[3]);Console.WriteLine("dumped");}catch(Exception e){Console.WriteLine("V5 ERR "+e.Message);return 3;}
  return 0;}}
