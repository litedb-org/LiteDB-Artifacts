using System;using System.Linq;using LiteDB;
class P{static void Main(string[] a){using(var db=new LiteDatabase("filename="+a[0]+";upgrade=true")){Console.WriteLine(string.Join(",",db.GetCollectionNames().Select(c=>c+"="+db.GetCollection(c).FindAll().Count())));foreach(var d in db.GetCollection("_rebuild_errors").FindAll())Console.WriteLine("  "+d.ToString().Substring(0,Math.Min(420,d.ToString().Length)));
 var c2=db.GetCollection("c");foreach(var d in c2.FindAll().ToList())if(c2.FindById(d["_id"])==null)Console.WriteLine("  not found by id "+d["_id"].ToString());}}}
