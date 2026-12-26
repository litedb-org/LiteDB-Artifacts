using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;
using static LiteDB.Tests.InterruptedWait;

namespace LiteDB.Tests.RevC
{
    [Collection("DirectProcessHost")]
    public class HandleEntryInterrupt_Tests
    {
        private readonly ITestOutputHelper _out;
        public HandleEntryInterrupt_Tests(ITestOutputHelper o) { _out = o; }
        private static BsonDocument Row(int id) => new BsonDocument { ["_id"] = id };

        [Theory]
        [InlineData("insert", true)]
        [InlineData("commit", true)]
        [InlineData("rollback", true)]
        [InlineData("dispose", true)]
        [InlineData("insert", false)]
        public void Forced(string op, bool interrupt)
        {
            using var file = new TempFile();
            using var db = new LiteDatabase(file.Filename);
            db.Timeout = TimeSpan.FromSeconds(2);
            var engine = (LiteEngine)Field(db, "_engine");
            var calls = Field(Field(engine.GetMonitor(), "_handleOperations"), "_calls");
            LiteTransactionState state = default;
            Outcome(() =>
            {
                var tx = db.BeginTransaction();
                tx.GetCollection("rows").Insert(Row(1));
                Exception error;
                using (interrupt ? Arm(calls) : null) error = Record.Exception(() =>
                {
                    if (op == "insert") tx.GetCollection("rows").Insert(Row(2));
                    if (op == "commit") tx.Commit();
                    if (op == "rollback") tx.Rollback();
                    if (op == "dispose") tx.Dispose();
                });
                try { Thread.Sleep(1); } catch (ThreadInterruptedException) { }
                state = tx.State;
                _out.WriteLine(op + ": " + error?.GetType().Name + " state " + tx.State);
                _out.WriteLine("dispose: " + Record.Exception(tx.Dispose)?.Message);
            });
            var locks = (LockService)Field(engine, "_locker");
            var next = Outcome(() => db.GetCollection("rows").Insert(Row(3)));
            _out.WriteLine("leases left: " + locks.TransactionsCount + ", snapshots " + engine.GetWalIndex().SnapshotCount + ", next writer: " + next?.Message);
            Assert.Null(next);
            Assert.Equal(0, locks.TransactionsCount);
        }

        // Nothing forced: threads with handles of their own, interrupted now and then.
        [Fact]
        public void Unforced()
        {
            using var file = new TempFile();
            using var db = new LiteDatabase(file.Filename);
            db.Timeout = TimeSpan.FromSeconds(5);
            var stop = false; long started = 0, interrupted = 0; var others = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var threads = Enumerable.Range(0, 8).Select(n => new Thread(() =>
            {
                while (!Volatile.Read(ref stop))
                {
                    try
                    {
                        using (var tx = db.BeginTransaction())
                        {
                            var rows = tx.GetCollection("c" + n);
                            for (var i = 0; i < 50; i++) rows.FindById(1);
                            rows.Upsert(Row(1));
                            Interlocked.Increment(ref started);
                        }
                    }
                    catch (ThreadInterruptedException) { Interlocked.Increment(ref interrupted); }
                    catch (Exception e) { others.Enqueue(e.GetType().Name + ": " + e.Message); if (others.Count > 20) return; }
                }
            }) { IsBackground = true }).ToArray();
            foreach (var t in threads) t.Start();
            var clock = Stopwatch.StartNew(); var random = new Random(1);
            while (clock.Elapsed < TimeSpan.FromSeconds(20)) { threads[random.Next(8)].Interrupt(); Thread.Sleep(1); }
            Volatile.Write(ref stop, true);
            foreach (var t in threads) Assert.True(t.Join(TimeSpan.FromSeconds(60)));
            var engine = (LiteEngine)Field(db, "_engine");
            var left = ((LockService)Field(engine, "_locker")).TransactionsCount;
            _out.WriteLine($"started {started} interrupted {interrupted} left {left}");
            foreach (var g in others.GroupBy(x => x)) _out.WriteLine(g.Count() + "x " + g.Key);
            Assert.Equal(0, left);
        }
    }
}
