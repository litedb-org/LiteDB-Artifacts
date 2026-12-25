#if DEBUG || TESTING
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using LiteDB.Engine;
using LiteDB.Utils;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Issues
{
    [Collection("DirectProcessHost")]
    public class ReviewB_Tests : IDisposable
    {
        private static readonly TimeSpan Bound = TimeSpan.FromSeconds(20);
        private readonly TempFile _file = new TempFile();
        private readonly ITestOutputHelper _out;
        public ReviewB_Tests(ITestOutputHelper o) { _out = o; PageBuffer.FinalizedInUse = _ => { }; }
        public void Dispose() => _file.Dispose();
        private string Log => FileHelper.GetLogFile(_file.Filename);
        private static long Len(string f) => File.Exists(f) ? new FileInfo(f).Length : 0;

        // control=true: same steps without the interrupt
        [Theory, InlineData(true), InlineData(false)]
        public void Pin(bool control)
        {
            using var engine = Open();
            for (var i = 1; i <= 300; i++) Insert(engine, i);
            var index = (ReaderWriterLockSlim)Field(engine.GetWalIndex(), "_indexLock");
            OnThread(() =>
            {
                var reader = engine.Query("rows", new Query());
                reader.Read();
                HoldRw(index);
                if (!control) Thread.CurrentThread.Interrupt();
                _out.WriteLine("dispose: " + Record.Exception(reader.Dispose)?.GetType().Name);
                Record.Exception(() => Thread.Sleep(1));
            });
            _out.WriteLine($"pins={engine.GetWalIndex().SnapshotCount} checkpoint={Record.Exception(() => engine.Checkpoint())?.Message}");
            _out.WriteLine($"log length after checkpoint={Len(Log)}");
            engine.GetWalIndex().SnapshotCount.Should().Be(0);
        }

        [Theory, InlineData(true), InlineData(false)]
        public void Gate(bool control)
        {
            using var engine = Open();
            Insert(engine, 1);
            engine.Pragma("TIMEOUT", 2);
            var locker = Field(engine, "_locker");
            var gate = Field(locker, "_transaction");
            OnThread(() =>
            {
                var reader = engine.Query("rows", new Query());
                reader.Read();
                // hold the gate only when the lease is being returned
                HoldBriefly(Field(gate, "_sync"));
                if (!control) Thread.CurrentThread.Interrupt();
                _out.WriteLine("dispose: " + Record.Exception(reader.Dispose)?.GetType().Name);
                Record.Exception(() => Thread.Sleep(1));
            });
            _out.WriteLine("leases=" + ((LockService)locker).TransactionsCount);
            _out.WriteLine("rebuild: " + Record.Exception(() => engine.Rebuild())?.Message);
            ((LockService)Field(engine, "_locker")).TransactionsCount.Should().Be(0);
        }

        [Theory, InlineData(true), InlineData(false)]
        public void HandleExit(bool control)
        {
            var db = new LiteDatabase(_file.Filename);
            var tx = db.BeginTransaction();
            var col = tx.GetCollection("rows");
            var monitor = Field(Field(db, "_engine"), "_monitor");
            var calls = Field(Field(monitor, "_handleOperations"), "_calls");
            OnThread(() =>
            {
                Exception e = Record.Exception(() => col.Insert(Docs(() => { HoldBriefly(calls); if (!control) Thread.CurrentThread.Interrupt(); })));
                _out.WriteLine("insert: " + e?.GetType().Name);
                Record.Exception(() => Thread.Sleep(1));
            });
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var closing = Task.Run(db.Dispose);
            var done = closing.Wait(TimeSpan.FromSeconds(30));
            _out.WriteLine($"dispose returned={done} after {sw.Elapsed.TotalSeconds:0.0}s");
            Thread.Sleep(2000);
            Exception again = null;
            try { File.Open(_file.Filename, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(); } catch (Exception x) { again = x; }
            _out.WriteLine("exclusive open: " + again?.Message);
            sw.Elapsed.TotalSeconds.Should().BeLessThan(8);
        }

        private static System.Collections.Generic.IEnumerable<BsonDocument> Docs(Action last)
        {
            yield return new BsonDocument { ["_id"] = 1 };
            last();
        }

        [Theory, InlineData(true), InlineData(false)]
        public void SharedCommitStale(bool control)
        {
            SharedEngine Two() => new SharedEngine(new EngineSettings { Filename = _file.Filename, SharedOneFile = false });
            var a = Two();
            var b = Two();
            a.Insert("rows", new[] { new BsonDocument { ["_id"] = 1 } }, BsonAutoId.Int32);
            var use = Field(a, "_useLock");
            OnThread(() =>
            {
                a.BeginTrans();
                a.Insert("rows", new[] { new BsonDocument { ["_id"] = 2 } }, BsonAutoId.Int32);
                a.OwnershipStage = stage =>
                {
                    if (stage != "transaction-claim:running") return;
                    a.OwnershipStage = null;
                    HoldBriefly(use);
                    if (!control) Thread.CurrentThread.Interrupt();
                };
                var e = Record.Exception(() => a.Commit());
                _out.WriteLine("a.Commit(2): " + e?.GetType().Name);
                Record.Exception(() => Thread.Sleep(1));
            });
            _out.WriteLine($"a engine open={Field(a, "_engine") != null} users={Field(a, "_databaseUsers")}");
            OnThread(() => { for (var i = 100; i < 110; i++) b.Insert("rows", new[] { new BsonDocument { ["_id"] = i } }, BsonAutoId.Int32); });
            OnThread(() => _out.WriteLine("b sees " + Safe(() => Ids(b))));
            OnThread(() => _out.WriteLine("a sees " + Safe(() => Ids(a))));
            OnThread(() => _out.WriteLine("a.Insert(200): " + (Record.Exception(() => a.Insert("rows", new[] { new BsonDocument { ["_id"] = 200 } }, BsonAutoId.Int32))?.Message ?? "ok")));
            OnThread(() => _out.WriteLine("b sees " + Safe(() => Ids(b))));
            OnThread(() => _out.WriteLine("dispose: " + Record.Exception(() => { a.Dispose(); b.Dispose(); })?.Message));
            string final = null;
            OnThread(() => final = Safe(() => { using var c = new LiteEngine(new EngineSettings { Filename = _file.Filename }); return Ids(c); }));
            _out.WriteLine("cold open sees " + final);
            final.Should().Contain("109").And.Contain("200");
        }

        [Theory, InlineData(true), InlineData(false)]
        public void SharedAdmission(bool control)
        {
            SharedEngine Two() => new SharedEngine(new EngineSettings { Filename = _file.Filename, SharedOneFile = false });
            using var a = Two();
            using var b = Two();
            a.Insert("rows", new[] { new BsonDocument { ["_id"] = 1 } }, BsonAutoId.Int32);
            var use = Field(a, "_useLock");
            using var end = new ManualResetEventSlim();
            using var ready = new ManualResetEventSlim();
            var t = new Thread(() =>
            {
                a.OwnershipStage = stage =>
                {
                    if (stage != "before-admission") return;
                    a.OwnershipStage = null;
                    HoldBriefly(use);
                    if (!control) Thread.CurrentThread.Interrupt();
                };
                var e = Record.Exception(() => a.Insert("rows", new[] { new BsonDocument { ["_id"] = 2 } }, BsonAutoId.Int32));
                _out.WriteLine("a.Insert(2): " + e?.GetType().Name);
                Record.Exception(() => Thread.Sleep(1));
                ready.Set();
                end.Wait(Bound); // a pool or server thread lives on
            }) { IsBackground = true };
            t.Start();
            ready.Wait(Bound);
            var other = Task.Factory.StartNew(() => b.Insert("rows", new[] { new BsonDocument { ["_id"] = 3 } }, BsonAutoId.Int32), TaskCreationOptions.LongRunning);
            var ok = other.Wait(TimeSpan.FromSeconds(5));
            _out.WriteLine("another connection can write while that thread lives: " + ok);
            end.Set();
            try { other.Wait(Bound); } catch (Exception x) { _out.WriteLine(x.InnerException?.Message); }
            ok.Should().BeTrue();
        }

        private static System.Collections.Generic.IEnumerable<BsonDocument> Docs2(Action last)
        {
            yield return new BsonDocument { ["_id"] = 2 };
            last();
        }

        private static string Safe(Func<string> f) { try { return f(); } catch (Exception e) { return e.GetType().Name + ": " + e.Message; } }

        private static string Ids(ILiteEngine e)
        {
            using var r = e.Query("rows", new Query());
            var s = "";
            while (r.Read()) s += r.Current["_id"].AsInt32 + ",";
            return s;
        }

        // Dispose returns the reader's stream, the close then closes it in the pool.
        [Fact]
        public void PooledStreamClosed()
        {
            var engine = Open();
            for (var i = 1; i <= 50; i++) Insert(engine, i);
            var state = Field(engine, "_state");
            var outcomes = new System.Collections.Concurrent.ConcurrentQueue<string>();
            state.GetType().GetField("CheckpointOutcome").SetValue(state, (Action<string>)outcomes.Enqueue);
            var monitor = engine.GetMonitor();
            var registry = Field(monitor, "_transactions");
            using var committed = new ManualResetEventSlim();
            using var claimed = new ManualResetEventSlim();
            using var returned = new ManualResetEventSlim();
            using var go = new ManualResetEventSlim();

            // running call X in the first slot, an idle transaction Y in the second
            Exception callError = null;
            var call = new Thread(() =>
            {
                callError = Record.Exception(() =>
                {
                    var r = engine.Query("rows", new Query());
                    r.Read();
                    committed.Set();
                    claimed.Wait(Bound);
                    r.Dispose();
                });
            }) { IsBackground = true };
            // The reader's last step: enter, dispose the transaction, leave.
            monitor.AfterTransactionExit = () => { if (Thread.CurrentThread == call) { returned.Set(); go.Wait(Bound); } };
            call.Start();
            committed.Wait(Bound).Should().BeTrue();
            OnThread(() => engine.BeginTrans());
            registry.GetType().GetField("RegistrationStage", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(registry, (Action<string>)(s =>
            {
                if (s != "drained" || Interlocked.Increment(ref _drained) != 2) return;
                claimed.Set();
                returned.Wait(Bound);
            }));
            System.Collections.Generic.List<Exception> errors = null;
            OnThread(() => errors = (System.Collections.Generic.List<Exception>)typeof(LiteEngine).GetMethod("Close", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(bool), typeof(bool), typeof(bool) }, null).Invoke(engine, new object[] { true, false, false }));
            go.Set();
            call.Join(Bound);
            _out.WriteLine("close errors: " + string.Join(" | ", errors.Select(e => e.GetType().Name + ": " + e.Message)));
            _out.WriteLine("outcomes: " + string.Join(",", outcomes));
            _out.WriteLine("call: " + callError?.Message + " log=" + Len(Log));
            errors.Should().BeEmpty();
        }
        private int _drained;

        private static void HoldRw(ReaderWriterLockSlim gate)
        {
            using var held = new ManualResetEventSlim();
            Task.Factory.StartNew(() => { gate.EnterWriteLock(); try { held.Set(); Thread.Sleep(200); } finally { gate.ExitWriteLock(); } }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            held.Wait(Bound).Should().BeTrue();
        }
        private static void HoldBriefly(object gate)
        {
            using var held = new ManualResetEventSlim();
            Task.Factory.StartNew(() => { lock (gate) { held.Set(); Thread.Sleep(200); } }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            held.Wait(Bound).Should().BeTrue();
        }
        private static void OnThread(Action action)
        {
            Exception error = null;
            var thread = new Thread(() => error = Record.Exception(action)) { IsBackground = true };
            thread.Start();
            thread.Join(Bound).Should().BeTrue("nothing may wait for ever");
            error.Should().BeNull();
        }
        private LiteEngine Open() => new LiteEngine(new EngineSettings { Filename = _file.Filename });
        private static void Insert(LiteEngine engine, int id) => engine.Insert("rows", new[] { new BsonDocument { ["_id"] = id } }, BsonAutoId.Int32);
        private static object Field(object target, string name)
        {
            for (var t = target.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null) return f.GetValue(target);
            }
            throw new MissingFieldException(name);
        }
    }
}
#endif
