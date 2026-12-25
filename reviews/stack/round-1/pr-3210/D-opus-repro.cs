using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Issues
{
    [Collection("DirectProcessHost")]
    public class ZProbeD_Tests
    {
        private readonly ITestOutputHelper _out;
        public ZProbeD_Tests(ITestOutputHelper o) { _out = o; }

        [Fact]
        public void P1_Every_member_of_a_disposed_database()
        {
            foreach (var sibling in new[] { false, true })
            {
                using var file = new TempFile();
                using (var seed = new LiteDatabase(file.Filename)) seed.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 });
                using var other = sibling ? new LiteDatabase(file.Filename) : null;
                var db = new LiteDatabase(file.Filename);
                db.Dispose();
                void Try(string name, Func<object> f)
                {
                    try { _out.WriteLine($"sibling={sibling} {name}: returned {f()}"); }
                    catch (Exception ex) { _out.WriteLine($"sibling={sibling} {name}: {ex.GetType().Name} {(ex as LiteException)?.ErrorCode}"); }
                }
                Try("UserVersion", () => db.UserVersion);
                Try("Timeout", () => db.Timeout);
                Try("CheckpointSize", () => db.CheckpointSize);
                Try("Collation", () => db.Collation);
                Try("Pragma", () => db.Pragma("USER_VERSION"));
                Try("PRAGMA sql", () => { using var r = db.Execute("PRAGMA USER_VERSION"); r.Read(); return r.Current; });
                Try("set UserVersion", () => { db.UserVersion = 3; return "ok"; });
                Try("Commit", () => db.Commit());
                Try("Rollback", () => db.Rollback());
                Try("Rebuild", () => db.Rebuild());
                Try("names", () => db.GetCollectionNames().Count());
                Try("exists", () => db.CollectionExists("rows"));
            }
        }

        private static object Field(object target, string name)
        {
            for (var t = target.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                if (f != null) return f.GetValue(target);
            }
            throw new Exception(name);
        }

        private static void HoldBriefly(object gate)
        {
            using var held = new ManualResetEventSlim();
            Task.Factory.StartNew(() => { lock (gate) { held.Set(); Thread.Sleep(300); } },
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            held.Wait();
        }

        // Thread.Interrupt while a reader is closed and another thread is at the transaction gate.
        [Fact]
        public void P2_Interrupted_reader_close_returns_its_lease()
        {
            using var file = new TempFile();
            using var engine = new LiteEngine(new EngineSettings { Filename = file.Filename });
            engine.Insert("rows", Enumerable.Range(1, 100).Select(i => new BsonDocument { ["_id"] = i }), BsonAutoId.Int32);
            var locker = (LockService)Field(engine, "_locker");
            var gate = Field(Field(locker, "_transaction"), "_sync");
            Exception error = null;
            var t = new Thread(() =>
            {
                var reader = engine.Query("rows", new Query());
                reader.Read();
                HoldBriefly(gate);
                Thread.CurrentThread.Interrupt();
                error = Record.Exception(() => reader.Dispose());
            });
            t.Start(); t.Join();
            _out.WriteLine("reader.Dispose: " + error?.GetType().Name + "; leases " + locker.TransactionsCount);
            Assert.Equal(0, locker.TransactionsCount);
        }

        // The same while a transaction handle's call ends: Dispose waits for that call.
        [Fact]
        public void P3_Interrupted_handle_call_does_not_keep_Dispose_waiting()
        {
            using var file = new TempFile();
            var engine = new LiteEngine(new EngineSettings { Filename = file.Filename });
            var db = new LiteDatabase(engine, disposeOnClose: false);
            db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 });
            var calls = Field(Field(engine.GetMonitor(), "_handleOperations"), "_calls");
            Exception error = null;
            IEnumerable<BsonDocument> Docs()
            {
                yield return new BsonDocument { ["_id"] = 2 };
                HoldBriefly(calls);
                Thread.CurrentThread.Interrupt();
            }
            var t = new Thread(() =>
            {
                var tx = db.BeginTransaction();
                error = Record.Exception(() => { tx.GetCollection("rows").Insert(Docs()); });
            });
            t.Start(); t.Join();
            _out.WriteLine("handle call: " + error?.GetType().Name + "; calls " + ((System.Collections.ICollection)new List<object>(((System.Collections.IEnumerable)calls).Cast<object>())).Count);
            var closing = Task.Factory.StartNew(engine.Dispose, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Assert.True(closing.Wait(TimeSpan.FromSeconds(15)), "engine.Dispose does not return");
        }

        // The same for the snapshot pin: a leaked one keeps the log.
        [Fact]
        public void P4_Interrupted_reader_close_between_calls_of_a_cut_off_database()
        {
            using var file = new TempFile();
            using var survivor = new LiteEngine(new EngineSettings { Filename = file.Filename });
            survivor.Insert("rows", Enumerable.Range(1, 100).Select(i => new BsonDocument { ["_id"] = i }), BsonAutoId.Int32);
            var peer = new LiteEngine(new EngineSettings { Filename = file.Filename });
            var reader = peer.Query("rows", new Query());
            reader.Read();
            var locker = (LockService)Field(survivor, "_locker");
            var gate = Field(Field(locker, "_transaction"), "_sync");
            Exception error = null;
            var t = new Thread(() =>
            {
                HoldBriefly(gate);
                Thread.CurrentThread.Interrupt();
                error = Record.Exception(() => peer.Dispose());
            });
            t.Start(); t.Join();
            _out.WriteLine("peer.Dispose: " + error?.GetType().Name + " " + error?.Message + "; leases " + locker.TransactionsCount);
            _out.WriteLine("survivor: " + Record.Exception(() => survivor.Insert("rows", new[] { new BsonDocument { ["_id"] = 1000 } }, BsonAutoId.Int32))?.Message);
            Assert.Equal(0, locker.TransactionsCount);
        }
    }
}
