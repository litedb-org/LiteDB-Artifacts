using LiteDB; using System.Collections.Concurrent; using System.Diagnostics;
// streams <kind mem|file|memlog|filelog> <seconds> <interrupt 0|1> [password]: Dispose of a stream database beside running calls; reopen the same stream(s); every acknowledged insert must be there
var kind = args[0]; var secs = int.Parse(args[1]); var intr = args[2] == "1"; var pwd = args.Length > 3 ? args[3] : null;
var dir = Directory.CreateTempSubdirectory("dstr").FullName; long acks = 0, rounds = 0, lost = 0, slow = 0; var odd = new ConcurrentDictionary<string, int>(); var rnd = new Random(1);
var total = Stopwatch.StartNew();
while (total.Elapsed.TotalSeconds < secs)
{
    rounds++; var name = Path.Combine(dir, "r" + rounds);
    Stream data = kind.StartsWith("mem") ? new MemoryStream() : new FileStream(name, FileMode.Create, FileAccess.ReadWrite);
    Stream log = !kind.EndsWith("log") ? null : kind.StartsWith("mem") ? new MemoryStream() : new FileStream(name + "l", FileMode.Create, FileAccess.ReadWrite);
    var acked = new ConcurrentBag<string>();
    for (var pass = 0; pass < 3; pass++)
    {
        var db = pwd == null ? new LiteDatabase(data, null, log) : new LiteDatabase(new LiteDB.Engine.LiteEngine(new LiteDB.Engine.EngineSettings { DataStream = data, LogStream = log, Password = pwd }));
        var stop = false;
        var ts = Enumerable.Range(0, 4).Select(n => { var t = new Thread(() => { var r = new Random(n); while (!stop) { var id = Guid.NewGuid().ToString("N"); try {
            switch (r.Next(6)) { case 0: foreach (var d in db.GetCollection("a").FindAll()) { } break; case 1: db.Checkpoint(); break;
              case 2: using (var h = db.BeginTransaction()) { h.GetCollection("b" + n).Insert(new BsonDocument { ["_id"] = id }); h.Commit(); } acked.Add(id); break;
              default: db.GetCollection("a").Insert(new BsonDocument { ["_id"] = id, ["p"] = new string('x', 200) }); acked.Add(id); break; } }
            catch (ThreadInterruptedException) when (intr) { }
            catch (LiteException e) when (e.ErrorCode == 137) { return; } catch (ObjectDisposedException) { return; }
            catch (Exception e) { for (Exception x = e; intr && x != null; x = x.InnerException) if (x is ThreadInterruptedException) { odd.AddOrUpdate("engine stopped by interrupt: " + e.GetType().Name + " " + string.Join(" < ", (x.StackTrace ?? "").Split('\n').Where(y => y.Contains("LiteDB.")).Take(3).Select(y => y.Trim().Split('(')[0])), 1, (_, v) => v + 1); return; } odd.AddOrUpdate(e.GetType().Name + " " + e.Message + " " + (e.StackTrace ?? "").Split('\n').FirstOrDefault(x => x.Contains("LiteDB")), 1, (_, v) => v + 1); return; } } }); t.Start(); return t; }).ToArray();
        var run = Stopwatch.StartNew(); var len = rnd.Next(5, 60); while (run.ElapsedMilliseconds < len) { Thread.Sleep(1); if (intr) ts[rnd.Next(4)].Interrupt(); }
        var fc = new ConcurrentQueue<string>(); var me = Thread.CurrentThread; EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> h0 = (_, e) => fc.Enqueue((Thread.CurrentThread == me ? "DISPOSER " : "worker ") + e.Exception.GetType().Name + " " + e.Exception.Message + "\n" + string.Join("\n", new StackTrace(1, false).ToString().Split('\n').Where(x => x.Contains("LiteDB")).Take(14)));
        if (!intr) AppDomain.CurrentDomain.FirstChanceException += h0;
        var sw = Stopwatch.StartNew(); try { db.Dispose(); } catch (Exception e) { odd.AddOrUpdate("Dispose " + e.GetType().Name + " " + e.Message, 1, (_, v) => v + 1); } if (sw.ElapsedMilliseconds > 3000) slow++;
        AppDomain.CurrentDomain.FirstChanceException -= h0; stop = true; foreach (var t in ts) while (!t.Join(20000)) { Console.WriteLine("HANG pid " + Environment.ProcessId); Thread.Sleep(5000); return 3; }
        using var c = pwd == null ? new LiteDatabase(data, null, log) : new LiteDatabase(new LiteDB.Engine.LiteEngine(new LiteDB.Engine.EngineSettings { DataStream = data, LogStream = log, Password = pwd }));
        var have = Enumerable.Range(0, 4).SelectMany(n => c.GetCollection("b" + n).FindAll()).Concat(c.GetCollection("a").FindAll()).Select(x => x["_id"].AsString).ToHashSet();
        var miss = acked.Count(x => !have.Contains(x)); if (miss != 0) { lost += miss; Console.WriteLine($"LOST {miss} of {acked.Count}, found {have.Count}, pass {pass}, data {data.Length}\n" + string.Join("\n", fc)); return 5; }
    }
    acks += acked.Count; data.Dispose(); log?.Dispose(); foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
}
Console.WriteLine($"{kind} intr {intr} pwd {pwd}: rounds {rounds} acked {acks} lost {lost} slow {slow}"); foreach (var o in odd) Console.WriteLine("  " + o.Value + "x " + o.Key); Directory.Delete(dir, true); return 0;
