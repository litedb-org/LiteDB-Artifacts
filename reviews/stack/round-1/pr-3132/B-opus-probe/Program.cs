using System; using System.Threading; using System.IO; using System.Linq;
using LiteDB; using System.Diagnostics;
static void Log(string s) => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} [{Environment.ProcessId}] {s}");
var cs = $"filename={args[1]};connection=shared" + (args.Length > 3 ? ";" + args[3] : "");
var arg = args.Length > 2 ? int.Parse(args[2]) : 0;
switch (args[0]) {
 case "idle": { // write once, stay open and idle
   using var db = new LiteDatabase(cs); db.GetCollection("a").Insert(new BsonDocument{["x"]=1}); Log("idle"); Thread.Sleep(arg*1000); break; }
 case "tx": { using var db = new LiteDatabase(cs); db.GetCollection("a").Insert(new BsonDocument{["x"]=0}); db.BeginTrans(); db.GetCollection("a").Insert(new BsonDocument{["x"]=2}); Log("tx open"); Thread.Sleep(arg*1000); db.Commit(); Log("committed"); break; }
 case "write": { var w=Stopwatch.StartNew(); try { using var db = new LiteDatabase(cs); Log($"opened after {w.ElapsedMilliseconds} ms"); db.GetCollection("a").Insert(new BsonDocument{["x"]=3}); Log($"wrote after {w.ElapsedMilliseconds} ms"); } catch(Exception e) { Log($"FAILED after {w.ElapsedMilliseconds} ms: {e.GetType().Name}: {e.Message}"); } break; }
 case "loopwrite": { using var db = new LiteDatabase(cs); var c=db.GetCollection("a"); Log("opened"); for(var i=0;i<arg;i++){ var w=Stopwatch.StartNew(); c.Insert(new BsonDocument{["x"]=i}); if(w.ElapsedMilliseconds>500) Log($"insert {i} took {w.ElapsedMilliseconds}"); Thread.Sleep(100);} Log("done"); break; }
 case "damage": { using var db = new LiteDatabase(cs); var c=db.GetCollection("a"); Log("count="+c.Count()); if (args.Length>4) { c.Insert(new BsonDocument{["x"]=1}); }
   using (var f=new FileStream(args[1]+"-shm",FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite|FileShare.Delete)) { f.Position=64; f.WriteByte(0x55);} Log("damaged");
   try { Log("count="+c.Count()); } catch(Exception e) { Log(e.GetType().Name+": "+e.Message);} break; }
 case "late": { using var db = new LiteDatabase(cs); var c=db.GetCollection("a"); c.Count(); Log("opened"); Thread.Sleep(arg*1000); var w=Stopwatch.StartNew(); Log("count="+c.Count()+" after "+w.ElapsedMilliseconds+" ms"); c.Insert(new BsonDocument{["x"]=9}); Log($"wrote after {w.ElapsedMilliseconds} ms"); break; }
 case "reads": { using var db = new LiteDatabase(cs); var c=db.GetCollection("a"); for (var k=0;k<5;k++){ c.FindById(1);} for(var r=0;r<arg;r++){ var w=Stopwatch.StartNew(); var cpu=Process.GetCurrentProcess().TotalProcessorTime; long max=0; for(var i=0;i<2000;i++) { var q=Stopwatch.GetTimestamp(); c.FindById(1); max=Math.Max(max,Stopwatch.GetTimestamp()-q);} Log($"2000 reads {w.ElapsedMilliseconds} ms, cpu {(Process.GetCurrentProcess().TotalProcessorTime-cpu).TotalMilliseconds} ms, slowest {max*1000.0/Stopwatch.Frequency:0.00} ms"); if(r==0 && args.Length>4) { c.Insert(new BsonDocument{["x"]=5}); Log("wrote once"); for (var k=0;k<5;k++) c.FindById(1);} Thread.Sleep(200);} break; }
}
