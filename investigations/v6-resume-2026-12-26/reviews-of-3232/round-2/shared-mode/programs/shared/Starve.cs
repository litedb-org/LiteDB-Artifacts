using System; using System.IO; using System.Linq; using System.Threading; using System.Diagnostics; using LiteDB;
static class Starve {
  // starve readers durable secs [peer]
  internal static int Run(string[] a) {
    if (a[0]=="starvepeer") { using var p=new LiteDatabase(a[1]); var pc=p.GetCollection("p"); var ck=Stopwatch.StartNew(); var i=0; long worst=0; while (ck.Elapsed.TotalSeconds<double.Parse(a[2])) { var s=ck.ElapsedMilliseconds; pc.Upsert(new BsonDocument{["_id"]=1,["n"]=++i}); worst=Math.Max(worst,ck.ElapsedMilliseconds-s); Thread.Sleep(int.Parse(a[3])); } Console.WriteLine($"peer commits={i} worst={worst}ms"); return 0; }
    int readers=int.Parse(a[1]); int secs=int.Parse(a[3]); int peers=int.Parse(a[4]); int pause=int.Parse(a[5]); int rp=a.Length>6?int.Parse(a[6]):0; int to=a.Length>7?int.Parse(a[7]):10;
    var dir = Path.Combine(Path.GetTempPath(), "b-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    var cs=$"filename={dir}/x.db;connection=shared;durable commits={a[2]}";
    using var db=new LiteDatabase(cs); db.Timeout=TimeSpan.FromSeconds(to); var c=db.GetCollection("c"); c.Insert(Enumerable.Range(1,50).Select(i=>new BsonDocument{["_id"]=i}));
    var ps=Enumerable.Range(0,peers).Select(_=>Process.Start("dotnet",new[]{typeof(Starve).Assembly.Location,"starvepeer",cs,secs.ToString(),pause.ToString()})).ToArray();
    Thread.Sleep(500);
    var clock=Stopwatch.StartNew(); long reads=0, rworst=0; int rerr=0;
    var ts=Enumerable.Range(0,readers).Select(_=>{var t=new Thread(()=>{ while(clock.Elapsed.TotalSeconds<secs) { var s=clock.ElapsedMilliseconds; try { c.FindById(3); Interlocked.Increment(ref reads);} catch (Exception e) { if (Interlocked.Increment(ref rerr)<3) Console.WriteLine("read: "+e.Message);} var d=clock.ElapsedMilliseconds-s; if (d>rworst) rworst=d; if (rp>0) Thread.Sleep(rp-1); } }); t.Start(); return t;}).ToArray();
    int w=0, err=0; var lat=new System.Collections.Generic.List<long>();
    while (clock.Elapsed.TotalSeconds<secs) { var s=clock.ElapsedMilliseconds; try { c.Upsert(new BsonDocument{["_id"]=1000,["n"]=w++}); } catch (Exception e) { if (err++<3) Console.WriteLine("write: "+e.Message); } lat.Add(clock.ElapsedMilliseconds-s); Thread.Sleep(20); }
    foreach (var t in ts) t.Join(); foreach (var p in ps) p.WaitForExit(); lat.Sort();
    Console.WriteLine($"readers={readers} durable={a[2]} peers={peers}: reads={reads} worst={rworst}ms errs={rerr}; writes={lat.Count} median={lat[lat.Count/2]}ms p95={lat[lat.Count*95/100]}ms max={lat[^1]}ms errs={err}");
    return 0; }
}
