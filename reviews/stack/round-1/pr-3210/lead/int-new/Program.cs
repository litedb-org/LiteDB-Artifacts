using System.Diagnostics; using LiteDB;
// args: seconds, mode of the interrupted worker (read|write)
var secs = int.Parse(args[0]); var write = args[1] == "write";
var file = Path.Combine(Path.GetTempPath(), "zint-" + Guid.NewGuid().ToString("n") + ".db");
var db = new LiteDatabase(file); db.Timeout = TimeSpan.FromSeconds(5);
db.GetCollection("rows").Insert(Enumerable.Range(1, 50).Select(i => new BsonDocument { ["_id"] = i, ["x"] = i }));
int id = 1000; long ops = 0; var stop = false; var errs = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
void Note(string who, Exception e) => errs.AddOrUpdate(who + " " + e.GetType().Name + ": " + e.Message.Split('\n')[0], 1, (_, n) => n + 1);
void Read() { foreach (var d in db.GetCollection("rows").Find(Query.All(), 0, 20)) { } }
void Write() => db.GetCollection("rows2").Insert(new BsonDocument { ["_id"] = Interlocked.Increment(ref id) });
var last = new long[4];
var clock = Stopwatch.StartNew();
var bg = Enumerable.Range(0, 4).Select(i => { var t = new Thread(() => { while (!Volatile.Read(ref stop)) { try { if (i == 0) Write(); else Read(); Interlocked.Increment(ref ops); } catch (Exception e) { Note("other", e); Thread.Sleep(5); } Volatile.Write(ref last[i], clock.ElapsedMilliseconds); } }) { IsBackground = true }; t.Start(); return t; }).ToArray();
var rnd = new Random(5); int workers = 0; string how = "no stall";
while (clock.Elapsed.TotalSeconds < secs)
{
    var w = new Thread(() => { try { while (true) { if (write) Write(); else Read(); } } catch (Exception e) { Note("interrupted worker", e); } }) { IsBackground = true };
    w.Start(); Thread.Sleep(rnd.Next(1, 4)); w.Interrupt(); workers++;
    if (!w.Join(8000)) { how = $"interrupted worker no. {workers} never ended"; break; }
    if (clock.ElapsedMilliseconds - last.Min() > 8000) { how = $"another thread stalled after worker no. {workers}"; break; }
    if (errs.Keys.Any(k => k.StartsWith("other"))) { how = $"another thread got an error after worker no. {workers}"; break; }
}
stop = true; foreach (var t in bg) t.Join(7000);
Console.WriteLine($"{typeof(LiteDatabase).Assembly.GetName().Version} {args[1]}: {workers} workers in {clock.Elapsed.TotalSeconds:0.0} s, {ops} other operations: {how}; threads still inside: {bg.Count(t => t.IsAlive)}");
foreach (var e in errs) Console.WriteLine($"   {e.Value} x {e.Key}");
void Step(string n, Action a) { Exception? x = null; var c = Stopwatch.StartNew(); var t = new Thread(() => { try { a(); } catch (Exception e) { x = e; } }) { IsBackground = true }; t.Start(); var d = t.Join(12000); Console.WriteLine($"   {n}: {(d ? "returned" : "STILL WAITING")} {c.ElapsedMilliseconds} ms {x?.GetType().Name} {x?.Message.Split('\n')[0]}"); }
Step("insert", Write); Step("checkpoint", () => db.Checkpoint());
var log = Path.ChangeExtension(file, null) + "-log.db"; Console.WriteLine($"   log {(File.Exists(log) ? new FileInfo(log).Length : 0)}");
Step("dispose", db.Dispose); Step("reopen+insert", () => { using var d = new LiteDatabase(file); d.GetCollection("rows2").Insert(new BsonDocument { ["_id"] = 1 }); });
foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileNameWithoutExtension(file) + "*")) try { File.Delete(f); } catch { }
Environment.Exit(0);
