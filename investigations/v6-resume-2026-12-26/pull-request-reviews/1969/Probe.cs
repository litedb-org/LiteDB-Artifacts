using LiteDB; using LiteDB.Engine; using System; using System.IO; using System.Linq;
class Short:MemoryStream{ int max; public Short(byte[] b,int m):base(b){max=m;} public override int Read(byte[] b,int o,int c)=>base.Read(b,o,Math.Min(c,max)); }
class Sync:FileStream{ public int Durable,Plain; public Sync(string p):base(p,FileMode.Create,FileAccess.ReadWrite){} public override void Flush(){Plain++;base.Flush();} public override void Flush(bool d){ if(d)Durable++; else Plain++; base.Flush(d);} }
class FailPos:MemoryStream{ public bool dead; public FailPos(byte[] b):base(b){} public override int Read(byte[] b,int o,int c){ if(Position>=40000){dead=true; throw new IOException("ROOT CAUSE: device lost");} return base.Read(b,o,c);} public override long Position{get=>base.Position;set{ if(dead) throw new ObjectDisposedException("position restore"); base.Position=value;}} }
static class P{
 static string S(string f){ try{ return File.ReadAllBytes(f).Length.ToString(); }catch(Exception e){return e.Message;} }
 static void T(string n,Func<string> f){ string r; try{r=f();}catch(Exception e){r="THROWS "+e.GetType().Name+": "+e.Message.Split('\n')[0];} Console.WriteLine($"[{n}] {r}"); }
 static string Q(Stream s,string pw=null){ s.Position=0; using var db=new LiteDatabase(new LiteEngine(new EngineSettings{DataStream=s,Password=pw})); var c=db.GetCollection("docs"); var a=c.FindAll().ToList(); return $"docs={a.Count} byName={c.Count(Query.EQ("name","n5"))} userVersion={db.UserVersion} UTC_DATE={db.UtcDate} when={(a.Count>0?a[0]["when"].AsDateTime.ToString("HH:mm")+"/"+a[0]["when"].AsDateTime.Kind:"-")} timeout={db.Timeout} limit={db.LimitSize} checkpoint={db.CheckpointSize}"; }
 static void Main(string[] a){
  var file=a[1];
  if(a[0]=="big"){ T("big "+new FileInfo(file).Length/1048576+" MB",()=>{ using var s=File.OpenRead(file); using var d=new FileStream(file+".out",FileMode.Create,FileAccess.ReadWrite); try{ return LiteEngine.Upgrade(s,d)+" dest="+d.Length/1048576+" MB"; } finally{ Console.WriteLine("peak RSS MB "+System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64/1048576);} }); return; }
  if(a[0]=="bigfile"){ var cp=file+".copy.db"; File.Copy(file,cp,true); T("file upgrade",()=>{ using(var db=new LiteDatabase("filename="+cp+";upgrade=true")) return "docs="+db.GetCollection("docs").Count(); }); Console.WriteLine("peak RSS MB "+System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64/1048576); return; }
  var v4=File.ReadAllBytes(file);
  T("stream upgrade",()=>{ var d=new MemoryStream(); var r=LiteEngine.Upgrade(new MemoryStream(v4),d); return r+" "+Q(d); });
  T("file upgrade",()=>{ var f="/tmp/h/data/f"+Guid.NewGuid().ToString("N")+".db"; File.WriteAllBytes(f,v4); using(new LiteDatabase("filename="+f+";upgrade=true")){} using var s=new MemoryStream(); s.Write(File.ReadAllBytes(f)); return Q(s); });
  foreach(var m in new[]{4096,4095,2048,1000}) T("short reads max "+m,()=>{ var d=new MemoryStream(); var r=LiteEngine.Upgrade(new Short(v4,m),d); return r+" "+Q(d); });
  T("truncated source to 50%",()=>{ var d=new MemoryStream(); var r=LiteEngine.Upgrade(new MemoryStream(v4.Take(v4.Length/2/4096*4096).ToArray()),d); return r+" "+Q(d); });
  T("second upgrade of result",()=>{ var d=new MemoryStream(); LiteEngine.Upgrade(new MemoryStream(v4),d); Console.WriteLine("  result file version byte = "+d.ToArray()[59]); return LiteEngine.Upgrade(d,new MemoryStream()).ToString(); });
  T("garbage starting with 0x01",()=>{ var g=new byte[20000]; new Random(3).NextBytes(g); g[0]=1; return LiteEngine.Upgrade(new MemoryStream(g),new MemoryStream()).ToString(); });
  T("EngineSettings Upgrade=true + DataStream",()=>{ var s=new MemoryStream(); s.Write(v4); s.Position=0; try{ using var e=new LiteEngine(new EngineSettings{DataStream=s,Upgrade=true}); return "opened"; } finally{ Console.WriteLine("  source unchanged: "+s.ToArray().SequenceEqual(v4)); } });
  T("flush to disk",()=>{ using var d=new Sync("/tmp/h/data/sync.db"); LiteEngine.Upgrade(new MemoryStream(v4),d); return $"Flush()={d.Plain} Flush(true)={d.Durable}"; });
  T("read error masked",()=>LiteEngine.Upgrade(new FailPos(v4),new MemoryStream()).ToString());
  T("wrong password / missing",()=>LiteEngine.Upgrade(new MemoryStream(v4),new MemoryStream(),"x").ToString());
 }
}
