using System;using System.IO;using System.Linq;using LiteDB;
var f="/tmp/v2x/r19/o/v3n.db";foreach(var x in Directory.GetFiles("/tmp/v2x/r19/o","v3n*"))File.Delete(x);File.Copy("/tmp/v2x/r19/o/v3.db",f);
using var db=new LiteDatabase($"filename={f};upgrade=true");foreach(var x in db.Execute("SELECT $ FROM $indexes").ToEnumerable().Where(x=>x["name"]!="_id"))Console.WriteLine($"{x["name"]} | {x["expression"]} {x["unique"]}");
var c=db.GetCollection<N>("d");void T(string w,Func<bool> a){try{Console.WriteLine($"{w} => {a()}");}catch(Exception e){Console.WriteLine($"{w} => FAIL {e.Message}");}}
T("linq Tags",()=>c.EnsureIndex(x=>x.Tags));T("linq Name",()=>c.EnsureIndex(x=>x.Name,true));
public class N{public int Id{get;set;}public string Name{get;set;}public System.Collections.Generic.List<string> Tags{get;set;}}
