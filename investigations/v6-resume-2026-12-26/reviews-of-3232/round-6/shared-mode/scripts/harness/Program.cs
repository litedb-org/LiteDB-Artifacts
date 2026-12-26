using LiteDB;
// usage: harness <op> <db> [connection extras] [args...]
var op = args[0]; var db = args[1]; var extra = args.Length > 2 ? args[2] : "";
var cs = $"filename={db};connection=shared" + (extra == "" ? "" : ";" + extra);
try
{
    switch (op)
    {
        case "write": { using var d = new LiteDatabase(cs); d.GetCollection("c").Insert(new BsonDocument { ["x"] = 1 }); Console.WriteLine("ok count=" + d.GetCollection("c").Count()); break; }
        case "read": { using var d = new LiteDatabase(cs + ";readonly=true"); Console.WriteLine("ok count=" + d.GetCollection("c").Count()); break; }
        case "dwrite": { using var d = new LiteDatabase($"filename={db}" + (extra == "" ? "" : ";" + extra)); var n = args.Length > 3 ? int.Parse(args[3]) : 1; for (var i = 0; i < n; i++) d.GetCollection("c").Insert(new BsonDocument { ["x"] = 1 }); Console.WriteLine("ok count=" + d.GetCollection("c").Count()); break; }
        case "kill": { var d = new LiteDatabase(cs); var n = int.Parse(args[3]); for (var i = 0; i < n; i++) d.GetCollection("c").Insert(new BsonDocument { ["x"] = 1 }); Console.WriteLine("ok count=" + d.GetCollection("c").Count()); Console.Out.Flush(); System.Diagnostics.Process.GetCurrentProcess().Kill(); break; }
        case "dread": { using var d = new LiteDatabase($"filename={db};readonly=true"); Console.WriteLine("ok count=" + d.GetCollection("c").Count()); break; }
        case "timeout": { using var d = new LiteDatabase($"filename={db}"); d.Timeout = TimeSpan.FromSeconds(int.Parse(args[3])); Console.WriteLine("timeout " + d.Timeout); break; }
        case "holdboot": { // a process that hangs while it owns the bootstrap mutex (attach, close, truncate or maintenance)
            var h = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes((db + "-shm").ToLowerInvariant())));
            using var m = new Mutex(false, "Global\\" + h + ".Bootstrap.Mutex"); m.WaitOne(); Console.WriteLine("bootstrap held"); Thread.Sleep(int.Parse(args[3]) * 1000); m.ReleaseMutex(); break; }
        case "loop": { using var d = new LiteDatabase(cs); var c = d.GetCollection("c"); var w = System.Diagnostics.Stopwatch.StartNew(); var n = 0; while (w.Elapsed.TotalSeconds < int.Parse(args[3])) { c.Insert(new BsonDocument { ["x"] = 1 }); n++; Thread.Sleep(200); } Console.WriteLine("writer done " + n); break; }
        case "open": { var w = System.Diagnostics.Stopwatch.StartNew(); try { using var d = new LiteDatabase(cs); Console.WriteLine($"opened after {w.Elapsed.TotalSeconds:0.0} s"); } catch (Exception e) { Console.WriteLine($"refused after {w.Elapsed.TotalSeconds:0.0} s: {e.GetType().Name} {(e as LiteException)?.ErrorCode} {e.Message}"); } break; }
        case "stress": { // db extra seconds ackfile seed
            var w = System.Diagnostics.Stopwatch.StartNew(); var r = new Random(int.Parse(args[5])); int n = 0, opens = 0, fails = 0; var id = Environment.ProcessId;
            using var ack = new FileStream(args[4], FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            while (w.Elapsed.TotalSeconds < int.Parse(args[3])) {
                var direct = r.Next(12) == 0; var ro = !direct && r.Next(6) == 0;
                var mode = direct ? $"filename={db}" : $"filename={db};connection=shared;shared linger={(r.Next(2) == 0 ? 0 : r.Next(200))}" + (ro ? ";readonly=true" : "");
                var stage = "open"; var t = System.Diagnostics.Stopwatch.StartNew();
                try { using var d = new LiteDatabase(mode); opens++; var c = d.GetCollection("c"); var k = r.Next(1, 6);
                    for (var i = 0; i < k; i++) { stage = "op"; if (ro) { var cnt = c.Count(); } else { var key = id + "-" + n++; c.Insert(new BsonDocument { ["_id"] = key, ["p"] = new string('x', r.Next(3000)) }); var b = System.Text.Encoding.ASCII.GetBytes("A " + key + "\n"); ack.Write(b); ack.Flush(); if (r.Next(8) == 0) { var last = c.FindById(key); if (last == null) Console.WriteLine("LOST-OWN " + key); } if (r.Next(25) == 0) { stage = "checkpoint"; d.Checkpoint(); } if (r.Next(60) == 0) { stage = "rebuild"; d.Rebuild(); } } }
                    stage = "dispose"; }
                catch (Exception e) { fails++; Console.WriteLine($"[{(direct ? "direct" : ro ? "ro" : "shared")}/{stage}/{t.Elapsed.TotalSeconds:0.0}s] {e.GetType().Name} {(e as LiteException)?.ErrorCode}: {e.Message.Replace(db, "DB")}"); }
                if (r.Next(3) == 0) Thread.Sleep(r.Next(60));
            }
            Console.WriteLine($"done opens={opens} inserts={n} fails={fails}"); break; }
        case "verify": { using var d = new LiteDatabase($"filename={db}"); var have = new HashSet<string>(d.GetCollection("c").FindAll().Select(x => x["_id"].ToString().Trim((char)34))); int lost = 0, all = 0; foreach (var f in Directory.GetFiles(args[3], "ack*")) foreach (var l in File.ReadAllLines(f)) if (l.StartsWith("A ")) { all++; if (!have.Contains(l.Substring(2))) { lost++; if (lost < 10) Console.WriteLine("LOST " + l); } } Console.WriteLine($"verify acked={all} rows={have.Count} lost={lost}"); d.Rebuild(); Console.WriteLine("rebuild ok " + d.GetCollection("c").Count()); break; }
        case "rebuild": { using var d = new LiteDatabase($"filename={db}"); d.Rebuild(); Console.WriteLine("rebuilt"); break; }
        case "roloop": { using var d = new LiteDatabase(cs + ";readonly=true"); Console.WriteLine("count=" + d.GetCollection("c").Count()); string l; while ((l = Console.ReadLine()) != null) { try { Console.WriteLine(l + " count=" + d.GetCollection("c").Count()); } catch (Exception e) { Console.WriteLine(l + " " + e.GetType().Name + " " + e.Message); } } break; }
        case "srebuild": { using var d = new LiteDatabase(cs); var c = d.GetCollection("c"); c.Insert(new BsonDocument { ["x"] = 1 }); try { d.Rebuild(); Console.WriteLine("rebuilt"); } catch (Exception e) { Console.WriteLine("rebuild: " + e.GetType().Name + " " + e.Message); } c.Insert(new BsonDocument { ["x"] = 1 }); Console.WriteLine("after count=" + c.Count()); break; }
        case "threads": { // db extra seconds
            var w = System.Diagnostics.Stopwatch.StartNew(); var errs = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(); var acked = new System.Collections.Concurrent.ConcurrentBag<string>(); int opens = 0; long worst = 0; var pid = Environment.ProcessId;
            var ts = Enumerable.Range(0, 8).Select(i => new Thread(() => { var r = new Random(i); var n = 0; while (w.Elapsed.TotalSeconds < int.Parse(args[3])) {
                var kind = r.Next(10); var mode = kind == 0 ? $"filename={db}" : kind == 1 ? $"filename={db};readonly=true" : kind == 2 ? $"filename={db};connection=shared;shared one file=false" : $"filename={db};connection=shared;shared linger={(r.Next(2) == 0 ? 50 : 50)}" + (r.Next(4) == 0 ? ";readonly=true" : "");
                var ro = mode.Contains("readonly"); var t = System.Diagnostics.Stopwatch.StartNew(); var stage = "open";
                try { using (var d = new LiteDatabase(mode)) { Interlocked.Increment(ref opens); stage = "op"; var c = d.GetCollection("c"); for (var k = r.Next(1, 4); k > 0; k--) if (ro) c.Count(); else { var key = pid + "-" + i + "-" + n++; c.Insert(new BsonDocument { ["_id"] = key }); acked.Add(key); } if (!ro && r.Next(30) == 0) { stage = "rebuild"; d.Rebuild(); } stage = "dispose"; } }
                catch (Exception e) { errs.AddOrUpdate($"[{(kind < 2 ? "direct" + (ro ? "-ro" : "") : kind == 2 ? "legacy" : ro ? "ro" : "shared")}/{stage}] {e.GetType().Name} {(e as LiteException)?.ErrorCode}: {e.Message.Replace(db, "DB")}", 1, (_, v) => v + 1); }
                lock (errs) worst = Math.Max(worst, t.ElapsedMilliseconds); if (r.Next(3) == 0) Thread.Sleep(r.Next(80)); } }) { IsBackground = true }).ToArray();
            foreach (var t in ts) t.Start(); var stuck = 0; foreach (var t in ts) if (!t.Join(TimeSpan.FromSeconds(int.Parse(args[3]) + 40) - w.Elapsed > TimeSpan.Zero ? TimeSpan.FromSeconds(int.Parse(args[3]) + 40) - w.Elapsed : TimeSpan.Zero)) stuck++;
            foreach (var e in errs.OrderByDescending(x => x.Value)) Console.WriteLine(e.Value + " " + (e.Key.Length > 330 ? e.Key.Substring(0, 330) : e.Key));
            LiteDatabase.ReleaseAllIdle(); if (stuck == 0) using (var d = new LiteDatabase($"filename={db};connection=shared")) { var have = new HashSet<string>(d.GetCollection("c").FindAll().Select(x => x["_id"].AsString)); Console.WriteLine($"opens={opens} acked={acked.Count} lost={acked.Count(a => !have.Contains(a))} worst={worst} ms stuck={stuck}"); } else Console.WriteLine("STUCK " + stuck); break; }
        case "crashrebuild": { // killed between the two renames of the installation
            var t = typeof(LiteDatabase).Assembly.GetType("LiteDB.Engine.RebuildService"); var fl = t.GetField("SimulateInstallFailure", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            fl.SetValue(null, (Action<string>)(x => { if (x == "after-source-backup") { Console.WriteLine("killed at " + x); Console.Out.Flush(); System.Diagnostics.Process.GetCurrentProcess().Kill(); } }));
            using var d = new LiteDatabase(cs); d.GetCollection("c").Insert(new BsonDocument { ["x"] = 1 }); d.Rebuild(); break; }
        case "lingerreplace": { using (var d = new LiteDatabase(cs)) d.GetCollection("c").Insert(new BsonDocument { ["x"] = 1 }); LiteDatabase.ReleaseAllIdle(); File.Copy(db, db + ".bak"); using (var d = new LiteDatabase(cs)) d.GetCollection("c").Insert(new BsonDocument { ["x"] = 1 }); File.Move(db + ".bak", db, true); Console.WriteLine("disposed and replaced"); Thread.Sleep(5000); break; }
        case "retry": { var w = System.Diagnostics.Stopwatch.StartNew(); string last = null; while (w.Elapsed.TotalSeconds < 4) { string m; try { using var d = new LiteDatabase(cs); m = "opened, count " + d.GetCollection("c").Count(); } catch (Exception e) { m = e.GetType().Name + ": " + e.Message; } if (m != last) Console.WriteLine($"{w.Elapsed.TotalSeconds:0.00} s {m}"); last = m; if (m.StartsWith("opened")) break; Thread.Sleep(50); } break; }
        case "churn": { // db extra seconds
            var w = System.Diagnostics.Stopwatch.StartNew(); var errs = new Dictionary<string,int>(); int ok = 0; var ro = extra.Contains("readonly");
            while (w.Elapsed.TotalSeconds < int.Parse(args[3])) { try { using var d = new LiteDatabase(cs); var c = d.GetCollection("c"); if (ro) c.Count(); else { c.Insert(new BsonDocument { ["p"] = new string('x', 9000) }); if (ok % 7 == 0) d.Checkpoint(); } ok++; }
                catch (Exception e) { var m = e.GetType().Name + " " + e.Message.Replace(db, "DB"); m = m.Substring(0, Math.Min(m.Length, 260)); errs[m] = errs.GetValueOrDefault(m) + 1; } }
            Console.WriteLine("ok " + ok); foreach (var e in errs) Console.WriteLine(e.Value + " x " + e.Key); break; }
        case "race": { // db pattern with {0}, extra, count, t0 (unix ms), step
            var n = int.Parse(args[3]); var t0 = long.Parse(args[4]); var step = int.Parse(args[5]); var errs = new Dictionary<string,int>(); var ok = 0;
            using (var warm = new LiteDatabase(":memory:")) warm.GetCollection("c").Insert(new BsonDocument());
            for (var i = extra.Contains("readonly") ? 0 : -1; i < n; i++) { var f = string.Format(db, i.ToString()); if (i < 0) f = Path.Combine(Environment.GetEnvironmentVariable("HOME"), "warm.db"); 
                while (i >= 0 && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < t0 + i * step) Thread.SpinWait(50);
                try { using var d = new LiteDatabase($"filename={f};connection=shared;shared linger=0" + (extra == "" ? "" : ";" + extra)); if (extra.Contains("readonly")) d.GetCollection("c").Count(); else d.GetCollection("c").Insert(new BsonDocument()); ok++; }
                catch (Exception e) when (i >= 0) { var m = e.GetType().Name + " " + e.Message.Replace(f, "DB"); m = m.Substring(0, Math.Min(m.Length, 230)); Thread.Sleep(20); try { using var d = new LiteDatabase($"filename={f};connection=shared;shared linger=0;" + extra); d.GetCollection("c").Count(); m += " (retry ok)"; } catch { m += " (retry failed)"; } errs[m] = errs.GetValueOrDefault(m) + 1; } }
            Console.WriteLine("ok " + ok); foreach (var e in errs) Console.WriteLine(e.Value + " x " + e.Key); break; }
        case "when": { // db extra path [extra2]: warm up, wait until path exists, then open; reports the time
            var warmdb = Path.Combine(Environment.GetEnvironmentVariable("HOME"), "warm.db"); using (var d = new LiteDatabase($"filename={warmdb}" + (extra.Contains("direct") ? "" : ";connection=shared"))) d.GetCollection("c").Insert(new BsonDocument());
            var until = System.Diagnostics.Stopwatch.StartNew(); while (!File.Exists(args[3]) && !Directory.Exists(args[3])) { if (until.Elapsed.TotalSeconds > 20) { Console.WriteLine("never there"); return 1; } Thread.SpinWait(100); }
            var w = System.Diagnostics.Stopwatch.StartNew(); var c2 = extra.Contains("direct") ? $"filename={db};" + extra.Replace("direct", "").Trim(';') : cs;
            try { using var d = new LiteDatabase(c2); if (extra.Contains("readonly")) d.GetCollection("c").Count(); else d.GetCollection("c").Insert(new BsonDocument()); Console.WriteLine($"OK after {w.ElapsedMilliseconds} ms"); }
            catch (Exception e) { Console.WriteLine($"REFUSED after {w.ElapsedMilliseconds} ms: {e.GetType().Name} {e.Message}"); }
            break; }
        case "killread": { // leaves a reader lease behind: killed in the middle of a result
            var d = new LiteDatabase(cs); var c = d.GetCollection("c"); if (args[3] == "w") for (var i = 0; i < 300; i++) c.Insert(new BsonDocument { ["p"] = new string('x', 3000) });
            var e = c.FindAll().GetEnumerator(); e.MoveNext(); Console.WriteLine("reading"); Console.Out.Flush(); if (args.Length > 4) { Console.ReadLine(); e.Dispose(); d.Dispose(); Console.WriteLine("closed"); break; } System.Diagnostics.Process.GetCurrentProcess().Kill(); break; }
        case "opens": { // db pattern {0}, extra (direct|...), n, [create|same]: median/max time per open
            var warmdb = Path.Combine(Environment.GetEnvironmentVariable("HOME"), "warm.db"); for (var i = 0; i < 20; i++) using (var d = new LiteDatabase($"filename={warmdb}" + (extra.Contains("direct") ? "" : ";connection=shared;shared linger=0"))) d.GetCollection("c").Insert(new BsonDocument());
            var n = int.Parse(args[3]); var same = args.Length > 4 && args[4] == "same"; var ts = new List<double>(); string err = null;
            for (var i = 0; i < n; i++) { var f = string.Format(db, same ? 0 : i); var c2 = extra.Contains("direct") ? $"filename={f};" + extra.Replace("direct", "").Trim(';') : $"filename={f};connection=shared;shared linger=0;" + extra;
                var w = System.Diagnostics.Stopwatch.StartNew(); try { using var d = new LiteDatabase(c2); d.GetCollection("c").Insert(new BsonDocument()); } catch (Exception e) { err = e.GetType().Name + " " + e.Message; } ts.Add(w.Elapsed.TotalMilliseconds); }
            var first = ts[0]; ts.Sort(); Console.WriteLine($"first {first:0.0} median {ts[n / 2]:0.0} max {ts[n - 1]:0.0} ms {err}"); break; }
        case "cut": { // db extra stage n(th) [open]: killed at the stage of a rebuild, or of its recovery when the last argument is there
            var asm = typeof(LiteDatabase).Assembly; var nth = args.Length > 4 ? int.Parse(args[4]) : 1; var bf = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            Action<string> hook = x => { if (Environment.GetEnvironmentVariable("SHOW") != null) Console.WriteLine("stage " + x); if (x == args[3] && --nth == 0) { Console.Out.Flush(); System.Diagnostics.Process.GetCurrentProcess().Kill(); Thread.Sleep(10000); } };
            asm.GetType("LiteDB.Engine.RebuildService").GetField("SimulateInstallFailure", bf).SetValue(null, hook); asm.GetType("LiteDB.Engine.MappedRebuildRecovery").GetField("MappedRebuildStage", bf).SetValue(null, hook);
            using var d = new LiteDatabase(extra.Contains("direct") ? $"filename={db};" + extra.Replace("direct", "").Trim(';') : cs); d.GetCollection("c").Insert(new BsonDocument { ["x"] = 1 }); if (args.Length <= 5) d.Rebuild(); Console.WriteLine("NOT CUT " + args[3]); break; }
        case "ckpt": { using var d = new LiteDatabase(cs); d.GetCollection("c").Insert(new BsonDocument()); d.Checkpoint(); var log = Path.ChangeExtension(db, null) + "-log.db"; Console.WriteLine("log after checkpoint: " + (File.Exists(log) ? new FileInfo(log).Length : 0)); break; }
        case "interrupt": { // db extra go: open while a file of A is closed, interrupt after 150 ms, then open again on another thread
            var c2 = extra.Contains("direct") ? $"filename={db}" : cs; Exception err = null; long ms = 0; bool pending = false;
            var t = new Thread(() => { var w = System.Diagnostics.Stopwatch.StartNew(); try { using var d = new LiteDatabase(c2); } catch (Exception e) { err = e; } ms = w.ElapsedMilliseconds; try { Thread.Sleep(0); } catch (ThreadInterruptedException) { pending = true; } });
            while (!File.Exists(args[3])) Thread.Sleep(1); t.Start(); Thread.Sleep(150); t.Interrupt(); t.Join(); Console.WriteLine($"{ms} ms {err?.GetType().Name ?? "opened"} pending={pending}"); Console.Out.Flush();
            while (File.Exists(args[3])) Thread.Sleep(5);
            var t2 = new Thread(() => { var w = System.Diagnostics.Stopwatch.StartNew(); try { using var d = new LiteDatabase(c2 + ";timeout=5"); d.GetCollection("c").Insert(new BsonDocument()); Console.WriteLine($"again ok after {w.ElapsedMilliseconds} ms"); } catch (Exception e) { Console.WriteLine("again " + e.Message); } }); t2.Start(); t2.Join(); break; }
        case "hold": { using var d = new LiteDatabase(cs); d.GetCollection("c").Insert(new BsonDocument { ["x"] = 1 }); Console.WriteLine("ready"); Console.ReadLine(); break; }
    }
    return 0;
}
catch (Exception e) { Console.WriteLine("FAIL " + e.GetType().Name + ": " + e.Message); return 1; }
