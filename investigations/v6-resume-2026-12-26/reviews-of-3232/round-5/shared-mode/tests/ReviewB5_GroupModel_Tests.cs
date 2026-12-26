#if NET8_0_OR_GREATER
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteDB.Engine;
using LiteDB.Tests.Issues;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Internals
{
    [Collection(NativeFileSyncCollection.Name)]
    public class ReviewB5_GroupModel_Tests
    {
        private readonly ITestOutputHelper _out;
        public ReviewB5_GroupModel_Tests(ITestOutputHelper o) => _out = o;
        private const int Block = 4096;

        private static byte[] Read(string path)
        {
            if (!File.Exists(path)) return Array.Empty<byte>();
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var ms = new MemoryStream(); f.CopyTo(ms); return ms.ToArray();
        }

        // Linux page cache of one file: fsync writes what is dirty; a failed write makes it clean; one fsync reports it.
        internal sealed class Cache
        {
            internal readonly string Path; private readonly object _gate;
            internal byte[] Seen, Durable; internal readonly HashSet<long> Dirty = new HashSet<long>();
            internal bool Error;
            internal Cache(string path, object gate) { Path = path; _gate = gate; Seen = Read(path); Durable = (byte[])Seen.Clone(); }
            internal void Again(long start, int count) { lock (_gate) for (var b = start / Block; b <= (start + count - 1) / Block; b++) Dirty.Add(b); }
            internal void Look()
            {
                var now = Read(Path);
                for (long b = 0; b * Block < now.Length; b++)
                {
                    var at = (int)(b * Block); var n = Math.Min(Block, now.Length - at);
                    if (at + n > Seen.Length || !now.AsSpan(at, n).SequenceEqual(Seen.AsSpan(at, n))) Dirty.Add(b);
                }
                Seen = now;
            }
            internal void Writeback(bool fail)
            {
                lock (_gate)
                {
                    Look();
                    var d = new byte[Seen.Length];
                    Buffer.BlockCopy(Durable, 0, d, 0, Math.Min(d.Length, Durable.Length));
                    Durable = d;
                    if (fail) { if (Dirty.Count == 0) return; Error = true; }
                    else foreach (var b in Dirty.Where(b => b * Block < Seen.Length))
                        Buffer.BlockCopy(Seen, (int)(b * Block), Durable, (int)(b * Block), (int)Math.Min(Block, Seen.Length - b * Block));
                    Dirty.Clear();
                }
            }
            internal int Report() { lock (_gate) { var e = Error; Error = false; return e ? 5 : 0; } }
            internal byte[] Image(Random random)
            {
                Look();
                if (random == null) return (byte[])Durable.Clone();
                var image = new byte[Seen.Length];
                Buffer.BlockCopy(Durable, 0, image, 0, Math.Min(image.Length, Durable.Length));
                foreach (var b in Dirty.Where(b => b * Block < Seen.Length && random.Next(2) == 0))
                    Buffer.BlockCopy(Seen, (int)(b * Block), image, (int)(b * Block), (int)Math.Min(Block, Seen.Length - b * Block));
                return image;
            }
        }

        private static readonly ConcurrentDictionary<string, Func<int>> Hooks = new ConcurrentDictionary<string, Func<int>>();
        private static readonly ConcurrentDictionary<string, Action<long, int>> Rewrites = new ConcurrentDictionary<string, Action<long, int>>();

        private static BsonDocument Row(int id, int v, int n = 9000) => new BsonDocument { ["_id"] = id, ["v"] = v, ["x"] = new string((char)('a' + v % 26), n) };
        private static object Field(object o, string name) => o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);

        private static LiteDatabase Direct(string file, int syncs, out LiteEngine engine)
        {
            engine = new LiteEngine(new EngineSettings { Filename = file, BypassDirectHost = true, CheckpointSyncs = syncs, CheckpointSyncsExperimental = syncs != 4 });
            return new LiteDatabase(engine);
        }

        private static byte[][] Seeds()
        {
            using var source = new TempFile();
            using var db = Direct(source.Filename, 4, out var engine);
            db.CheckpointSize = 0;
            var rows = db.GetCollection("rows");
            for (var i = 1; i <= 6; i++) rows.Insert(Row(i, 0));
            using var ready = new ManualResetEventSlim(); using var end = new ManualResetEventSlim();
            var pin = Task.Factory.StartNew(() => { using var r = engine.Query("rows", new Query()); r.Read(); ready.Set(); end.Wait(); }, TaskCreationOptions.LongRunning);
            ready.Wait();
            for (var v = 1; v <= 3; v++) for (var i = 1; i <= 6; i++) rows.Update(Row(i, 0, 9000 + v));
            engine.Checkpoint();
            var result = new[] { Read(source.Filename), Read(NativeFileSyncCollection.LogPath(source.Filename)) };
            end.Set(); pin.Wait();
            return result;
        }

        private static Dictionary<int, int> OpenImage(byte[] data, byte[] log)
        {
            using var after = new TempFile();
            File.WriteAllBytes(after.Filename, data);
            if (log.Length > 0) File.WriteAllBytes(NativeFileSyncCollection.LogPath(after.Filename), log);
            using var db = Direct(after.Filename, 4, out _);
            return db.GetCollection("rows").FindAll().ToDictionary(x => x["_id"].AsInt32, x => x["v"].AsInt32);
        }

        private sealed class Outcome { public string Problem; public string Kind; public string Info; public int Acks, Syncs; public bool Injected; }

        private static Outcome RunOne(int seed, byte[][] seeds, int mode, int syncs, bool inject, bool dispose, bool slow)
        {
            var random = new Random(seed);
            var o = new Outcome();
            var trace = new ConcurrentQueue<string>(); var disposing = false; var disposed = false; var lateOnly = Environment.GetEnvironmentVariable("B5_LATE") == "1";
            using var tmp = new TempFile();
            var file = tmp.Filename; var logPath = NativeFileSyncCollection.LogPath(file);
            File.WriteAllBytes(file, seeds[0]); File.WriteAllBytes(logPath, seeds[1]);
            var gate = new object();
            var data = new Cache(file, gate); var log = new Cache(logPath, gate);
            int Rnd(int n) { lock (random) return random.Next(n); }
            void Pause() { switch (Rnd(slow ? 5 : 8)) { case 0: Thread.Sleep(Rnd(slow ? 25 : 6)); break; case 1: Thread.Yield(); break; } }
            var at = inject ? 1 + Rnd(14) : -1; var n = 0;
            Hooks[logPath] = () =>
            {
                var k = Interlocked.Increment(ref n);
                Pause();
                if (disposing) trace.Enqueue($"sync {k} thread {Environment.CurrentManagedThreadId} {string.Join(" < ", new System.Diagnostics.StackTrace().GetFrames().Select(f => f.GetMethod()?.Name).Where(x => x != null && !x.StartsWith("<")).Take(14))}");
                var bad = lateOnly ? disposed && o.Injected == false : k == at;
                log.Writeback(bad);
                if (bad) { o.Injected = true; trace.Enqueue($"writeback {k} fails on thread {Environment.CurrentManagedThreadId} disposing {disposing} {string.Join(" < ", new System.Diagnostics.StackTrace().GetFrames().Select(f => f.GetMethod()?.Name).Where(x => x != null && !x.StartsWith("<")).Take(14))}"); }
                Pause();
                var r = log.Report();
                if (r != 0) trace.Enqueue($"  EIO -> sync {k} thread {Environment.CurrentManagedThreadId}");
                Pause();
                return r;
            };
            Hooks[file] = () => { Pause(); data.Writeback(false); return 0; };
            Rewrites[file] = data.Again; Rewrites[logPath] = log.Again;

            var acked = new Dictionary<int, int>(); // lock gate
            var problems = new ConcurrentQueue<(string kind, string text)>();
            void PowerLoss(string when, Random r, Dictionary<int, int> expect = null)
            {
                byte[] d, l; Dictionary<int, int> want;
                lock (gate) { want = expect ?? new Dictionary<int, int>(acked); d = data.Image(r); l = log.Image(r); }
                try
                {
                    var found = OpenImage(d, l);
                    var lost = want.Where(w => !found.TryGetValue(w.Key, out var v) || v < w.Value).ToList();
                    if (lost.Count != 0) problems.Enqueue((when + ":lost", $"{when}: lost {string.Join(",", lost.Select(x => $"{x.Key}:{x.Value}>{(found.TryGetValue(x.Key, out var v) ? v : -1)}"))}"));
                }
                catch (Exception ex) { problems.Enqueue((when + ":open", $"{when}: {ex.GetType().Name} {ex.Message} {ex.InnerException?.Message}")); }
            }

            LiteEngine engine = null; var dbs = new List<LiteDatabase>();
            if (mode == 0)
            {
                dbs.Add(Direct(file, syncs, out engine));
                var state = (EngineState)Field(engine, "_state");
                state.AtCrashPoint = p => { if (p.StartsWith("wal-")) Pause(); };
                state.CheckpointStage = p => Pause(); state.CheckpointOutcome = p => { if (disposing) trace.Enqueue($"outcome {p} thread {Environment.CurrentManagedThreadId}"); };
            }
            else for (var i = 0; i < 2; i++) dbs.Add(new LiteDatabase(new ConnectionString { Filename = file, Connection = mode == 1 ? ConnectionType.Direct : ConnectionType.Shared }));
            try { dbs[0].CheckpointSize = 0; } catch { }
            var stop = false;
            var threads = new List<Thread>();
            void Go(Action a) { var t = new Thread(() => { try { a(); } catch (Exception ex) { trace.Enqueue("thread: " + ex.GetType().Name + " " + ex.Message); } }) { IsBackground = true }; threads.Add(t); t.Start(); }
            for (var w = 0; w < 3; w++)
            {
                var id = w + 1; var db = dbs[w % dbs.Count];
                Go(() =>
                {
                    var rows = db.GetCollection("rows"); var failures = 0;
                    for (var v = 1; v <= 9 && !stop; v++)
                    {
                        try
                        {
                            rows.Update(Row(id, v, Rnd(3) == 0 ? 100 : 9000));
                            var late = disposing;
                            lock (gate) acked[id] = v;
                            Interlocked.Increment(ref o.Acks);
                            if (o.Injected) trace.Enqueue($"  ack {id}:{v}{(late ? " after Dispose began" : "")}");
                            if (Rnd(6) == 0) PowerLoss(o.Injected ? "at ack after the failure" : "at ack", Rnd(2) == 0 ? new Random(seed + v) : null);
                        }
                        catch (Exception ex)
                        {
                            trace.Enqueue($"  commit {id}:{v} {ex.GetType().Name} {ex.Message}");
                            if (++failures > (mode == 0 ? 0 : 1)) return;
                        }
                        Pause();
                    }
                });
            }
            Go(() =>
            {
                for (var i = 0; i < 6 && !stop; i++)
                {
                    try { dbs[0].Checkpoint(); if (o.Injected) trace.Enqueue("  checkpoint ok"); }
                    catch (Exception ex) { trace.Enqueue($"  checkpoint {ex.GetType().Name} {ex.Message}"); return; }
                    Pause(); Thread.Sleep(Rnd(5));
                }
            });
            Go(() =>
            {
                for (var i = 0; i < 4 && !stop; i++)
                {
                    using var e = dbs[^1].GetCollection("rows").FindAll().GetEnumerator(); e.MoveNext(); Thread.Sleep(Rnd(30));
                }
            });
            if (dispose) Go(() => { Thread.Sleep(Rnd(slow ? 150 : 60)); disposing = true; trace.Enqueue("  dispose"); foreach (var db in dbs) try { db.Dispose(); } catch (Exception ex) { trace.Enqueue("dispose: " + ex.Message); } trace.Enqueue("  disposed"); disposed = true; });
            foreach (var t in threads) if (!t.Join(20000)) { o.Kind = "hang"; o.Problem = "hang\n" + string.Join("\n", trace); return o; }
            stop = true;
            PowerLoss("right after the failure", null);
            foreach (var db in dbs) try { db.Dispose(); } catch (Exception ex) { trace.Enqueue("dispose: " + ex.Message); }
            PowerLoss("after Dispose", null);
            at = -1; lateOnly = false;
            // reopen on the same cache
            try
            {
                using var again = Direct(file, 4, out _);
                again.CheckpointSize = 0;
                var rows = again.GetCollection("rows");
                var found = rows.FindAll().ToDictionary(x => x["_id"].AsInt32, x => x["v"].AsInt32);
                foreach (var a in acked) if (found[a.Key] < a.Value) problems.Enqueue(("reopen:lost", $"reopen lost {a.Key}:{a.Value}"));
                rows.Insert(Row(100, 1)); acked[100] = 1;
                PowerLoss("reopen+commit", null);
            }
            catch (Exception ex) { problems.Enqueue(("reopen:" + ex.GetType().Name, "reopen: " + ex.ToString())); }
            foreach (var p in new[] { file, logPath }) { Hooks.TryRemove(p, out _); Rewrites.TryRemove(p, out _); }
            o.Syncs = n;
            if (!problems.IsEmpty)
            {
                o.Kind = string.Join(" + ", problems.Select(x => x.kind).Distinct());
                o.Problem = string.Join("\n", problems.Select(x => x.text)) + "\n    " + string.Join("\n    ", trace);
            }
            return o;
        }

        private void Campaign(int mode, int syncs, bool inject, bool dispose, bool slow)
        {
            int.TryParse(Environment.GetEnvironmentVariable("B5_RUNS"), out var runs); if (runs == 0) runs = 100;
            int.TryParse(Environment.GetEnvironmentVariable("B5_SEED"), out var first);
            NativeFileSync.SimulateErrno = p => Hooks.TryGetValue(p, out var f) ? f() : 0;
            DiskService.WrittenAgain = (p, s, c) => { if (Rewrites.TryGetValue(p, out var f)) f(s, c); };
            try
            {
                var seeds = Seeds();
                var all = new ConcurrentBag<(int seed, Outcome o)>();
                Parallel.For(first, first + runs, new ParallelOptions { MaxDegreeOfParallelism = 6 }, s => { try { all.Add((s, RunOne(s, seeds, mode, syncs, inject, dispose, slow))); } catch (Exception ex) { all.Add((s, new Outcome { Kind = "harness " + ex.GetType().Name, Problem = ex.ToString() })); } });
                _out.WriteLine($"mode {mode} syncs {syncs} inject {inject} dispose {dispose} slow {slow}: runs {all.Count}, injected {all.Count(x => x.o.Injected)}, acks {all.Sum(x => x.o.Acks)}, syncs {all.Sum(x => x.o.Syncs)}, bad {all.Count(x => x.o.Problem != null)}");
                foreach (var g in all.Where(x => x.o.Problem != null).GroupBy(x => x.o.Kind)) _out.WriteLine($"## {g.Count()} x {g.Key}: seeds {string.Join(",", g.Select(x => x.seed).Take(8))}\n{g.First().o.Problem}");
                Assert.DoesNotContain(all, x => x.o.Problem != null);
            }
            finally { NativeFileSync.SimulateErrno = null; DiskService.WrittenAgain = null; }
        }

        [Fact] public void DisposeSlow() => Campaign(0, 4, true, true, true);
        [Fact] public void NoDisposeSlow() => Campaign(0, 4, true, false, true);

        [Theory]
        [InlineData(0, 4, false, false, false)]
        [InlineData(0, 4, true, false, false)]
        [InlineData(0, 4, true, true, false)]
        [InlineData(0, 4, true, false, true)]
        [InlineData(0, 4, true, true, true)]
        [InlineData(0, 2, true, false, false)]
        [InlineData(1, 4, true, true, false)]
        [InlineData(2, 4, false, true, false)]
        [InlineData(2, 4, true, false, false)]
        [InlineData(2, 4, true, true, false)]
        public void Model(int mode, int syncs, bool inject, bool dispose, bool slow) => Campaign(mode, syncs, inject, dispose, slow);
    }
}
#endif
