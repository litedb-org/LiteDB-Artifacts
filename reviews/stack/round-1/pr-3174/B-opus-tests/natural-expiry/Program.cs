using System; using System.IO; using System.Collections.Generic; using System.Diagnostics; using System.Threading; using LiteDB;
// Parent opens Direct at a random moment around the natural end of a child's linger interval.
static class P {
  static int Main(string[] a){
    if(a[0]=="child"){ string l; while((l=Console.ReadLine())!=null){ using(var db=new LiteDatabase(l)) { if(l.Contains("durable commits=false")) db.GetCollection("c").Insert(new BsonDocument{["x"]=1}); else db.GetCollection("c").Count(); } Console.WriteLine("d"); } return 0; }
    var secs=int.Parse(a[1]); var linger=int.Parse(a[2]); var extra=a.Length>3?a[3]:""; var D=Path.Combine(Path.GetTempPath(),"b-opus-e-"+Guid.NewGuid().ToString("n")); Directory.CreateDirectory(D); var f=Path.Combine(D,"x.db");
    using(var db=new LiteDatabase($"filename={f};connection=direct")) for(int i=0;i<500;i++) db.GetCollection("c").Insert(new BsonDocument{["x"]=new string('x',500)});
    var psi=new ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true}; psi.ArgumentList.Add(typeof(P).Assembly.Location); psi.ArgumentList.Add("child"); var c=Process.Start(psi);
    var r=new Random(1); var sw=Stopwatch.StartNew(); int n=0,ok=0; long max=0; var err=new Dictionary<string,int>();
    while(sw.Elapsed.TotalSeconds<secs){ c.StandardInput.WriteLine($"filename={f};connection=shared;shared linger={linger}"+extra); c.StandardInput.Flush(); c.StandardOutput.ReadLine();
      var w=Stopwatch.StartNew(); var wait=linger-3+r.NextDouble()*30; while(w.Elapsed.TotalMilliseconds<wait) if(wait-w.Elapsed.TotalMilliseconds>2) Thread.Sleep(1);
      n++; w.Restart(); try{ using(var db=new LiteDatabase($"filename={f};connection=direct")) ok++; } catch(Exception e){ var k=e.GetType().Name+": "+e.Message.Split('\n')[0]; err[k]=err.TryGetValue(k,out var x)?x+1:1; }
      max=Math.Max(max,w.ElapsedMilliseconds); }
    Console.WriteLine($"linger={linger}{extra} attempts={n} ok={ok} max open ms={max}"); foreach(var e in err) Console.WriteLine($"  {e.Value} x {e.Key}");
    c.StandardInput.Close(); c.WaitForExit(5000); Directory.Delete(D,true); return 0; }
}
