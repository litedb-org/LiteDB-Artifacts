using System;
using System.IO;
using System.Linq;
using System.Threading;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Engine
{
    [Collection("DirectProcessHost")]
    public class R8Self_Tests
    {
        static void Say(string s) => File.AppendAllText(Environment.GetEnvironmentVariable("R8_OUT") ?? Path.Combine(Path.GetTempPath(), "r8-b.out"), s + "\n");
        static BsonDocument Row(int id) => new BsonDocument { ["_id"] = id, ["p"] = new string('x', 500) };
        sealed class S : MemoryStream
        {
            internal Action<string> Hit;
            public override void Flush() { Hit?.Invoke("Flush"); base.Flush(); }
            public override void Write(byte[] b, int o, int c) { Hit?.Invoke("Write"); base.Write(b, o, c); }
            public override void SetLength(long v) { Hit?.Invoke("SetLength"); base.SetLength(v); }
            public override int Read(byte[] b, int o, int c) { Hit?.Invoke("Read"); return base.Read(b, o, c); }
        }
        static Thread Go(Action a) { var t = new Thread(() => a()) { IsBackground = true }; t.Start(); return t; }
        static string Dir() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "r8b-" + Guid.NewGuid().ToString("N"))).FullName;

        // A callback disposes, then lets another thread dispose too and waits for it.
        [Fact]
        public void SelfForced()
        {
            foreach (var where in new[] { "log", "open", "install" })
            foreach (var op in new[] { "rebuild", "checkpoint" })
            {
                if (op == "checkpoint" && where != "log") continue;
                var log = new S(); bool? joined = null; var once = 0; LiteEngine e = null;
                Action cb = () => { if (once++ != 0) return; e.Dispose(); var o = Go(() => e.Dispose()); joined = o.Join(5000); };
                Action open = null;
                e = new LiteEngine(new EngineSettings { Filename = Path.Combine(Dir(), "data.db"), LogStream = where == "log" ? log : null, OpenValidated = () => open?.Invoke() });
                e.Insert("rows", new[] { Row(1) }, BsonAutoId.Int32);
                if (where == "log") log.Hit = _ => cb(); else if (where == "open") open = cb; else RebuildService.SimulateInstallFailure = p => { if (p == "after-temp-install") cb(); };
                Exception err = null;
                var m = Go(() => err = Record.Exception(() => { if (op == "rebuild") e.Rebuild(); else e.Checkpoint(); }));
                m.Join(10000);
                RebuildService.SimulateInstallFailure = null;
                Say($"nested dispose + joined dispose, {op} in {where}: joined={joined} err={err?.GetType().Name}");
            }
            foreach (var kind in new[] { "handle", "ordinary" })
            {
                var e = new LiteEngine(new EngineSettings { Filename = Path.Combine(Dir(), "data.db") });
                e.Pragma("TIMEOUT", 5);
                var db = new LiteDatabase(e, disposeOnClose: false);
                db.GetCollection("rows").Insert(Row(1));
                Thread hold = null; using var held = new ManualResetEventSlim(); using var end = new ManualResetEventSlim();
                ILiteTransaction a = null;
                if (kind == "handle") { a = db.BeginTransaction(); a.GetCollection("rows").Insert(Row(2)); }
                else { hold = Go(() => { e.BeginTrans(); e.Insert("rows", new[] { Row(2) }, BsonAutoId.Int32); held.Set(); end.Wait(); }); held.Wait(); }
                var b = db.BeginTransaction(); Exception berr = null;
                var w = Go(() => berr = Record.Exception(() => b.GetCollection("rows").Insert(Row(3))));
                Thread.Sleep(300);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                e.Dispose();
                Say($"dispose while a handle call waits for the lock of an idle {kind} transaction: {sw.ElapsedMilliseconds} ms, TIMEOUT 5000");
                end.Set(); w.Join(); Say("   waiting call: " + berr?.Message);
            }
            foreach (var mode in new[] { "none", "rebuild", "failing", "unopenable", "checkpoint" })
            {
                var dir = Dir(); var file = Path.Combine(dir, "data.db");
                Go(() => Abandon(file, mode)).Join();
                var free = false; var sw = System.Diagnostics.Stopwatch.StartNew();
                while (!free && sw.ElapsedMilliseconds < 8000)
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); Thread.Sleep(30);
                    free = !Directory.GetFiles("/proc/self/fd").Any(f => { try { return new FileInfo(f).LinkTarget?.StartsWith(file) == true; } catch { return false; } });
                }
                if (mode == "unopenable") File.Delete(Path.Combine(dir, "data-rebuild.db"));
                using var cold = new LiteDatabase(file);
                Say($"abandoned after {mode}: free={free} {sw.ElapsedMilliseconds} ms rows={cold.GetCollection("rows").Count()}");
            }
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Abandon(string file, string mode)
        {
            var e = new LiteEngine(new EngineSettings { Filename = file, ReadTransform = null });
            e.Insert("rows", new[] { Row(1) }, BsonAutoId.Int32);
            RebuildService.SimulateInstallFailure = p => { if ((mode == "failing" || mode == "unopenable") && p == "after-temp-install" || mode == "unopenable" && p == "before-recovery-marker-delete") throw new IOException("injected"); };
            Record.Exception(() => { if (mode == "checkpoint") e.Checkpoint(); else if (mode != "none") e.Rebuild(); });
            RebuildService.SimulateInstallFailure = null;
            Record.Exception(() => e.Insert("rows", new[] { Row(2) }, BsonAutoId.Int32));
        }

        // One thread, one engine: a Dispose inside the n-th stream call of an operation.
        [Fact]
        public void Self()
        {
            foreach (var storage in new[] { "streams", "file+log" })
            foreach (var op in new[] { "checkpoint", "insert+autocheckpoint" })
            foreach (var on in storage == "streams" ? new[] { "log", "data" } : new[] { "log" })
            {
                string res = ""; int hangs = 0;
                for (var n = 0; n < 60 && hangs < 3; n++)
                {
                    var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "r8b-" + Guid.NewGuid().ToString("N"))).FullName;
                    S log = new S(), data = storage == "streams" ? new S() : null;
                    var e = new LiteEngine(new EngineSettings { Filename = data == null ? Path.Combine(dir, "data.db") : null, DataStream = data, LogStream = log });
                    if (op == "insert+autocheckpoint") e.Pragma("CHECKPOINT", 1); 
                    e.Insert("rows", Enumerable.Range(1, 5).Select(Row), BsonAutoId.Int32);
                    var c = 0; string kind = null; Exception err = null;
                    (on == "log" ? log : data).Hit = k => { if (c++ == n) { kind = k; e.Dispose(); } };
                    var t = new Thread(() => err = Record.Exception(() =>
                    {
                        switch (op)
                        {
                            case "checkpoint": e.Checkpoint(); break;
                            case "rebuild": e.Rebuild(); break;
                            case "query": using (var q = e.Query("rows", new Query())) while (q.Read()) { } break;
                            default: e.Insert("rows", new[] { Row(99) }, BsonAutoId.Int32); break;
                        }
                    })) { IsBackground = true };
                    t.Start();
                    var ended = t.Join(4000);
                    if (kind == null) { res += " end@" + n; break; }
                    if (!ended) { hangs++; res += $" HANG#{n}:{kind}"; } else res += " " + (err == null ? "ok" : err is LiteException l ? l.ErrorCode.ToString() : err.GetType().Name);
                }
                Say($"{storage} {op} dispose in {on}:{res}");
            }
        }
    }
}
