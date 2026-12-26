using System;using System.IO;using System.Linq;using LiteDB;
class P{static void Main(string[] a){try{using(var db=new LiteDatabase("filename="+a[0]+";upgrade=true")){var d=db.GetCollection("items").FindAll().ToList();var o=d.Count(x=>x["name"].AsString.StartsWith("old"));
 Console.WriteLine($"killed at write {a[1]}: {d.Count} documents, {o} old, {d.Count-o} new; originals missing: {120-d.Count(x=>x["_id"].AsInt32<=120)}; _rebuild_errors: {db.CollectionExists("_rebuild_errors")}");}}catch(Exception e){Console.WriteLine(a[1]+" "+e.Message);}}}
