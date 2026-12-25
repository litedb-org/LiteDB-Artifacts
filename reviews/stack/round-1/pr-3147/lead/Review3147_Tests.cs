using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Issues
{
    // Lead review of #3147, round 1. Every test here states the expected behaviour and FAILS on bce0a5431 and 67b60845d.
    public class Review3147_Tests
    {
        private static BsonDocument Row(int id, int size = 0) => new BsonDocument { ["_id"] = id, ["p"] = new string('x', size) };

        // Finding 1: the automatic checkpoint of a nested commit stops the engine.
        [Fact]
        public void Nested_ordinary_write_in_a_handle_call_survives_the_automatic_checkpoint()
        {
            using var file = new TempFile();
            using var db = new LiteDatabase(file.Filename);
            using var other = new LiteDatabase(file.Filename);
            db.CheckpointSize = 20;
            IEnumerable<BsonDocument> Lazy()
            {
                for (var i = 1; i <= 100; i++) { db.GetCollection("audit").Insert(Row(i, 3000)); yield return Row(i); }
            }
            using (var handle = db.BeginTransaction())
            {
                Assert.Equal(100, handle.GetCollection("orders").Insert(Lazy()));
                handle.Commit();
            }
            Assert.Equal(100, other.GetCollection("audit").Count());
            Assert.Equal(100, other.GetCollection("orders").Count());
        }

        // Finding 1: an explicit checkpoint there may be refused, but must not stop the engine.
        [Fact]
        public void Refused_checkpoint_in_a_handle_call_leaves_the_engine_open()
        {
            using var file = new TempFile();
            using var db = new LiteDatabase(file.Filename);
            db.GetCollection("a").Insert(Row(1));
            IEnumerable<BsonDocument> Lazy() { Record.Exception(() => db.Checkpoint()); yield return Row(1); }
            using (var handle = db.BeginTransaction()) { handle.GetCollection("orders").Insert(Lazy()); handle.Commit(); }
            Assert.Equal(1, db.GetCollection("orders").Count());
        }

        // Finding 2: a nested read is refused while another thread queues for exclusive access.
        [Fact]
        public void Nested_ordinary_read_in_a_handle_call_is_admitted_past_a_queued_exclusive_waiter()
        {
            using var file = new TempFile();
            using var engine = new LiteEngine(file.Filename);
            using var db = new LiteDatabase(engine, disposeOnClose: false);
            db.GetCollection("cfg").Insert(Row(1));
            var locker = (LockService)typeof(LiteEngine).GetField("_locker", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(engine);
            var gate = typeof(LockService).GetField("_transaction", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(locker);
            var waiting = gate.GetType().GetField("_waitingWriters", BindingFlags.Instance | BindingFlags.NonPublic);
            Task maintenance = null;
            IEnumerable<BsonDocument> Lazy()
            {
                maintenance = Task.Run(() => { locker.EnterExclusive(); locker.ExitExclusive(); });
                Assert.True(SpinWait.SpinUntil(() => (int)waiting.GetValue(gate) > 0, TimeSpan.FromSeconds(5)));
                Assert.NotNull(db.GetCollection("cfg").FindById(1));
                yield return Row(1);
            }
            using (var handle = db.BeginTransaction())
            {
                handle.GetCollection("orders").Insert(Lazy());
                handle.Commit();
            }
            Assert.True(maintenance.Wait(TimeSpan.FromSeconds(10)));
            Assert.Equal(1, db.GetCollection("orders").Count());
        }

        // Finding 3: the wait budget of a Shared call (or handle call) limits calls on another database.
        [Theory]
        [InlineData("Direct")] // control, passes
        [InlineData("Shared")]
        public void A_nested_call_on_another_database_uses_its_own_timeout(string mode)
        {
            using var fileA = new TempFile();
            using var fileB = new TempFile();
            using var a = new LiteDatabase($"Filename={fileA.Filename};Connection={mode}");
            using var b = new LiteDatabase(fileB.Filename);
            a.Timeout = TimeSpan.FromSeconds(1);
            a.GetCollection("z").Count();
            b.GetCollection("rows").Insert(Row(1));
            using var held = new ManualResetEventSlim();
            var holder = Task.Run(() =>
            {
                using var tx = b.BeginTransaction();
                tx.GetCollection("rows").Insert(Row(2));
                held.Set();
                Thread.Sleep(2500);
                tx.Commit();
            });
            Assert.True(held.Wait(TimeSpan.FromSeconds(10)));
            IEnumerable<BsonDocument> Source() { b.GetCollection("rows").Insert(Row(3)); yield return Row(1); }
            Assert.Equal(1, a.GetCollection("copy").Insert(Source()));
            Assert.True(holder.Wait(TimeSpan.FromSeconds(10)));
        }

        // Finding 5: 5.0.21 kept collections of a disposed facade over a caller-owned engine working.
        [Fact]
        public void Collection_of_a_disposed_facade_over_a_caller_owned_engine_still_works()
        {
            using var file = new TempFile();
            using var engine = new LiteEngine(file.Filename);
            IEnumerable<BsonDocument> rows;
            using (var db = new LiteDatabase(engine, disposeOnClose: false)) { db.GetCollection("rows").Insert(Row(1)); rows = db.GetCollection("rows").FindAll(); }
            Assert.Equal(1, rows.Count());
        }

        // Finding 6: a begin that can only wait for its own thread is refused at once.
        [Fact]
        public void Shared_begin_inside_a_running_call_of_the_same_connection_is_refused_at_once()
        {
            using var file = new TempFile();
            using var db = new LiteDatabase($"Filename={file.Filename};Connection=Shared");
            db.Timeout = TimeSpan.FromSeconds(3);
            db.GetCollection("a").Count();
            var elapsed = TimeSpan.Zero;
            IEnumerable<BsonDocument> Lazy()
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Assert.NotNull(Record.Exception(() => db.BeginTransaction().Dispose()));
                elapsed = clock.Elapsed;
                yield return Row(1);
            }
            db.GetCollection("a").Insert(Lazy());
            Assert.True(elapsed < TimeSpan.FromSeconds(1), $"waited {elapsed} for its own thread");
        }

        // Finding 7: $cols and $indexes of a handle leave out what the handle created.
        [Theory]
        [InlineData("$cols")]
        [InlineData("$indexes")]
        public void Handle_metadata_shows_its_own_new_collection(string source)
        {
            using var file = new TempFile();
            using var db = new LiteDatabase(file.Filename);
            using var handle = db.BeginTransaction();
            handle.GetCollection("fresh").Insert(Row(1));
            Assert.Contains("fresh", handle.GetCollectionNames());
            Assert.Contains(handle.GetCollection(source).FindAll(), x => (source == "$cols" ? x["name"] : x["collection"]).AsString == "fresh");
        }
    }
}
