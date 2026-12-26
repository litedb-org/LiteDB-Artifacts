using System;using System.IO;using System.Linq;using System.Collections.Generic;using LiteDB;using LiteDB.Tests;using E=LiteDB.Tests.V7Builder.Entry;
static class G{
 static BsonDocument D(BsonValue id)=>new BsonDocument{["_id"]=id};
 static byte[] S(BsonDocument d)=>BsonSerializer.Serialize(d);
 static E En(BsonValue k)=>new E{Key=k,Document=S(D(k))};
 public static byte[] Make(V7Builder b,string s,int n,int m,Action<V7Builder,int> dam,Func<V7Builder,byte,IEnumerable<uint>> pages){
  var q=s.Split('_');
  switch(q[0]){
   // late_<R|O>_<flags>: pairs of equal keys, blocks and entries in random places. flags: z = lost collection, p = each data page counts one block more, i=each index page damaged
   case "late":{ b.ShuffleBlocks=b.ShuffleNodes=q[1]=="R";
     b.Add("c",Enumerable.Range(0,n).Select(i=>En(m==0?i/2:i/m)).ToArray()); b.Add("zz",En(1)); b.Build();
     if(q[2].Contains('z'))dam(b,1);
     if(q[2].Contains('p'))foreach(var p in pages(b,4))b.Set(p,13,(ushort)(BitConverter.ToUInt16(b[p],13)+1));
     if(q[2].Contains('g'))foreach(var p in pages(b,4)){b[p][4095]=7;} // garbage at the end
     if(q[2].Contains('i'))foreach(var p in pages(b,3))b.Set(p,13,(ushort)(BitConverter.ToUInt16(b[p],13)+1));
     if(q[2].Contains('w'))foreach(var p in pages(b,4))Array.Clear(b[p],0,4096); // data lost
     if(q[2].Contains('m'))foreach(var p in pages(b,4))b.Set(p,0,p+1); // wrong number
     return b.ToArray();}
   // uniq_<R|O>_<flags>
   case "one":{ b.ShuffleBlocks=b.ShuffleNodes=q[1]=="R";
     b.Add("c",Enumerable.Range(0,n).Select(i=>{var e=En(i);if(m>0)e.Document=S(new BsonDocument{["_id"]=i,["t"]=new string('t',m)});return e;}).ToArray()); b.Add("zz",En(1)); b.Build();
     if(q[2].Contains('z'))dam(b,1);
     if(q[2].Contains('p'))foreach(var p in pages(b,4))b.Set(p,13,(ushort)(BitConverter.ToUInt16(b[p],13)+1));
     if(q[2].Contains('i'))foreach(var p in pages(b,3))b.Set(p,13,(ushort)(BitConverter.ToUInt16(b[p],13)+1));
     if(q[2].Contains('w'))foreach(var p in pages(b,4))Array.Clear(b[p],0,4096);
     if(q[2].Contains('m'))foreach(var p in pages(b,4))b.Set(p,0,p+1);
     if(q[2].Contains('t')){ var a=b.ToArray(); return a; }
     return b.ToArray();}
   // cols_<n entries kind>: many collections (m) that all lead to the same n documents of the first one
   case "cols":{ var first=Enumerable.Range(0,n).Select(i=>{var e=En(i); if(q[1]=="big")e.Document=S(P.Big(i,int.Parse(q[2]),true)); return e;}).ToList(); b.Add("c",first.ToArray());
     for(int k=1;k<m;k++)b.Add("d"+k,first.Select(x=>new E{Key=q.Length>3&&q[3]=="diff"?"k"+x.Key.AsInt32:x.Key,Document=new byte[0],Target=x}).ToArray());
     return b.Build().ToArray();}
   // sec_<kind>_<slots>: second indexes
   case "sec":{ int slots=int.Parse(q[2]); var l=Enumerable.Range(0,n).Select(i=>En(q[1]=="dupz"||q[1]=="dup"?i/2:i)).ToList(); E big=null;
     if(q[1].StartsWith("big")){big=new E{Key="big",Document=S(P.Big("big",m,true))};l=new List<E>{big};}
     var ex=new List<List<E>>();
     b.Add("c",l.ToArray());
     if(q[1]=="bigother"){b.Add("d",En(1),En(2));}
     for(int k=0;k<slots;k++)ex.Add(Enumerable.Range(0,n).OrderBy(x=>b.Rnd.Next()).Select(i=>new E{Key=i,Document=new byte[0],Target=big??l[i]}).ToList());
     b.Extra[q[1]=="bigother"?1:0]=ex; b.ShuffleBlocks=b.ShuffleNodes=true;
     b.Add("zz",En(1)); b.Build(); int zz=q[1]=="bigother"?2:1;
     if(q[1].EndsWith("z")||q[1]=="bigother")dam(b,zz);
     if(q[1]=="lostz"||q[1]=="lostzz")foreach(var e in l)b.Set(e.NodePage,e.LinkOffset,9999999u); // _id entries lead nowhere
     if(q[1]=="cntz")b.Set(b.CollectionPage(0),0,b.CollectionPage(0));
     if(q[1]=="wipez")foreach(var p in l.Select(x=>x.NodePage).Distinct())Array.Clear(b[p],0,4096); // _id index lost
     if(q[1]=="nodataz")foreach(var p in l.Select(x=>x.Page).Distinct())Array.Clear(b[p],0,4096);
     return b.ToArray();}
   // chunk_<kind>: n chunks
   case "chunk":{ b.ShuffleNodes=b.ShuffleBlocks=true; BsonValue id(int i)=>q[1]=="same"?"f\\00000":q[1]=="bad"?"x"+i/2:q[1]=="case"?(i%2==0?"f":"F")+"\\"+(i/2).ToString("00000"):"f\\"+(i/2).ToString("00000");
     var data=new byte[m]; b.Add("_files",new[]{"f","F"}.Take(q[1]=="case"?2:1).Select(x=>En(x)).ToArray());
     b.Add("_chunks",Enumerable.Range(0,n).Select(i=>new E{Key=id(i),Document=S(new BsonDocument{["_id"]=id(i),["data"]=data})}).ToArray()); b.Add("zz",En(1)); b.Build(); if(q[2]=="z")dam(b,2); return b.ToArray();}
   // starts_: n documents with extend pages whose blocks lost the link
   case "starts":{ var l=Enumerable.Range(0,n).Select(i=>new E{Key=i,Document=S(new BsonDocument{["_id"]=i,["t"]=new string('t',m)}),Force=true}).ToArray(); b.ShuffleNodes=b.ShuffleBlocks=q[1]=="R"; b.Add("c",l); b.Build();
     if(q[2]=="x")foreach(var e in l)b.Set(e.Page,e.BlockOffset+2,0xFFFFFFu);
     if(q[2]=="one")foreach(var e in l)b.Set(e.Page,e.BlockOffset+2,l[0].Extend); // all blocks lead to the first document
     if(q[2]=="rot")for(int i=0;i<n;i++)b.Set(l[i].Page,l[i].BlockOffset+2,l[(i+1)%n/2*2].Extend);
     if(q[2]=="ent")foreach(var e in l.Skip(1))b.Relink(e,l[0]); // all entries lead to the first document
     if(q[2]=="entx")foreach(var e in l.Skip(1)){b.Relink(e,l[0]);b.Set(e.Page,e.BlockOffset+2,0xFFFFFFu);}
     return b.ToArray();}
   case "flip":{ var x=new E{Key=9,Document=new byte[0],Extend=0x10000,FixedIndex=100}; var a=En(1); var c=En(1); var z=new E{Key=10,Document=new byte[0],Extend=0x20000};
     b.Add("c",x,a,c,z); b.Add("ok",Enumerable.Range(0,n).Select(i=>En(i)).ToArray()); b.Add("zz",En(1)); b.Build(); b.Set(z.Page,z.BlockOffset+2,x.Page); b.Set(x.Page,13,(ushort)100); if(q[1]=="z")dam(b,2);
     return b.ToArray();}
   case "exch":{ // n entries that each lead to the document of the next one
     var l=Enumerable.Range(0,n).Select(i=>En(q[1]=="dup"?i/2:i)).ToArray(); b.ShuffleNodes=true; b.ShuffleBlocks=q[2].Contains('s'); b.Add("c",l); b.Add("zz",En(1)); b.Build(); for(int i=0;i<n;i++)b.Relink(l[i],l[q[1]=="rnd"?(int)(i*7919L%n):(i+1)%n]); if(q[2].Contains('z'))dam(b,1); return b.ToArray();}
   case "bigexch":{ // the same with extend pages, m bytes each; x: links of the blocks are lost
     var l=Enumerable.Range(0,n).Select(i=>new E{Key=i,Document=S(new BsonDocument{["_id"]=i,["t"]=new string('t',m)}),Force=true}).ToArray(); b.ShuffleNodes=b.ShuffleBlocks=true; b.Add("c",l); b.Add("zz",En(1)); b.Build(); for(int i=0;i<n;i++)b.Relink(l[i],l[(i+1)%n]); if(q[1].Contains('x'))for(int i=0;i<n;i+=2)b.Set(l[i].Page,l[i].BlockOffset+2,0xFFFFFFu); if(q[1].Contains('z'))dam(b,1); return b.ToArray();}
   }
  return null;
 }}
