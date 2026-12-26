#if NET8_0_OR_GREATER
using System;
using System.IO;
using System.Linq;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
    public class ReviewA6_Tests
    {
        private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);
        private readonly ITestOutputHelper _out;
        public ReviewA6_Tests(ITestOutputHelper o) => _out = o;
        private static BsonDocument Row(int id, int v) => new BsonDocument { ["_id"] = id, ["v"] = v, ["x"] = new string((char)('a' + v % 26), 20000) };
        private static object Field(object t, string n) => t.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(t);
        private static LiteEngine Open(string file) => new LiteEngine(new EngineSettings { Filename = file, BypassDirectHost = true });

        // A commit's device call is held; a checkpoint waits for it, is interrupted, and optionally a Dispose comes too.
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(false, true)]
        public void Wait(bool interrupt, bool dispose)
        {
            using var tmp = new TempFile();
            var file = tmp.Filename; var log = NativeFileSyncCollection.LogPath(file);
            var engine = Open(file);
            using var db = new LiteDatabase(engine, disposeOnClose: false);
            db.CheckpointSize = 0;
            var rows = db.GetCollection("rows");
            for (var i = 1; i <= 3; i++) rows.Insert(Row(i, 0));
            using var held = new ManualResetEventSlim(); using var go = new ManualResetEventSlim(); using var second = new ManualResetEventSlim();
            var n = 0;
            NativeFileSync.SimulateErrno = p =>
            {
                if (p != log) return 0;
                if (Interlocked.Increment(ref n) == 1) { held.Set(); while (!go.IsSet) Thread.SpinWait(1000); } else second.Set();
                return 0;
            };
            try
            {
                Exception ce = null, ke = null, de = null; var kept = false; var ckept = false;
                var commit = new Thread(() => { ce = Record.Exception(() => { rows.Insert(Row(4, 0)); }); try { Thread.Sleep(0); } catch (ThreadInterruptedException) { ckept = true; } });
                commit.Start(); Assert.True(held.Wait(Bound));
                var check = new Thread(() => { ke = Record.Exception(() => { engine.Checkpoint(); }); try { Thread.Sleep(0); } catch (ThreadInterruptedException) { kept = true; } });
                check.Start(); Assert.True(second.Wait(Bound)); Thread.Sleep(100);
                Assert.True(check.IsAlive);
                Thread disposer = null;
                if (dispose) { disposer = new Thread(() => de = Record.Exception(() => engine.Dispose())); disposer.Start(); Thread.Sleep(200); Assert.True(disposer.IsAlive); }
                if (interrupt) { check.Interrupt(); commit.Interrupt(); Thread.Sleep(100); check.Interrupt(); Thread.Sleep(50); Assert.True(check.IsAlive); }
                go.Set();
                Assert.True(commit.Join(Bound) && check.Join(Bound) && disposer?.Join(Bound) != false, "hang");
                _out.WriteLine($"commit {ce?.Message} kept {ckept}; checkpoint {ke?.Message} kept {kept}; dispose {de?.Message}; syncs {n}");
                Assert.Null(ke); Assert.Null(de);
                Assert.Equal(interrupt, kept);
                if (!interrupt) Assert.Null(ce);
            }
            finally { NativeFileSync.SimulateErrno = null; engine.Dispose(); }
            using var again = new LiteDatabase(Open(file));
            Assert.Equal(4, again.GetCollection("rows").Count());
        }

        // Many commits, checkpoints and a Dispose with random interrupts of every thread; nothing may hang, every ack stays.
        [Theory]
        [InlineData(0)][InlineData(1)][InlineData(2)]
        public void Interrupts(int mode)
        {
            var outcomes = new ConcurrentDictionary<string, int>();
            for (var run = 0; run < 60; run++)
            {
                using var tmp = new TempFile();
                var file = tmp.Filename; var random = new Random(run * 7 + mode);
                var acked = new ConcurrentDictionary<int, int>();
                Func<LiteDatabase> open = () => mode == 0 ? new LiteDatabase(new LiteEngine(new EngineSettings { Filename = file, BypassDirectHost = true, CheckpointOutcome = o => outcomes.AddOrUpdate(o, 1, (_, c) => c + 1) }))
                    : new LiteDatabase(new ConnectionString { Filename = file, Connection = mode == 1 ? ConnectionType.Direct : ConnectionType.Shared });
                var dbs = mode == 0 ? new[] { open() } : new[] { open(), open() };
                dbs[0].CheckpointSize = 10;
                var stop = false; var threads = new List<Thread>();
                for (var w = 0; w < 3; w++) { var id = w; var d = dbs[w % dbs.Length]; threads.Add(new Thread(() => {
                    var fails = 0;
                    for (var v = 1; v < 200 && !stop && fails < 50; v++) try { d.GetCollection("r").Upsert(new BsonDocument { ["_id"] = id, ["v"] = v, ["x"] = new string('a', 3000) }); acked[id] = v; }
                        catch (Exception ex) { fails++; outcomes.AddOrUpdate("commit " + ex.GetType().Name + " " + ex.Message.Replace(file, "F"), 1, (_, c) => c + 1); }
                })); }
                threads.Add(new Thread(() => { var fails = 0; for (var i = 0; i < 100 && !stop && fails < 30; i++) try { dbs[0].Checkpoint(); Thread.Sleep(1); }
                    catch (Exception ex) { fails++; outcomes.AddOrUpdate("checkpoint " + ex.GetType().Name + " " + ex.Message.Replace(file, "F"), 1, (_, c) => c + 1); } }));
                foreach (var t in threads) { t.IsBackground = true; t.Start(); }
                var end = Environment.TickCount64 + 20 + random.Next(150);
                while (Environment.TickCount64 < end) { threads[random.Next(threads.Count)].Interrupt(); Thread.Sleep(random.Next(3)); }
                var disposer = Task.Run(() => { foreach (var d in dbs) d.Dispose(); });
                for (var i = 0; i < 10; i++) { threads[random.Next(threads.Count)].Interrupt(); Thread.Yield(); }
                stop = true;
                Assert.True(disposer.Wait(20000), "Dispose hangs, run " + run);
                foreach (var t in threads) Assert.True(t.Join(20000), "thread hangs, run " + run);
                using var again = open();
                foreach (var a in acked) Assert.True(again.GetCollection("r").FindById(a.Key)["v"].AsInt32 >= a.Value, $"lost {a.Key}:{a.Value} run {run}");
            }
            foreach (var o in outcomes.OrderBy(x => x.Key)) _out.WriteLine($"{o.Value} x {o.Key}");
        }

        // Direct, two facades / one facade: Checkpoint() waits for a reader when Dispose comes. What does the caller see, is all data in the file?
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Checkpoint_waiting_when_dispose_comes(bool host)
        {
            using var tmp = new TempFile();
            var file = tmp.Filename;
            var db = host ? new LiteDatabase(new ConnectionString { Filename = file }) : new LiteDatabase(Open(file));
            db.CheckpointSize = 0; // the close does no checkpoint
            for (var i = 1; i <= 3; i++) db.GetCollection("rows").Insert(Row(i, 0));
            using var ready = new ManualResetEventSlim(); using var end = new ManualResetEventSlim();
            var reader = Task.Factory.StartNew(() => Record.Exception(() => { using var r = db.GetCollection("rows").FindAll().GetEnumerator(); r.MoveNext(); ready.Set(); end.Wait(Bound); }), TaskCreationOptions.LongRunning);
            Assert.True(ready.Wait(Bound));
            var check = Task.Factory.StartNew(() => Record.Exception(() => db.Checkpoint()), TaskCreationOptions.LongRunning);
            Thread.Sleep(100); var before = check.IsCompleted;
            var t = System.Diagnostics.Stopwatch.StartNew(); var de = Record.Exception(() => db.Dispose());
            _out.WriteLine($"checkpoint done before Dispose {before}; dispose {t.ElapsedMilliseconds} ms {de?.Message}");
            Assert.True(check.Wait(Bound)); end.Set(); reader.Wait(Bound);
            _out.WriteLine($"checkpoint: {check.Result?.GetType().Name} {check.Result?.Message}");
            using var again = new LiteDatabase(Open(file));
            Assert.Equal(3, again.GetCollection("rows").Count());
        }

        // A database in streams (log in memory): commits with automatic checkpoints beside a Dispose. Every saved commit must be in the stream.
        [Theory]
        [InlineData(1)][InlineData(5)][InlineData(1000)]
        public void Volatile_log(int checkpointSize)
        {
            var bad = 0; var outcomes = new ConcurrentDictionary<string, int>();
            for (var run = 0; run < 400; run++)
            {
                using var tmp = new TempFile();
                using var stream = new FileStream(tmp.Filename, FileMode.Create, FileAccess.ReadWrite);
                var engine = new LiteEngine(new EngineSettings { DataStream = stream, CheckpointOutcome = o => outcomes.AddOrUpdate(o, 1, (_, c) => c + 1) });
                var db = new LiteDatabase(engine);
                db.CheckpointSize = checkpointSize;
                var acked = new int[4]; var ts = new List<Thread>();
                for (var w = 0; w < 4; w++) { var id = w; var t = new Thread(() => { try { for (var v = 1; ; v++) { db.GetCollection("r" + id).Upsert(new BsonDocument { ["_id"] = id, ["v"] = v }); acked[id] = v; } } catch (Exception ex) { outcomes.AddOrUpdate("commit " + ex.Message, 1, (_, c) => c + 1); } }); t.Start(); ts.Add(t); }
                ts.Add(new Thread(() => { try { while (true) { db.Checkpoint(); Thread.Yield(); } } catch (Exception ex) { outcomes.AddOrUpdate("checkpoint " + ex.Message, 1, (_, c) => c + 1); } })); ts[4].Start();
                Thread.Sleep(run % 12); db.Dispose(); foreach (var t in ts) Assert.True(t.Join(10000));
                using var copy = new MemoryStream(); using (var f = new FileStream(tmp.Filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) f.CopyTo(copy);
                using var again = new LiteDatabase(copy);
                for (var i = 0; i < 4; i++) if (acked[i] > 0 && !(again.GetCollection("r" + i).FindById(i)?["v"].AsInt32 >= acked[i])) { bad++; _out.WriteLine($"run {run}: lost {i}:{acked[i]}"); }
            }
            foreach (var o in outcomes.OrderBy(x => x.Key)) _out.WriteLine($"{o.Value} x {o.Key}");
            Assert.Equal(0, bad);
        }

        // A Checkpoint() is past its admission when a Dispose comes. Which syncs and rewrites happen after Dispose began to close, and what is in the files?
        [Theory]
        [InlineData("before-commit-lock", 0)]
        [InlineData("before-commit-lock", 1000)]
        [InlineData("before-index-lock", 0)]
        public void Refusal(string at, int checkpointSize)
        {
            using var tmp = new TempFile();
            var file = tmp.Filename; var log = NativeFileSyncCollection.LogPath(file);
            var trace = new ConcurrentQueue<string>(); var armed = true; var checker = 0;
            using var inside = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
            var engine = new LiteEngine(new EngineSettings { Filename = file, BypassDirectHost = true, CheckpointOutcome = o => trace.Enqueue($"{(Environment.CurrentManagedThreadId == checker ? "call" : "close")}: {o}"),
                CheckpointStage = s => { if (armed && s == at) { armed = false; checker = Environment.CurrentManagedThreadId; inside.Set(); go.Wait(Bound); } } });
            var db = new LiteDatabase(engine, disposeOnClose: false);
            db.CheckpointSize = checkpointSize;
            for (var i = 1; i <= 3; i++) db.GetCollection("rows").Insert(Row(i, 0));
            var syncs = 0; NativeFileSync.SimulateErrno = p => { if (Environment.CurrentManagedThreadId == checker) Interlocked.Increment(ref syncs); return 0; };
            try
            {
                var check = Task.Factory.StartNew(() => Record.Exception(() => { engine.Checkpoint(); }), TaskCreationOptions.LongRunning);
                Assert.True(inside.Wait(Bound));
                var dispose = Task.Factory.StartNew(() => Record.Exception(() => engine.Dispose()), TaskCreationOptions.LongRunning);
                Thread.Sleep(checkpointSize == 0 ? 300 : 50); var returned = dispose.IsCompleted;
                go.Set();
                Assert.True(check.Wait(Bound) && dispose.Wait(Bound));
                _out.WriteLine($"dispose returned before the checkpoint went on: {returned}; {dispose.Result?.Message}; checkpoint: {check.Result?.GetType().Name} {check.Result?.Message} / {check.Result?.InnerException?.Message}; its syncs {syncs}\n{string.Join("\n", trace)}\nlog {(File.Exists(log) ? new FileInfo(log).Length : -1)}");
                Assert.Equal(0, syncs);
                Assert.Equal(LiteException.ENGINE_DISPOSED, Assert.IsType<LiteException>(check.Result).ErrorCode);
            }
            finally { NativeFileSync.SimulateErrno = null; go.Set(); }
            using var again = new LiteDatabase(Open(file));
            Assert.Equal(3, again.GetCollection("rows").Count());
        }

        // Shared: a Checkpoint of one thread is inside the core when another thread disposes the connection.
        [Theory]
        [InlineData("before-commit-lock", 300)]
        [InlineData("before-commit-lock", 12000)]
        public void Shared_checkpoint_beside_dispose(string at, int ms)
        {
            using var tmp = new TempFile();
            var log = new ConcurrentQueue<string>();
            var db = new LiteDatabase(new ConnectionString { Filename = tmp.Filename, Connection = ConnectionType.Shared });
            var shared = Field(db, "_context");
            var engine = (SharedEngine)Unwrap(db);
            var settings = (EngineSettings)Field(engine, "_settings");
            using var inside = new ManualResetEventSlim(); var armed = false;
            settings.CheckpointStage = s => { if (armed && s == at) { armed = false; inside.Set(); Thread.Sleep(ms); } };
            settings.CheckpointOutcome = o => log.Enqueue("outcome " + o);
            db.GetCollection("r").Insert(Row(1, 1));
            armed = true;
            Exception ke = null; var check = Task.Run(() => ke = Record.Exception(() => { db.Checkpoint(); }));
            Assert.True(inside.Wait(Bound));
            var t = System.Diagnostics.Stopwatch.StartNew(); var de = Record.Exception(() => db.Dispose()); log.Enqueue($"dispose {t.ElapsedMilliseconds} ms {de?.Message}");
            Assert.True(check.Wait(TimeSpan.FromSeconds(30)));
            _out.WriteLine($"checkpoint: {ke?.GetType().Name} {ke?.Message}\n" + string.Join("\n", log));
            var l = new FileInfo(NativeFileSyncCollection.LogPath(tmp.Filename)); _out.WriteLine($"log: {(l.Exists ? l.Length : -1)}");
            using var again = new LiteDatabase(new ConnectionString { Filename = tmp.Filename, Connection = ConnectionType.Shared });
            Assert.Equal(1, again.GetCollection("r").Count());
        }
        private static object Unwrap(LiteDatabase db)
        {
            object o = Field(db, "_context"); 
            for (var i = 0; i < 8; i++)
            {
                if (o is SharedEngine) return o;
                object next = null;
                for (var t = o.GetType(); t != null && next == null; t = t.BaseType)
                {
                    next = t.GetProperties(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(p => typeof(ILiteEngine).IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0).Select(p => { try { return p.GetValue(o); } catch { return null; } }).FirstOrDefault(x => x != null && !ReferenceEquals(x, o))
                        ?? t.GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(f => typeof(ILiteEngine).IsAssignableFrom(f.FieldType) || f.FieldType.Name.Contains("Engine")).Select(f => f.GetValue(o)).FirstOrDefault(x => x != null && !ReferenceEquals(x, o));
                }
                o = next ?? throw new Exception("no engine in " + o.GetType());
            }
            throw new Exception("not found");
        }
    }
}
#endif
