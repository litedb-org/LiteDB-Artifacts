using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteDB.Client.Direct;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Issues
{
    [Collection("DirectProcessHost")]
    public class ZLead_Tests : IDisposable
    {
        private readonly ITestOutputHelper _o;
        private readonly TempFile _file = new TempFile();
        public ZLead_Tests(ITestOutputHelper o) { _o = o; PageBuffer.FinalizedInUse = _ => { }; }
        public void Dispose() { try { _file.Dispose(); } catch { } }

        private LiteEngine Open(int timeout = 3) => new LiteEngine(new EngineSettings { Filename = _file.Filename });
        private static void Insert(LiteEngine e, int id) => e.Insert("rows", new[] { new BsonDocument { ["_id"] = id } }, BsonAutoId.Int32);
        private static int Count(LiteEngine e) { using var r = e.Query("rows", new Query()); var n = 0; while (r.Read()) n++; return n; }
        private static object F(object t, string n)
        {
            for (var c = t.GetType(); c != null; c = c.BaseType)
            {
                var f = c.GetField(n, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null) return f.GetValue(t);
            }
            throw new Exception(n);
        }
        private static void Hold(object gate, int ms = 200)
        {
            using var held = new ManualResetEventSlim();
            new Thread(() => { lock (gate) { held.Set(); Thread.Sleep(ms); } }) { IsBackground = true }.Start();
            held.Wait();
        }
        private static void HoldRw(ReaderWriterLockSlim gate, int ms = 200)
        {
            using var held = new ManualResetEventSlim();
            new Thread(() => { gate.EnterWriteLock(); held.Set(); Thread.Sleep(ms); gate.ExitWriteLock(); }) { IsBackground = true }.Start();
            held.Wait();
        }
        private (bool done, Exception error, long ms) On(Action a, int ms = 8000)
        {
            Exception error = null; var c = Stopwatch.StartNew();
            var t = new Thread(() => { try { a(); } catch (Exception e) { error = e; } }) { IsBackground = true };
            t.Start(); var done = t.Join(ms); return (done, error, c.ElapsedMilliseconds);
        }
        private void Say(string what, (bool done, Exception error, long ms) r) =>
            _o.WriteLine($"ZLEAD {what}: {(r.done ? "returned" : "STILL WAITING")} after {r.ms} ms, {r.error?.GetType().Name ?? "ok"} {r.error?.Message}");

        // a reader that is disposed by an interrupted thread
        [Theory, InlineData("gate"), InlineData("index")]
        public void Reader_exit(string which)
        {
            using var a = Open(); Insert(a, 1);
            a.Pragma(Pragmas.TIMEOUT, 2);
            var locker = F(a, "_locker"); var wal = F(a, "_walIndex");
            Say("reader", On(() =>
            {
                var r = a.Query("rows", new Query()); r.Read();
                if (which == "gate") Hold(F(F(locker, "_transaction"), "_sync")); else HoldRw((ReaderWriterLockSlim)F(wal, "_indexLock"));
                Thread.CurrentThread.Interrupt();
                r.Dispose();
            }));
            _o.WriteLine($"ZLEAD {which}: leases={((LockService)locker).TransactionsCount} snapshots={((WalIndexService)wal).SnapshotCount} transactions={a.GetMonitor().Transactions.Count}");
            Say("insert", On(() => Insert(a, 2)));
            Say("checkpoint", On(() => a.Checkpoint()));
            _o.WriteLine($"ZLEAD log length after checkpoint {new FileInfo(FileHelper.GetLogFile(_file.Filename)).Length}");
            Say("rebuild", On(() => a.Rebuild(new RebuildOptions())));
        }

        // a write whose cleanup is interrupted: the collection
        [Theory, InlineData("gate"), InlineData("index"), InlineData("collection")]
        public void Rollback_exit(string which)
        {
            using var a = Open(); Insert(a, 1);
            a.Pragma(Pragmas.TIMEOUT, 2);
            var locker = F(a, "_locker"); var wal = F(a, "_walIndex");
            Say("rollback", On(() =>
            {
                a.BeginTrans(); Insert(a, 2);
                if (which == "gate") Hold(F(F(locker, "_transaction"), "_sync"));
                else if (which == "index") HoldRw((ReaderWriterLockSlim)F(wal, "_indexLock"));
                else Hold(F(((IDictionary)F(locker, "_collections"))["rows"], "_lock"));
                Thread.CurrentThread.Interrupt();
                a.Rollback();
            }));
            Say("insert on another thread", On(() => Insert(a, 3)));
        }

        [Fact]
        public void Exclusive_exit()
        {
            using var a = Open(); Insert(a, 1);
            a.Pragma(Pragmas.TIMEOUT, 2);
            var locker = F(a, "_locker"); var state = (EngineState)F(a, "_state");
            state.CheckpointStage = s => { if (s == "after-reclaim") { state.CheckpointStage = null; Hold(F(F(locker, "_transaction"), "_sync")); Thread.CurrentThread.Interrupt(); } };
            Say("checkpoint", On(() => a.Checkpoint()));
            Say("insert", On(() => Insert(a, 3)));
            Say("read", On(() => Count(a)));
        }

        [Fact]
        public void Handle_exit()
        {
            var db = new LiteDatabase(_file.Filename);
            db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 });
            var engine = (LiteEngine)F(db, "_engine");
            var registry = F(engine.GetMonitor(), "_handleOperations");
            Say("handle call", On(() =>
            {
                var t = db.BeginTransaction();
                t.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 2 });
                IEnumerable<BsonDocument> Docs() { yield return new BsonDocument { ["_id"] = 3 }; Hold(F(registry, "_calls"), 1000); Thread.CurrentThread.Interrupt(); }
                t.GetCollection("rows").Insert(Docs());
            }));
            _o.WriteLine($"ZLEAD running calls {((ICollection<HandleCallLifetime>)F(registry, "_calls")).Count}");
            Say("Dispose", On(() => db.Dispose(), 40000));
            Say("reopen", On(() => { using var d = new LiteDatabase(_file.Filename); d.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 9 }); }, 10000));
        }

        [Fact]
        public void Attach_exit()
        {
            using (var seed = Open()) Insert(seed, 1);
            var gate = typeof(DirectProcessHost).GetField("Gate", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            Thread opener = null;
            DirectProcessHost.BeforeHostConstruction = f =>
            {
                if (f != _file.Filename) return;
                DirectProcessHost.BeforeHostConstruction = null; opener = Thread.CurrentThread;
                // another open holds the registry gate for its file work; this open fails, and its thread is interrupted as it waits
                Hold(gate, 1500);
                new Thread(() => { Thread.Sleep(500); opener.Interrupt(); }) { IsBackground = true }.Start();
                throw new IOException("injected");
            };
            Say("open", On(() => Open().Dispose()));
            Say("next open", On(() => Open().Dispose(), 10000));
        }

        [Fact]
        public void Attach_publish()
        {
            using (var seed = Open()) Insert(seed, 1);
            var gate = typeof(DirectProcessHost).GetField("Gate", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            DirectProcessHost.BeforeHostConstruction = f =>
            {
                if (f != _file.Filename) return;
                DirectProcessHost.BeforeHostConstruction = null; var opener = Thread.CurrentThread;
                Hold(gate, 1500);
                new Thread(() => { Thread.Sleep(700); opener.Interrupt(); }) { IsBackground = true }.Start();
            };
            Say("open", On(() => Open().Dispose()));
            Say("handles", On(() => _o.WriteLine("ZLEAD open handles of the file: " + Directory.GetFiles("/proc/self/fd").Count(x => { try { return (File.ResolveLinkTarget(x, false)?.FullName ?? "").Contains(Path.GetFileNameWithoutExtension(_file.Filename)); } catch { return false; } }))));
            Say("next open", On(() => { using var e = Open(); Insert(e, 5); }, 10000));
        }

        // no lock held artificially: readers and writers on several threads, one of them is interrupted
        [Theory, InlineData(1), InlineData(2)]
        public void Natural(int facades)
        {
            var dbs = Enumerable.Range(0, facades).Select(_ => Open()).ToArray();
            Insert(dbs[0], 1); dbs[0].Pragma(Pragmas.TIMEOUT, 5);
            var locker = (LockService)F(dbs[0], "_locker"); var wal = (WalIndexService)F(dbs[0], "_walIndex");
            var stop = false; var id = 10; var interrupts = 0; var errors = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
            void Loop(int i, bool write)
            {
                while (!Volatile.Read(ref stop))
                {
                    try { if (write) Insert(dbs[i % facades], Interlocked.Increment(ref id)); else { using var r = dbs[i % facades].Query("rows", new Query { Limit = 3 }); while (r.Read()) { } } }
                    catch (Exception e) { if (Volatile.Read(ref stop)) _o.WriteLine($"ZLEAD STUCK {(write ? "writer" : "reader")} was in: " + string.Join(" < ", e.StackTrace.Split((char)10).Select(l => l.Trim()).Select(l => l.StartsWith("at ") ? l.Substring(3).Split((char)40)[0].Replace("LiteDB.Engine.", "") : l).Take(14))); errors.AddOrUpdate((write ? "W " : "R ") + e.GetType().Name + " " + e.Message.Split('\n')[0], 1, (_, n) => n + 1); }
                }
            }
            var readers = Enumerable.Range(0, 6).Select(i => new Thread(() => Loop(i, false)) { IsBackground = true }).ToArray();
            var writer = new Thread(() => Loop(0, true)) { IsBackground = true };
            foreach (var t in readers) t.Start(); writer.Start();
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 10000) { readers[interrupts++ % 3].Interrupt(); Thread.Sleep(1); }
            stop = true;
            foreach (var t in readers) t.Join(1500); writer.Join(1500);
            _o.WriteLine($"ZLEAD natural facades={facades} interrupts={interrupts} writes={id - 10}: idle leases={locker.TransactionsCount} snapshots={wal.SnapshotCount} transactions={dbs[0].GetMonitor().Transactions.Count} log={new FileInfo(FileHelper.GetLogFile(_file.Filename)).Length}");
            foreach (var t in readers.Append(writer).Where(t => t.IsAlive)) { t.Interrupt(); t.Join(500); }
            var index = (ReaderWriterLockSlim)F(wal, "_indexLock"); var tg = F(locker, "_transaction");
            _o.WriteLine($"ZLEAD threads inside={readers.Count(t => t.IsAlive)}+{(writer.IsAlive ? 1 : 0)} index: readers={index.CurrentReadCount} waitR={index.WaitingReadCount} waitW={index.WaitingWriteCount} owners={F(index, "_owners"):x} writeLockOwner={F(index, "_writeLockOwnerId")} alive ids={string.Join(",", readers.Append(writer).Where(t => t.IsAlive).Select(t => t.ManagedThreadId))} gate writer={(F(tg, "_writer") as Thread)?.ManagedThreadId} waitingWriters={F(tg, "_waitingWriters")}");
            foreach (var e in errors) _o.WriteLine($"ZLEAD   {e.Value} x {e.Key}");
            foreach (var d in dbs) Say("dispose", On(d.Dispose, 20000));
        }

        // a commit that is interrupted while it waits for another writer
        [Fact]
        public void Interrupted_commit()
        {
            using var a = Open(); Insert(a, 1);
            using var b = Open();
            var disk = F(a, "_disk"); var writer = ((Lazy<Stream>)F(disk, "_writer")).Value;
            Say("insert", On(() => { Hold(writer, 300); Thread.CurrentThread.Interrupt(); Insert(a, 2); }));
            Say("other facade", On(() => _o.WriteLine("count " + Count(b))));
        }

#if NET8_0_OR_GREATER
        [Theory, InlineData(true), InlineData(false)]
        public void Shared_waiter(bool closeAll)
        {
            var cs = $"Filename={_file.Filename};Connection=Shared";
            using (var seed = new LiteDatabase(cs)) seed.GetCollection("c").Insert(new BsonDocument { ["x"] = 0 });
            var a = new LiteDatabase(cs); var b = new LiteDatabase(cs);
            a.BeginTrans(); a.GetCollection("c").Insert(new BsonDocument { ["x"] = 1 });
            var t = new Thread(() => { try { foreach (var _ in b.Execute("select $ from $indexes").ToEnumerable()) { } } catch (Exception e) { _o.WriteLine("ZLEAD waiter " + e.GetType().Name); } }) { IsBackground = true };
            t.Start(); Thread.Sleep(700); t.Interrupt(); t.Join(5000);
            a.Commit();
            if (closeAll) { Say("dispose a", On(a.Dispose, 30000)); Say("dispose b", On(b.Dispose, 30000)); }
            Say("next connection", On(() => { using var d = new LiteDatabase(cs); d.GetCollection("c").Insert(new BsonDocument { ["x"] = 3 }); }, 70000));
        }
#endif
    
        // A reader is interrupted exactly when it publishes a page it has read (or cleans up after a failed read).
        // Threads that nobody interrupted then wait for that page. TIMEOUT is 2 s.
        [Theory, InlineData(true, false), InlineData(false, false), InlineData(true, true)]
        public void Page_load(bool interrupt, bool failedRead)
        {
            using (var seed = Open()) Insert(seed, 1);
            using var a = Open();
            a.Pragma(Pragmas.TIMEOUT, 2);
            var cache = ((DiskService)F(a, "_disk")).Cache;
            var armed = true;
            ((EngineState)F(a, "_state")).BeforePageRead = null;
            Say("loader", On(() => cache.GetReadablePage(8192L * 1, FileOrigin.Data, (pos, buf) =>
            {
                if (!armed) return; armed = false;
                Hold(F(cache, "_sync"));
                if (interrupt) Thread.CurrentThread.Interrupt();
                if (failedRead) throw new IOException("injected read error");
            })));
            _o.WriteLine($"ZLEAD interrupt={interrupt} failedRead={failedRead}: loading={cache.LoadingPages}");
            Say("same page, another thread", On(() => cache.GetReadablePage(8192L * 1, FileOrigin.Data, (pos, buf) => { }), 10000));
            Say("Dispose", On(() => a.Dispose(), 15000));
        }

        // The same with public calls only: the lock is held by the test, everything else is ordinary.
        [Theory, InlineData(true), InlineData(false)]
        public void Page_load_public(bool interrupt)
        {
            using (var seed = Open()) Insert(seed, 1);
            using var a = Open();
            a.Pragma(Pragmas.TIMEOUT, 2);
            var cache = ((DiskService)F(a, "_disk")).Cache;
            var state = (EngineState)F(a, "_state");
            var armed = 1;
            state.SimulateDiskReadFail = null;
            var pool = F(F(a, "_disk"), "_dataPool");
            var idle = (System.Collections.Concurrent.ConcurrentBag<Stream>)F(pool, "_pool");
            _o.WriteLine($"ZLEAD idle streams {idle.Count}, readable pages {cache.ReadablePages}");
            state.BeforePageRead = (pos, origin) =>
            {
                if (pos == 0 || Interlocked.Exchange(ref armed, 0) == 0) return;
                var me = Thread.CurrentThread;
                // Taken while the page is read, for 300 ms.
                Hold(F(cache, "_sync"), 1);
                new Thread(() => { SpinWait.SpinUntil(() => cache.LoadingPages > 0, 2000); lock (F(cache, "_sync")) { if (interrupt) me.Interrupt(); Thread.Sleep(300); } }) { IsBackground = true }.Start();
            };
            Say("query", On(() => Count(a)));
            _o.WriteLine($"ZLEAD public interrupt={interrupt}: armed={armed} loading={cache.LoadingPages}");
            Say("other thread, query", On(() => Count(a), 10000));
            Say("other thread, insert", On(() => Insert(a, 2), 10000));
        }

        // A write is interrupted at PublicationLock, before its snapshot is pinned.
        [Theory, InlineData(true), InlineData(false)]
        public void Pin_never_taken(bool interrupt)
        {
            using (var seed = Open()) Insert(seed, 1);
            using var a = Open();
            a.Pragma(Pragmas.TIMEOUT, 2);
            var header = (HeaderPage)F(a, "_header");
            using var r = a.Query("other", new Query());
            Say("insert", On(() => { Hold(header.PublicationLock); if (interrupt) Thread.CurrentThread.Interrupt(); Insert(a, 2); }));
            _o.WriteLine($"ZLEAD pin interrupt={interrupt}: snapshots={((WalIndexService)F(a, "_walIndex")).SnapshotCount} leases={((LockService)F(a, "_locker")).TransactionsCount} transactions={a.GetMonitor().Transactions.Count}");
            Say("other thread, insert", On(() => Insert(a, 3)));
        }
    
        // Attach_exit with a second open of the same file that already waits for the first one.
        [Theory, InlineData(true), InlineData(false)]
        public void Attach_exit_second_open_waits(bool interrupt)
        {
            using (var seed = Open()) Insert(seed, 1);
            var gate = typeof(DirectProcessHost).GetField("Gate", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            Thread second = null; (bool done, Exception error, long ms) result = default;
            using var waits = new ManualResetEventSlim();
            DirectProcessHost.BeforeHostWait = f => waits.Set();
            DirectProcessHost.BeforeHostConstruction = f =>
            {
                if (f != _file.Filename) return;
                DirectProcessHost.BeforeHostConstruction = null; var opener = Thread.CurrentThread;
                second = new Thread(() => result = On(() => Open().Dispose(), 10000)) { IsBackground = true }; second.Start();
                waits.Wait(5000); Thread.Sleep(200);
                Hold(gate, 1500);
                if (interrupt) new Thread(() => { Thread.Sleep(500); opener.Interrupt(); }) { IsBackground = true }.Start();
                throw new IOException("injected");
            };
            Say("first open", On(() => Open().Dispose()));
            second.Join();
            _o.WriteLine($"ZLEAD interrupt={interrupt} second had waited={waits.IsSet}");
            Say("second open", result);
            DirectProcessHost.BeforeHostWait = null;
            Say("third open", On(() => Open().Dispose(), 10000));
        }
    }
}
