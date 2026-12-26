using LiteDB; using LiteDB.Engine; using System.Text.RegularExpressions;
namespace Fz;
// Exhaustive: fault k1 in session 1 (reader + partial checkpoints), fault k2 in the next open(s), then a working session with power loss at each op.
static class Pg {
 static EngineSettings S(Stream d,Stream l,string pw,int m,bool dur)=>new(){DataStream=d,LogStream=l,Password=pw,CheckpointSyncs=m,CheckpointSyncsExperimental=m!=4,DurableCommits=dur};
 static MemoryStream Copy(byte[] b){ var s=new MemoryStream(); s.Write(b,0,b.Length); s.Position=0; return s; }
 static string Msg(Exception e){ var s=e.GetType().Name+(e is LiteException l?l.ErrorCode:"")+" "+Regex.Replace(e.Message,"[0-9]+","#").Replace("\n"," "); return s.Length>150?s[..150]:s; }
 static void W(LiteDatabase db,int id,int v)=>db.GetCollection("docs").Upsert(new BsonDocument{["_id"]=id,["v"]=v,["x"]=new string((char)('a'+v%26),id==1?20000:3000)});
 static Dictionary<int,int> Read(LiteDatabase db){ var r=new Dictionary<int,int>(); foreach(var d in db.GetCollection("docs").FindAll()){ var v=d["v"].AsInt32; if(d["x"].AsString.Any(c=>c!=(char)('a'+v%26))) throw new Exception("CONTENT"); r[d["_id"]]=v; } return r; }
 static byte[] sd,sl;
 static void Main(string[] a){ var secs=int.Parse(a[0]); var part=int.Parse(a[1]); var until=DateTime.UtcNow.AddSeconds(secs); var tl=new SortedDictionary<string,long>(); void T(string k,long n=1)=>tl[k]=tl.GetValueOrDefault(k)+n; var ex=new Dictionary<string,int>(); long cases=0;
  foreach(var die in new[]{a[3]=="die"}) foreach(var m in new[]{4,2}) foreach(var pw in new[]{null,"x"}) foreach(var dur in new[]{true,false}) { 
   var cfg=$"die={die} pw={pw!=null} m{m} dur={dur}"; 
   for(var rs=0;rs<int.Parse(a[2]);rs++) for(var k1=1;k1<45;k1++){ if(a.Length>4&&k1!=int.Parse(a[4])) continue; var ended=false; for(var k2=0;k2<8;k2++) for(var drop=0;drop<3;drop++){ if(DateTime.UtcNow>until) goto done; if(pw!=null&&(k1+k2+drop+part)%4!=0) continue;
     var rnd=new Random(part*7919+rs*100003+k1*1000+k2*10+drop); var c=new Ctl{Off=true}; var data=new Dev([],c,"D",rnd){DropAll=drop!=1}; var log=new Dev([],c,"L",rnd){DropAll=drop!=1}; if(drop==2){ log.DropAll=false; }
     var must=new Dictionary<int,int>(); var last=new Dictionary<int,int>(); cases++;
     void Wr(LiteDatabase db,int id,int v){ last[id]=v; W(db,id,v); if(dur) must[id]=v; }
     void Sync(){ foreach(var x in last) must[x.Key]=x.Value; }
     void Sess(int n,bool reader){ LiteEngine e=null; LiteDatabase db=null; IEnumerator<BsonDocument> rd=null; try{ e=new LiteEngine(S(data,log,pw,m,dur)); db=new LiteDatabase(e,disposeOnClose:false); db.CheckpointSize=0; if(n==0){ c.Off=true; for(var i=1;i<4;i++) Wr(db,i,0); db.Checkpoint(); Sync(); for(var i=1;i<4;i++) Wr(db,i,1); c.Off=false; }
        if(reader){ rd=db.GetCollection("docs").FindAll().GetEnumerator(); rd.MoveNext(); }
        Exception f=null; var th=new Thread(()=>{ try{ for(var q=0;q<4;q++){ Wr(db,1+q%3,n*10+q+2); if(q%2==1){ db.Checkpoint(); Sync(); } } if(!reader){ db.Checkpoint(); Sync(); } }catch(Exception x){ f=x; } }); th.Start(); if(!th.Join(20000)){ Console.WriteLine("HANG "+cfg+$" k1={k1} k2={k2}"); Environment.Exit(3); } if(f!=null) throw f; }
       finally { try{ rd?.Dispose(); }catch{} if(die&&c.FailedSyncs>0) c.Dead=true; try{ db?.Dispose(); e?.Dispose(); }catch{} } }
     string Judge(byte[] d,byte[] l){ try{ var x=Copy(d); var y=Copy(l); Dictionary<int,int> h; using(var e=new LiteEngine(S(x,y,pw,4,true))) using(var db=new LiteDatabase(e,disposeOnClose:false)) h=Read(db); foreach(var q in must) if(!h.TryGetValue(q.Key,out var v)||v<q.Value) return "LOST"; return "ok"; }catch(Exception e){ return "ERR "+Msg(e); } }
     void J(string w,byte[] d,byte[] l){ var z=Judge(d,l); T($"{cfg} | {w} | {z}"); if(z!="ok"){ var key=cfg+w+z; ex[key]=ex.GetValueOrDefault(key)+1; if(ex[key]<=3){ var f=$"/tmp/litedb-2785/di/{cases}"; Console.WriteLine($"{f} {cfg} k1={k1} k2={k2} drop={drop} {w} must={string.Join(",",must)}: {z}"); File.WriteAllBytes(f+".db",d); File.WriteAllBytes(f+".log",l); } } }
     c.Ops=0; c.Off=true; c.Syncs=0; c.FailSyncAt=k1; if(a.Length>4) c.Trace=new(); c.DieOnFail=die; c.FailedSyncs=0; var fsl=0;
     try{ Sess(0,true); ended=c.FailedSyncs==0; }catch(Exception){ } fsl=c.FailedSyncs; if(ended) break;
     c.Off=true; c.Dead=false; J("after1 cached",data.ToArray(),log.ToArray()); J("after1 power",data.Lose(rnd),log.Lose(rnd));
     if(k2>0){ c.Off=false; c.Syncs=0; c.FailSyncAt=k2; c.DieOnFail=die; c.FailedSyncs=0; try{ using var e=new LiteEngine(S(data,log,pw,m,dur)); if(die) c.Dead=true; }catch(Exception){ } var hit=c.FailedSyncs>0; c.Off=true; c.Dead=false; T("second open faults hit="+hit); J("after2 cached",data.ToArray(),log.ToArray()); J("after2 power",data.Lose(rnd),log.Lose(rnd)); if(!hit) k2=99; }
     c.DieOnFail=false; c.Off=false; c.Syncs=0; c.FailSyncAt=-1; c.FailedSyncs=0; c.Dead=false; c.Trace?.Add("--- session 3"); var im=new List<(byte[],byte[],Dictionary<int,int>)>(); c.Sample=w=>{ if(w.EndsWith("sync")||rnd.Next(5)==0) im.Add((data.Dur(),log.Dur(),new(must))); }; string err=null; try{ Sess(3,false); }catch(Exception x){ err=Msg(x); } c.Sample=null; if(a.Length>4){ Console.WriteLine(string.Join("\n",c.Trace)); } c.Off=true; if(err!=null) T(cfg+" | WORK "+err);
     var keep=must; if(a.Length>4){ var ix=0; foreach(var (d,l,mu) in im){ must=mu; Console.WriteLine($"img{ix++} D{d.Length} L{l.Length} "+Judge(d,l)); } Environment.Exit(0); } foreach(var (d,l,mu) in im){ must=mu; J("after work power",d,l); } must=keep; J("end",data.ToArray(),log.ToArray());
    } if(ended) break; } }
  done: Console.WriteLine($"cases {cases}"); foreach(var t in tl) Console.WriteLine($"{t.Value}\t{t.Key}"); } }
