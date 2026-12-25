using System; using System.IO; using System.Linq; using System.Collections.Generic; using System.Collections.Concurrent; using System.Diagnostics; using System.Threading; using LiteDB;
static class P {
  static string D; static int Seconds; static string Id; static bool uniform;
  static ConcurrentDictionary<string,int> Errors=new(); static ConcurrentDictionary<string,long> Max=new(); static ConcurrentDictionary<string,int> Ops=new();
  static void Err(string op,Exception e){ var k=op+" | "+e.GetType().Name+": "+e.Message.Split('\n')[0]; k=System.Text.RegularExpressions.Regex.Replace(k,@"process \d+","process N"); if(k.Length>260)k=k[..260]; if(Errors.AddOrUpdate(k,1,(_,n)=>n+1)==1 && !Expected(e)) File.AppendAllText(Path.Combine(D,"unexpected.txt"),Id+" "+op+" "+e+"\n\n"); }
  static bool Expected(Exception e)=> e.Message.Contains("requires the only participant")||e.Message.Contains("Incompatible Shared engine settings")||e.Message.Contains("admission refused");
  static int Main(string[] a){
    if(a[0]=="child"){ D=a[1]; Seconds=int.Parse(a[2]); Id=a[3]; uniform=a[4]=="1"; return Child(); }
    D=Path.Combine(Path.GetTempPath(),"b-opus-s-"+Guid.NewGuid().ToString("n")); Directory.CreateDirectory(D); Seconds=int.Parse(a[1]); int n=int.Parse(a[2]); uniform=a.Length>3&&a[3]=="uniform"; bool kill=a.Contains("kill");
    var sw=Stopwatch.StartNew(); var rnd=new Random(); int next=0; var ps=new List<Process>(); int kills=0;
    Process Start(){ var left=Seconds-(int)sw.Elapsed.TotalSeconds; var i=new ProcessStartInfo("dotnet"){UseShellExecute=false}; foreach(var x in new[]{typeof(P).Assembly.Location,"child",D,Math.Max(1,left).ToString(),"p"+next++,uniform?"1":"0"}) i.ArgumentList.Add(x); return Process.Start(i); }
    for(int i=0;i<n;i++) ps.Add(Start());
    while(sw.Elapsed.TotalSeconds<Seconds-3){ Thread.Sleep(700); if(kill){ var k=rnd.Next(n); try{ ps[k].Kill(); ps[k].WaitForExit(); kills++; }catch{} ps[k]=Start(); } }
    foreach(var p in ps){ if(!p.WaitForExit(30000)){ Console.WriteLine($"HANG: child {p.Id} did not exit; leaving dump"); try{p.Kill();}catch{} } else if(p.ExitCode!=0&&p.ExitCode!=137) Console.WriteLine("exit "+p.ExitCode); }
    Console.WriteLine($"kills={kills}");
    foreach(var f in new[]{"a.db","b.db"}){ var path=Path.Combine(D,f); var acked=Directory.GetFiles(D,f+".ack.*").SelectMany(File.ReadLines).Where(l=>l.EndsWith(";")).Select(l=>l.TrimEnd(';')).ToHashSet();
      var log=new FileInfo(path[..^3]+"-log.db"); Console.WriteLine($"{f} log={(log.Exists?log.Length:-1)}");
      using var db=new LiteDatabase($"filename={path};connection=direct"); var have=db.GetCollection("c").FindAll().Select(d=>d["_id"].AsString).ToHashSet(); Console.WriteLine($"{f}: acked {acked.Count} have {have.Count} missing {acked.Count(x=>!have.Contains(x))}"); }
    if(File.Exists(Path.Combine(D,"unexpected.txt"))) Console.WriteLine(File.ReadAllText(Path.Combine(D,"unexpected.txt")));
    foreach(var g in Directory.GetFiles(D,"*.stats").SelectMany(File.ReadLines).Select(l=>l.Split('\t')).GroupBy(l=>l[0]).OrderBy(g=>g.Key)) Console.WriteLine($"{g.Sum(l=>long.Parse(l[1])),7} max {g.Max(l=>long.Parse(l[2])),6} {g.Key}");
    Directory.Delete(D,true); return 0;
  }
  static int Child(){
    var until=Stopwatch.StartNew(); var ts=Enumerable.Range(0,3).Select(t=>new Thread(()=>Work(t,until)){IsBackground=true}).ToArray(); foreach(var t in ts)t.Start();
    foreach(var t in ts) if(!t.Join(TimeSpan.FromSeconds(Seconds+20))) { File.AppendAllText(Path.Combine(D,"unexpected.txt"),Id+" HANG thread\n"); Thread.Sleep(5000); return 5; }
    File.WriteAllLines(Path.Combine(D,Id+".stats"),Ops.Select(o=>$"op {o.Key}\t{o.Value}\t{Max[o.Key]}").Concat(Errors.Select(e=>$"err {e.Key}\t{e.Value}\t0"))); return 0;
  }
  static void Work(int t,Stopwatch until){
    var r=new Random(HashCode.Combine(Id,t,Environment.TickCount)); int seq=0; var mine=new Dictionary<string,List<string>>{["a.db"]=new(),["b.db"]=new()};
    var acks=mine.Keys.ToDictionary(k=>k,k=>new StreamWriter(Path.Combine(D,$"{k}.ack.{Id}.{t}")){AutoFlush=true});
    while(until.Elapsed.TotalSeconds<Seconds){
      var f=r.Next(2)==0?"a.db":"b.db"; var path=Path.Combine(D,f); var linger=uniform?200:new[]{0,15,100,1000}[r.Next(4)]; var durable=uniform||r.Next(2)==0; var cs=$"filename={path};shared linger={linger};durable commits={durable}";
      var op=r.Next(100); string name=op<45?"insert":op<75?"read":op<85?"readonly":op<92?"direct":op<95?"rebuild":op<97?"release":"tx"; var sw=Stopwatch.StartNew();
      void Check(LiteDatabase db){ var have=db.GetCollection("c").FindAll().Select(d=>d["_id"].AsString).ToHashSet(); var miss=mine[f].Where(x=>!have.Contains(x)).ToList(); if(miss.Count>0) throw new Exception($"LOST {miss.Count} of {mine[f].Count} in {name}"); }
      try{ switch(name){
        case "insert": { var ids=new List<string>(); using(var db=new LiteDatabase(cs+";connection=shared")){ for(int i=r.Next(1,4);i>0;i--){ var id=$"{Id}-{t}-{seq++}"; db.GetCollection("c").Insert(new BsonDocument{["_id"]=id,["p"]=new string('x',r.Next(200))}); ids.Add(id); acks[f].WriteLine(id+";"); mine[f].Add(id);} } break; }
        case "read": using(var db=new LiteDatabase(cs+";connection=shared")) Check(db); break;
        case "readonly": using(var db=new LiteDatabase(cs+";connection=shared;readonly=true")) Check(db); break;
        case "direct": using(var db=new LiteDatabase(cs+";connection=direct")){ Check(db); var id=$"{Id}-{t}-{seq++}"; db.GetCollection("c").Insert(new BsonDocument{["_id"]=id}); acks[f].WriteLine(id+";"); mine[f].Add(id);} break;
        case "rebuild": using(var db=new LiteDatabase(cs+";connection=shared")){ db.Rebuild(); Check(db);} break;
        case "release": LiteDatabase.ReleaseIdle(path); break;
        case "tx": using(var db=new LiteDatabase(cs+";connection=shared")){ var id=$"{Id}-{t}-{seq++}"; db.BeginTrans(); db.GetCollection("c").Insert(new BsonDocument{["_id"]=id}); if(r.Next(2)==0){ db.Commit(); acks[f].WriteLine(id+";"); mine[f].Add(id);} } break;
      } }catch(Exception e){ if(!(e is FileNotFoundException)) Err(name,e); }
      Ops.AddOrUpdate(name,1,(_,n)=>n+1); Max.AddOrUpdate(name,sw.ElapsedMilliseconds,(_,m)=>Math.Max(m,sw.ElapsedMilliseconds));
      if(r.Next(4)==0) Thread.Sleep(r.Next(60));
    }
  }
}
