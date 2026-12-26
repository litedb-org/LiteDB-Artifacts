using System;using System.IO;using System.Linq;using LiteDB;
class P{static void Main(string[] a){using(var db=new LiteDatabase("filename="+a[0]))foreach(var d in db.GetCollection("c").FindAll())Console.WriteLine($"  {d["_id"]} {d["t"].AsDateTime.ToUniversalTime():yyyy-MM-dd HH:mm}Z");}}
