using System;using System.Diagnostics;using System.IO;using System.Linq;using System.Collections.Generic;using LiteDB;using LiteDB.Tests;using E=LiteDB.Tests.V7Builder.Entry;
static partial class P{
 static BsonDocument D(BsonValue id,string t="x")=>new BsonDocument{["_id"]=id,["t"]=t};
 static byte[] S(BsonDocument d)=>BsonSerializer.Serialize(d);
 public static BsonDocument Big(BsonValue id,int mb,bool heavy){var d=new BsonDocument{["_id"]=id}; if(!heavy){d["b"]=new byte[mb<<20];return d;} var a=new BsonArray(); for(int i=0;i<mb*80000;i++)a.Add(i); d["a"]=a; return d;}
 static void Dam(V7Builder b,int c){Array.Clear(b[b.CollectionPage(c)],0,4096);}
 static IEnumerable<uint> Pages(V7Builder b,byte t){for(uint i=2;i<b.PageCount;i++)if(b[i][4]==t)yield return i;}
 static byte[] Encrypt(byte[] f){var salt=Enumerable.Range(1,16).Select(x=>(byte)x).ToArray(); var pw=System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes("pw")); int o=25+27+1+2+4+4+2; pw.CopyTo(f,o); salt.CopyTo(f,o+20);
#pragma warning disable
  using var d=new System.Security.Cryptography.Rfc2898DeriveBytes("pw",salt); using var a=System.Security.Cryptography.Aes.Create(); a.Padding=System.Security.Cryptography.PaddingMode.Zeros; a.Key=d.GetBytes(32); a.IV=d.GetBytes(16);
  for(int i=4096;i<f.Length;i+=4096){if(i==4096)continue; using var e=a.CreateEncryptor(); e.TransformFinalBlock(f,i,4096).CopyTo(f,i);} return f;}
 static byte[] Make(string s,int n,int m){ if(s.StartsWith("enc:"))return Encrypt(Make(s.Substring(4),n,m));
  var b=new V7Builder(); var g=G.Make(b,s,n,m,Dam,Pages); if(g!=null)return g;
  switch(s){
   case "misled":{ // n entries, m equal numbered blocks which share one chain
     var first=new E{Key=1000000,Document=S(D("big",new string('x',5000)))};
     var l=new List<E>{first}; first.Key="big"; first.FixedIndex=0;
     l=new List<E>(); for(int i=0;i<n;i++)l.Add(new E{Key=i,Document=new byte[0],Target=first}); l.Add(first);
     for(int i=1;i<m;i++)l.Add(new E{Key=null,Document=new byte[0],Share=first,FixedIndex=0});
     b.Add("c",l.ToArray()); return b.Build().ToArray();}
   case "start":{ // n lost starts, big doc of another collection
     var big=new E{Key=-1,Document=S(Big(-1,m,true))};
     b.Add("a",Enumerable.Range(1,n).Select(i=>new E{Key=i,Document=new byte[0],Target=big}).Concat(new[]{new E{Key=0,Document=S(D(0))}}).ToArray());
     b.Add("b",new[]{big}.Concat(Enumerable.Range(1,n+5).Select(i=>new E{Key=100000+i,Document=S(D(100000+i))})).Take(1).Concat(Enumerable.Range(1,n+5).Select(i=>new E{Key=200000+i,Document=new byte[0],Target=big})).ToArray());
     b.Build(); for(int i=1;i<=n;i++)b.LostStart(D(i)); return b.ToArray();}
   case "dup":{ // n documents with the same key of m bytes
     b.Add("c",Enumerable.Range(0,n).Select(i=>D(m==0?new BsonValue(7):new string('k',m),i.ToString())).ToArray()); return b.Build().ToArray();}
   case "pairs": case "uniq": case "pairssame": case "pairsdam": case "uniqdam": { var t=new string('t',m);
     b.Add("c",Enumerable.Range(0,n).Select(i=>new BsonDocument{["_id"]=s.StartsWith("uniq")?i:i/2,["n"]=s=="pairssame"?0:i,["t"]=t}).ToArray()); if(s.EndsWith("dam"))b.Add("zz",D(1)); b.Build(); if(s.EndsWith("dam"))Array.Clear(b[b.CollectionPage(1)],0,4096); return b.ToArray();}
   case "dupctl":{
     b.Add("c",Enumerable.Range(0,n).Select(i=>D(new string('\u0001',m),i.ToString())).ToArray()); return b.Build().ToArray();}
   default:{ // rep|cross|own|sec _ intact|dam _ name _ collections ; n entries for each, m MB
     var q=s.Split('_'); var c=int.Parse(q[3]); var name=q[2]=="chunks"?"_chunks":"c"; var id=(BsonValue)(q[2]=="valid"?"f\\00001":q[2]=="chunks"?"bad":"big"); if(q[2]=="valid")name="_chunks";
     E first=null;
     for(int k=0;k<c;k++){var l=new List<E>();
       for(int i=0;i<n;i++){
         if(first==null){first=new E{Key=id,Document=S(Big(id,m,true))};l.Add(first);continue;}
         var key=q[0].StartsWith("diff")?(BsonValue)("k"+i):id;
         if(q[0]=="cross"||q[0]=="diffcross")l.Add(new E{Key=key,Document=new byte[0],Target=first});
         else l.Add(new E{Key=key,Document=new byte[0],Share=first});}
       if(q[0]!="cross"&&k>0)l.Add(new E{Key="own"+k,Document=S(D("own"+k))});
       b.Add(k==0?name:"d"+k,l.ToArray());}
     if(q[1]=="dam")b.Add("zz",D(1));
     b.Build(); if(q[1]=="dam")Array.Clear(b[b.CollectionPage(c)],0,4096);
     return b.ToArray();}
  }
 }
 static void Main(string[] a){
  if(a[0]=="make"){File.WriteAllBytes(a[1],Make(a[2],int.Parse(a[3]),int.Parse(a[4])));Console.WriteLine($"{a[2]} {a[3]} {a[4]}: {new FileInfo(a[1]).Length>>10} KB");return;}
  var f=a[1]+"."+a[2]+".up"; File.Copy(a[1],f,true); var w=Stopwatch.StartNew(); string r;
  try{using var db=new LiteDatabase($"Filename={f};Upgrade=true"+(Environment.GetEnvironmentVariable("ENC")!=null?";Password=pw":"")); r=string.Join(" ",db.GetCollectionNames().Select(c=>c+"="+db.GetCollection(c).Count()));
   if(a.Length>3)foreach(var x in db.GetCollection("_rebuild_errors").FindAll().Take(int.Parse(a[3])))Console.WriteLine("   "+x["collection"].ToString()+": "+x["message"].AsString);}
  catch(Exception x){r=x.GetType().Name+" "+x.Message.Substring(0,Math.Min(200,x.Message.Length));}
  Console.WriteLine($"{a[2]}: {w.Elapsed.TotalSeconds:0.0}s peak {Process.GetCurrentProcess().PeakWorkingSet64>>20} MB alloc {GC.GetTotalAllocatedBytes()>>20} MB, new file {(File.Exists(f)?new FileInfo(f).Length>>10:0)} KB  {r}");
  foreach(var x in Directory.GetFiles(Path.GetDirectoryName(f),Path.GetFileNameWithoutExtension(f)+"*").Concat(Directory.GetFiles(Path.GetDirectoryName(f),"*backup*")).Where(x=>x.Contains(".up")||x.Contains("backup")))File.Delete(x);
 }}
