using System.Diagnostics; using LiteDB;
if (args[0]=="driver") return Driver(args[1], int.Parse(args[2]), int.Parse(args[3]), args.Length>4?args[4]:"");
return Worker(args[1], int.Parse(args[2]), int.Parse(args[3]), args[4], args[5]);

static int Driver(string dir,int seconds,int procs,string mode){
  Directory.CreateDirectory(dir); var db=Path.Combine(dir,"x.db"); var rnd=new Random(); var sw=Stopwatch.StartNew(); int kills=0,n=0,bad=0;
  var self=Environment.ProcessPath!; var ps=new List<Process>();
  Process Start(){ var p=new ProcessStartInfo(self){RedirectStandardError=true}; foreach(var a in new[]{"worker",db,(n++).ToString(),rnd.Next().ToString(),dir,mode}) p.ArgumentList.Add(a); var x=Process.Start(p)!; x.ErrorDataReceived+=(_,e)=>{ if(e.Data!=null) lock(ps) Console.WriteLine(x.Id+": "+e.Data);}; x.BeginErrorReadLine(); return x; }
  for(int i=0;i<procs;i++) ps.Add(Start());
  while(sw.Elapsed.TotalSeconds<seconds){ Thread.Sleep(rnd.Next(20,400)); 
    for(int i=0;i<ps.Count;i++) if(ps[i].HasExited){ if(ps[i].ExitCode==77){bad++;} ps[i]=Start(); }
    if(bad>0) break;
    if(rnd.Next(3)==0){ var k=ps[rnd.Next(ps.Count)]; try{k.Kill();kills++;}catch{} } }
  foreach(var p in ps){ try{p.Kill();}catch{} p.WaitForExit(); }
  // verify
  var ack=new HashSet<string>(); foreach(var f in Directory.GetFiles(dir,"ack-*")) foreach(var l in File.ReadAllLines(f)) if(l.EndsWith(";")) ack.Add(l.TrimEnd(';'));
  using(var d=new LiteDatabase(Cs(db,mode,"shared",""))){ bad+=Check(d,"final"); var have=d.GetCollection("t").FindAll().Select(x=>x["tok"].AsString).ToHashSet(); var miss=ack.Where(a=>!have.Contains(a)).ToList(); Console.WriteLine($"acks {ack.Count} have {have.Count} missing {miss.Count} kills {kills} workers {n} bad {bad}"); if(miss.Count>0){bad++; Console.WriteLine(string.Join(",",miss.Take(5)));} }
  return bad>0?1:0; }

static string Cs(string db,string mode,string conn,string extra)=>$"Filename={db};Connection={conn};{(mode.Contains("pw")?"Password=abc;":"")}{extra}";

static int Check(LiteDatabase d,string where){
  // consistent snapshot in one query each: pairs a/b of a transaction and the counter
  var t=d.GetCollection("t").FindAll().ToList(); var toks=t.GroupBy(x=>x["tok"].AsString); int bad=0;
  foreach(var g in toks) if(g.Count()!=g.First()["cnt"].AsInt32){ bad++; Console.Error.WriteLine($"PARTIAL {where} {g.Key} {g.Count()}"); }
  var byIdx=d.GetCollection("t").Count(Query.GTE("seq",0)); 
  return bad; }

static int Worker(string db,int id,int seed,string dir,string mode){
  var rnd=new Random(seed); var pid=Environment.ProcessId; using var ack=new FileStream(Path.Combine(dir,$"ack-{id}"),FileMode.Append,FileAccess.Write,FileShare.ReadWrite,1);
  int k=0; var mine=new List<string>();
  for(int it=0; it<100000; it++){
    var linger=new[]{"","Shared Linger=0;","Shared Linger=60;"}[mode.Contains("mix")?0:0];
    int op=rnd.Next(100); string step="open";
    try{
      if(op<4 && mode.Contains("direct")){ using var d=new LiteDatabase(Cs(db,mode,"direct","")); step="dcheck"; if(Check(d,"direct")>0) return 77; step="dins"; Ins(d,rnd,pid,id,ref k,ack,mine,rnd.Next(1,30)); step="ddispose"; }
      else if(op<7 && mode.Contains("rebuild")){ using var d=new LiteDatabase(Cs(db,mode,"shared",linger)); step="rebuild"; d.Rebuild(mode.Contains("pw")?new LiteDB.Engine.RebuildOptions{Password="abc"}:null); }
      else {
        var extra=linger; if(rnd.Next(2)==0) extra+="Durable Commits=false;"; bool ro=rnd.Next(5)==0; if(ro) extra+="ReadOnly=true;";
        if(mode.Contains("cks2")&&rnd.Next(2)==0) extra+="Checkpoint Syncs=2;Checkpoint Syncs Experimental=true;";
        bool copy=false; int upto=0;
        using(var d=new LiteDatabase(Cs(db,mode,"shared",extra))){
          int m=rnd.Next(1,4); for(int j=0;j<m;j++){
            step="read"; var have=d.GetCollection("t").Find(Query.EQ("w",id)).Select(x=>x["tok"].AsString).ToHashSet(); foreach(var q in mine) if(!have.Contains(q)){ Console.Error.WriteLine($"LOST own {q} ro={ro} extra={extra} have={have.Count}"); return 77; }
            if(rnd.Next(4)==0 && Check(d,"mid "+extra)>0) return 77;
            if(!ro){ step="ins"; Ins(d,rnd,pid,id,ref k,ack,mine,rnd.Next(8)==0?rnd.Next(30,600):rnd.Next(1,8)); if(rnd.Next(10)==0){step="ckpt"; d.Checkpoint();} }
          } step="dispose"; }
      }
    } catch(Exception e) when (e is not NullReferenceException){ var s=e.ToString(); var msg=e.GetType().Name+" "+e.Message; File.AppendAllText(Path.Combine(dir,"errors.txt"),step+": "+msg.Replace("\n"," ")+"\n"); if(s.Contains("Checksum")||s.Contains("ENSURE")||s.Contains("INVALID")||s.Contains("NOT_READY")) { Console.Error.WriteLine("ERR "+step+" "+s); return 77;} }
    if(rnd.Next(3)==0) Thread.Sleep(rnd.Next(0,rnd.Next(4)==0?1300:40));
  } return 0; }

static void Ins(LiteDatabase d,Random rnd,int pid,int id,ref int k,FileStream ack,List<string> mine,int cnt){
  var tok=$"{id}-{k++}"; var c=d.GetCollection("t"); 
  if(rnd.Next(20)==0) c.EnsureIndex("w");
  var docs=Enumerable.Range(0,cnt).Select(i=>new BsonDocument{["tok"]=tok,["cnt"]=cnt,["w"]=id,["seq"]=i,["pad"]=new string('x',rnd.Next(10,900))}).ToList();
  if(rnd.Next(2)==0) c.Insert(docs); else { d.BeginTrans(); foreach(var x in docs) c.Insert(x); if(!d.Commit()) return; }
  mine.Add(tok); ack.Write(System.Text.Encoding.ASCII.GetBytes(tok+";\n")); }
