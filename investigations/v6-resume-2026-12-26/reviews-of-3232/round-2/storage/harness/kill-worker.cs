using System.Diagnostics; using LiteDB;
// worker <file> <conn-extra> <threads> <seed> : ops with ack log on stdout;  verify <file> <extra> <ackfile>
static string Pad(int seed,int n)=>new string((char)('a'+seed%26),n);
var mode=args[0];
if(mode=="worker"){
  var (f,extra,th,seed)=(args[1],args[2],int.Parse(args[3]),int.Parse(args[4]));
  try{
  using var db=new LiteDatabase($"Filename={f};{extra}");
  if(seed%3==0) db.CheckpointSize=20; else if(seed%3==1) db.CheckpointSize=200;
  var o=Console.Out; var ol=new object();
  var ts=Enumerable.Range(0,th).Select(t=>new Thread(()=>{
    var r=new Random(seed*31+t); var col=db.GetCollection("c"+t); 
    try{ col.EnsureIndex("v");
    for(int i=0;;i++){
      int id=r.Next(1,200); int v=r.Next(); int len=r.Next(5)==0?r.Next(20000):r.Next(300);
      var op=r.Next(10);
      // announce, do, ack
      if(op<8){ lock(ol){o.WriteLine($"B {t} {id} {v}");o.Flush();} col.Upsert(new BsonDocument{["_id"]=id,["v"]=v,["p"]=Pad(v&1023,len)}); lock(ol){o.WriteLine($"A {t} {id} {v}");o.Flush();} }
      else if(op==8){ lock(ol){o.WriteLine($"B {t} {id} -1");o.Flush();} col.Delete(id); lock(ol){o.WriteLine($"A {t} {id} -1");o.Flush();} }
      else if(r.Next(6)==0) db.Checkpoint();
      else foreach(var d in col.Find(Query.GT("v",v)).Take(20)) if(d["p"].AsString.Length>0&&d["p"].AsString[0]!=(char)('a'+(d["v"].AsInt32&1023)%26)) {lock(ol){o.WriteLine("X corrupt read");o.Flush();}}
    } }catch(Exception e){ lock(ol){o.WriteLine($"E {t} {e.GetType().Name} {e.Message.Replace('\n',' ')}");o.Flush();} }
  })).ToList(); ts.ForEach(t=>t.Start()); ts.ForEach(t=>t.Join());
  }catch(Exception e){ Console.WriteLine($"E open {e.GetType().Name} {e.Message.Replace('\n',' ')}"); return 3; }
  return 0;
}
if(mode=="verify"){ // prints final state or error
  try{ using var db=new LiteDatabase($"Filename={args[1]};{args[2]}");
   for(int t=0;t<int.Parse(args[3]);t++){ var col=db.GetCollection("c"+t); var all=col.FindAll().ToList();
    var ix=col.Find(Query.All("v")).Count(); if(ix!=all.Count) Console.WriteLine($"X index {ix} vs {all.Count}");
    foreach(var d in all){ if(d["p"].AsString.Any(c=>c!=(char)('a'+(d["v"].AsInt32&1023)%26))) Console.WriteLine("X payload"); Console.WriteLine($"S {t} {d["_id"].AsInt32} {d["v"].AsInt32}"); } }
   if(args.Length>4&&args[4]=="rebuild"){ db.Rebuild(); foreach(var n in Enumerable.Range(0,int.Parse(args[3]))) Console.WriteLine($"R {n} {db.GetCollection("c"+n).Count()}"); }
   Console.WriteLine("OK"); return 0;
  }catch(Exception e){ Console.WriteLine($"E verify {e.GetType().Name} {e.Message.Replace('\n',' ')}"); return 3; }
}
if(mode=="stream"){ // model test for stream databases
  int rounds=int.Parse(args[1]),seed0=int.Parse(args[2]); int bad=0;
  for(int s=seed0;s<seed0+rounds;s++){ var r=new Random(s); string pw=s%2==0?null!:"x"; bool file=s%3==0; var path=Path.GetTempFileName();
   Stream ms=file?new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite):new MemoryStream(); var model=new Dictionary<int,int>[4]; for(int t=0;t<4;t++)model[t]=new();
   string cur="";
   try{ for(int life=0;life<5;life++){ 
     var dbs=new LiteDatabase(ms); if(pw!=null&&false){} 
     using(var db=dbs){ int cp=new[]{0,5,50,1000}[r.Next(4)]; if(cp!=0) db.CheckpointSize=cp; else db.CheckpointSize=1000;
      var ts=Enumerable.Range(0,4).Select(t=>new Thread(()=>{ var rr=new Random(s*100+life*10+t); var col=db.GetCollection("c"+t); if(life==1) col.EnsureIndex("v");
        int n=rr.Next(200); for(int i=0;i<n;i++){ int id=rr.Next(1,60),v=rr.Next(); try{ if(rr.Next(5)==0){ col.Delete(id); model[t].Remove(id);} else { col.Upsert(new BsonDocument{["_id"]=id,["v"]=v,["p"]=Pad(v&1023,rr.Next(9000))}); model[t][id]=v; } }catch(Exception e){ cur+="op:"+e.GetType().Name+e.Message; return;} if(rr.Next(40)==0) db.Checkpoint(); } })).ToList(); ts.ForEach(t=>t.Start()); ts.ForEach(t=>t.Join());
      // simulated kill between calls: a copy must open
      var copy=new MemoryStream(); lock(ms){ var p=ms.Position; ms.Position=0; ms.CopyTo(copy); ms.Position=p; } copy.Position=0;
      try{ using var c=new LiteDatabase(copy); foreach(var n in c.GetCollectionNames().ToList()) foreach(var d in c.GetCollection(n).FindAll()) if(d["p"].AsString.Any(ch=>ch!=(char)('a'+(d["v"].AsInt32&1023)%26))) cur+="payload"; }catch(Exception e){ cur+="copy:"+e.GetType().Name+" "+e.Message; }
     }
     using(var db=new LiteDatabase(ms)) for(int t=0;t<4;t++){ var got=db.GetCollection("c"+t).FindAll().ToDictionary(d=>d["_id"].AsInt32,d=>d["v"].AsInt32); if(got.Count!=model[t].Count||got.Any(k=>!model[t].TryGetValue(k.Key,out var x)||x!=k.Value)) cur+=$" life{life} t{t} mismatch {got.Count}/{model[t].Count}"; }
   } }catch(Exception e){ cur+="fatal:"+e; }
   if(cur!=""){ bad++; Console.WriteLine($"seed {s} file={file}: {cur}"); } ms.Dispose(); File.Delete(path);
  }
  Console.WriteLine($"stream done bad={bad}"); return bad;
}
return 9;
