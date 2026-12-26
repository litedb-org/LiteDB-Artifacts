using System; using System.IO; using System.Linq; using System.Threading; using System.Collections.Generic; using System.Diagnostics; using System.IO.MemoryMappedFiles;
using LiteDB;
static class Stress {
  // run procs threads seconds durable linger shareConn kill seed [cycle]
  static readonly bool HANDLES=Environment.GetEnvironmentVariable("B_HANDLES")=="1", ABANDON=Environment.GetEnvironmentVariable("B_ABANDON")=="1"; static readonly bool LONG=Environment.GetEnvironmentVariable("B_LONG")=="1", INT=Environment.GetEnvironmentVariable("B_INT")=="1"; static readonly string EXTRA=Environment.GetEnvironmentVariable("B_EXTRA")??"";
  internal static int Run(string[] a) {
    int procs=int.Parse(a[1]), threads=int.Parse(a[2]), secs=int.Parse(a[3]); var kill=int.Parse(a[7]);
    var dir = Path.Combine(Path.GetTempPath(), "b-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    var ack = dir + "/ack.bin"; File.WriteAllBytes(ack, new byte[8*4096]);
    using (var db = new LiteDatabase($"filename={dir}/x.db;connection=shared;{EXTRA}")) { if (LONG) db.Timeout=TimeSpan.FromSeconds(1); db.CheckpointSize = 60; db.GetCollection("n").EnsureIndex("w"); }
    var live = new Process[procs]; int spawned=0, bad=0; var clock=Stopwatch.StartNew(); var rnd=new Random(int.Parse(a[8]));
    int gen=0;
    Process Spawn(int i) { if (++spawned>60) return null;
      var p=new Process{StartInfo=new ProcessStartInfo("dotnet"){RedirectStandardOutput=true,RedirectStandardError=true}};
      foreach (var x in new[]{typeof(Stress).Assembly.Location,"child",dir,i.ToString(),threads.ToString(),Math.Max(1,secs-(int)clock.Elapsed.TotalSeconds).ToString(),a[4],a[5],a[6],(rnd.Next()).ToString()}) p.StartInfo.ArgumentList.Add(x);
      p.OutputDataReceived+=(s,e)=>{ if(e.Data!=null){ lock(live) Console.WriteLine($"[{i}] {e.Data}"); if (e.Data.StartsWith("BAD")) Interlocked.Increment(ref bad);} };
      p.ErrorDataReceived+=(s,e)=>{ if(e.Data!=null) lock(live) Console.WriteLine($"[{i}] ERR {e.Data}"); };
      p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); return p; }
    for (var i=0;i<procs;i++) live[i]=Spawn(i);
    while (clock.Elapsed.TotalSeconds<secs) { Thread.Sleep(300+rnd.Next(700)); if (kill==2) { var k=rnd.Next(procs); if (!live[k].HasExited) { Sig("-STOP",live[k].Id); Thread.Sleep(50+rnd.Next(400)); Sig("-CONT",live[k].Id);} } else if (kill!=0) { var k=rnd.Next(procs); if (live[k]!=null&&!live[k].HasExited) { live[k].Kill(); live[k].WaitForExit(); gen++; live[k]=Spawn(k);} } }
    foreach (var p in live) if (p!=null) { if (!p.WaitForExit(40000)) { Console.WriteLine("BAD hang, killing child"); bad++; p.Kill(); } p.WaitForExit(); if (p.ExitCode!=0&&p.ExitCode!=137) Console.WriteLine("exit "+p.ExitCode); }
    var acks = File.ReadAllBytes(ack); 
    using (var db = new LiteDatabase($"filename={dir}/x.db;connection=shared;{EXTRA}")) {
      long total=0; for (int w=0;w<procs*threads;w++) { var n=db.GetCollection("n").FindById(w)?["n"].AsInt64??0; var k=BitConverter.ToInt64(acks,w*64); total+=n; if (n<k) { Console.WriteLine($"BAD final writer {w} acked {k} has {n}"); bad++; } }
      Console.WriteLine($"done bad={bad} commits={total} kills={gen} log={db.GetCollection("l").Count()}");
    }
    if (bad==0) Directory.Delete(dir,true); else Console.WriteLine("kept "+dir);
    return bad==0?0:1;
  }
  static void Sig(string s,int pid){ using var p=Process.Start("kill",new[]{s,pid.ToString()}); p.WaitForExit(); }
  internal static unsafe int Child(string[] a) {
    string dir=a[1]; int me=int.Parse(a[2]), threads=int.Parse(a[3]), secs=int.Parse(a[4]); var seed=int.Parse(a[8]);
    var cs=$"filename={dir}/x.db;connection=shared;durable commits={a[5]};shared linger={a[6]};{EXTRA}"; var share=a[7];
    using var mm=MemoryMappedFile.CreateFromFile(dir+"/ack.bin",FileMode.Open); using var v=mm.CreateViewAccessor();
    int writers=0; for(int i=0;i<64;i++) writers=64;
    long ops=0, reads=0; var errs=new Dictionary<string,int>(); var clock=Stopwatch.StartNew();
    var one = share=="1" ? new LiteDatabase(cs) : null;
    var ts=Enumerable.Range(0,threads).Select(t=>{ var th=new Thread(()=>{
      int id=me*threads+t; var r=new Random(seed+t); var db=one; long seq=-1; 
      while (clock.Elapsed.TotalSeconds<secs) {
        try {
          db ??= new LiteDatabase(cs);
          var n=db.GetCollection("n");
          if (seq<0) { var had=n.FindById(id)?["n"].AsInt64??0; var ak=v.ReadInt64(id*64); if (had<ak) Console.WriteLine($"BAD lost after restart w={id} acked={ak} has={had}"); seq=had; }
          var act=r.Next(100);
          if (act<30) { n.Upsert(new BsonDocument{["_id"]=id,["w"]=id,["n"]=seq+1,["x"]=seq+1,["y"]=-(seq+1)}); seq++; v.Write(id*64,seq); Interlocked.Increment(ref ops); }
          else if (act<40) { db.BeginTrans(); try { n.Upsert(new BsonDocument{["_id"]=id,["w"]=id,["n"]=seq+1}); db.GetCollection("l").Insert(new BsonDocument{["w"]=id,["s"]=seq+1,["p"]=new byte[r.Next(3000)]});
              if (LONG && r.Next(10)==0) Thread.Sleep(1600); if (r.Next(5)==0) { db.Rollback(); } else { if (!db.Commit()) Console.WriteLine("BAD commit false"); seq++; v.Write(id*64,seq); Interlocked.Increment(ref ops);} } catch { for (int z=0;z<50;z++) try { db.Rollback(); break; } catch (ThreadInterruptedException) {} catch (Exception x) { Console.WriteLine("EXCR "+x.Message); break; } throw; } }
          else if (act==40 && HANDLES) { using var tx=db.BeginTransaction(); tx.GetCollection("n").Upsert(new BsonDocument{["_id"]=id,["w"]=id,["n"]=seq+1}); if (r.Next(3)==0) Thread.Sleep(r.Next(120)); if (r.Next(4)==0) tx.Rollback(); else { tx.Commit(); seq++; v.Write(id*64,seq); } }
          else if (act==41 && ABANDON) { var q=seq; var th2=new Thread(()=>{ try { n.Upsert(new BsonDocument{["_id"]=id,["w"]=id,["n"]=q+1}); q++; v.Write(id*64,q); n.FindAll().Count(); n.Upsert(new BsonDocument{["_id"]=id,["w"]=id,["n"]=q+1}); q++; v.Write(id*64,q); db.BeginTrans(); n.Upsert(new BsonDocument{["_id"]=id,["w"]=id,["n"]=q+1000}); } catch (Exception e) { Console.WriteLine("EXCA "+e.Message); } }); th2.Start(); { var hit=false; while (true) try { th2.Join(); break; } catch (ThreadInterruptedException) { hit=true; } if (hit) Thread.CurrentThread.Interrupt(); } seq=q; }
          else if (act<43) { foreach (var d in db.GetCollection("l").Find(Query.All(),0,300)) { if (r.Next(60)==0) { n.Upsert(new BsonDocument{["_id"]=id,["w"]=id,["n"]=seq+1}); seq++; v.Write(id*64,seq);} } }
          else if (act<45) { var l=db.GetCollection("l"); l.DeleteMany("_id != null and s < "+(seq-20)+" and w = "+id); }
          else if (act<50) Thread.Sleep(r.Next(4)==0? 80+r.Next(60): r.Next(5));
          else if (act<51 && share=="0") { db.Dispose(); db=null; }
          else { var k=new long[writers]; for (int w=0;w<writers;w++) k[w]=v.ReadInt64(w*64); Thread.MemoryBarrier();
            var got=new Dictionary<int,long>(); foreach (var d in n.FindAll()) got[d["_id"].AsInt32]=d["n"].AsInt64;
            Interlocked.Increment(ref reads);
            for (int w=0;w<writers;w++) if (k[w]>0 && (!got.TryGetValue(w,out var g)||g<k[w])) Console.WriteLine($"BAD stale read by {id}: writer {w} acked {k[w]} saw {(got.TryGetValue(w,out var q)?q:-1)}"); }
        } catch (Exception e) { lock(errs) { var m=e.GetType().Name+": "+e.Message; m=m.Length>200?m[..200]:m; errs.TryGetValue(m,out var c); errs[m]=c+1; if (c==0 && !(e is ThreadInterruptedException)) Console.WriteLine("EXC w="+id+" "+e); } if (share=="0" && !INT) { try { db?.Dispose(); } catch(Exception x){ Console.WriteLine("EXCD "+x.Message);} db=null; } seq=-1; }
      }
      while (share=="0" && db!=null) try { db.Dispose(); break; } catch (ThreadInterruptedException) { Console.WriteLine("BAD dispose interrupted"); }
    }); th.Start(); return th;}).ToArray();
    if (INT) { var ri=new Random(seed); while (clock.Elapsed.TotalSeconds<secs-1) { Thread.Sleep(ri.Next(40)); ts[ri.Next(threads)].Interrupt(); } }
    foreach (var t in ts) t.Join(); one?.Dispose();
    Console.WriteLine($"ops={ops} reads={reads} errs={errs.Values.Sum()}"); foreach (var e in errs) Console.WriteLine($"  {e.Value} x {e.Key}");
    return 0;
  }
}
