using System.Collections.Concurrent; using System.Diagnostics; using LiteDB;
// args: seconds, extra connection string
var secs = int.Parse(args[0]);
var file = Path.Combine(Path.GetTempPath(), "zshint-" + Guid.NewGuid().ToString("n") + ".db");
var cs = $"Filename={file};Connection=Shared;" + (args.Length > 1 ? args[1] : "");
var a = new LiteDatabase(cs); var b = new LiteDatabase(cs);
a.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 0, ["x"] = 1 });
int id = 0; long ops = 0; var stop = false; var acked = new ConcurrentDictionary<int, string>(); var errs = new ConcurrentDictionary<string, int>();
void Note(string who, Exception e) => errs.AddOrUpdate(who + " " + e.GetType().Name + ": " + e.Message.Split('\n')[0], 1, (_, n) => n + 1);
void Write(LiteDatabase d, string who) { var i = Interlocked.Increment(ref id); d.GetCollection("rows").Insert(new BsonDocument { ["_id"] = i, ["p"] = new string('x', 200) }); acked[i] = who; }
void Read(LiteDatabase d) { foreach (var x in d.GetCollection("rows").Find(Query.All(), 0, 5)) { } }
var clock = Stopwatch.StartNew(); var last = new long[3];
var bg = Enumerable.Range(0, 3).Select(i => { var t = new Thread(() => { while (!Volatile.Read(ref stop)) { try { if (i == 0) Write(b, "b"); else if (i == 1) Write(a, "a"); else Read(a); Interlocked.Increment(ref ops); } catch (Exception e) { Note("other" + i, e); Thread.Sleep(5); } Volatile.Write(ref last[i], clock.ElapsedMilliseconds); } }) { IsBackground = true }; t.Start(); return t; }).ToArray();
var rnd = new Random(5); int workers = 0; var how = "no stall";
while (clock.Elapsed.TotalSeconds < secs)
{
    var w = new Thread(() => { try { while (true) { Write(a, "worker"); Read(a); } } catch (Exception e) { Note("interrupted worker", e); } }) { IsBackground = true };
    w.Start(); Thread.Sleep(rnd.Next(1, 12)); w.Interrupt(); workers++;
    if (!w.Join(15000)) { how = $"worker no. {workers} never ended"; break; }
    if (clock.ElapsedMilliseconds - last.Min() > 15000) { how = $"another thread stalled after worker no. {workers}"; break; }
}
var took = clock.Elapsed.TotalSeconds; stop = true; foreach (var t in bg) t.Join(20000);
Console.WriteLine($"{typeof(LiteDatabase).Assembly.GetName().Version} [{(args.Length > 1 ? args[1] : "")}]: {workers} workers in {took:0.0} s, {ops} other operations, {acked.Count} acknowledged: {how}; threads still inside {bg.Count(t => t.IsAlive)}");
foreach (var e in errs) Console.WriteLine($"   {e.Value} x {e.Key}");
void Step(string n, Action act) { Exception? x = null; var c = Stopwatch.StartNew(); var t = new Thread(() => { try { act(); } catch (Exception e) { x = e; } }) { IsBackground = true }; t.Start(); var d = t.Join(30000); Console.WriteLine($"   {n}: {(d ? "returned" : "STILL WAITING")} {c.ElapsedMilliseconds} ms {x?.GetType().Name} {x?.Message.Split('\n')[0]}"); }
Step("dispose a", a.Dispose); Step("dispose b", b.Dispose); Thread.Sleep(1500);
Step("cold", () => { var copy = file; using var d = new LiteDatabase(copy); var have = d.GetCollection("rows").FindAll().Select(x => x["_id"].AsInt32).ToHashSet(); var lost = acked.Where(x => !have.Contains(x.Key)).ToArray(); Console.WriteLine($"   LOST {lost.Length} of {acked.Count} acknowledged: " + string.Join(" ", lost.Take(10).Select(x => x.Value + ":" + x.Key))); });
foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileNameWithoutExtension(file) + "*")) try { File.Delete(f); } catch { }
Environment.Exit(0);
