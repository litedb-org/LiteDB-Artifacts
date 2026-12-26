using System;
using System.Threading;
using FluentAssertions;
using LiteDB.Engine;
using LiteDB.Tests;
using Xunit;

namespace LiteDB.Internals
{
    [Collection("DirectProcessHost")]
    public class RevD_Tests
    {
        private static BsonDocument Row(int id) => new BsonDocument { ["_id"] = id };

        /// B's engine is disposed by the application, then the LiteDatabase around it while A rebuilds.
        [Theory]
        [InlineData(false, false)] // control: no late Dispose
        [InlineData(true, false)]  // control: late Dispose of a database without a handle
        [InlineData(true, true)]
        public void A_late_dispose_of_a_released_facade_leaves_the_rebuild_of_another(bool late, bool handle)
        {
            using var file = new TempFile();
            using var a = new LiteDatabase(file.Filename);
            a.Timeout = TimeSpan.FromSeconds(10);
            a.GetCollection("a").Insert(Row(1));
            var engineB = new LiteEngine(new EngineSettings { Filename = file.Filename });
            var b = new LiteDatabase(engineB);
            if (handle) b.BeginTransaction().GetCollection("b").Insert(Row(1));
            engineB.Dispose(); // B has given its reference back

            using var ready = new ManualResetEventSlim();
            using var end = new ManualResetEventSlim();
            var user = new Thread(() => { a.BeginTrans(); a.GetCollection("a").Insert(Row(2)); ready.Set(); end.Wait(); a.Commit(); });
            user.Start();
            ready.Wait();
            Exception error = null;
            var rebuild = new Thread(() => error = Record.Exception(() => a.Rebuild()));
            rebuild.Start();
            Thread.Sleep(400);
            if (late) Record.Exception(() => b.Dispose());
            Thread.Sleep(200);
            end.Set();
            user.Join();
            rebuild.Join();
            error.Should().BeNull();
            a.GetCollection("a").Count().Should().Be(2);
        }

        /// The engine that the application uses itself is disposed beside its Rebuild, with an idle handle open.
        [Fact]
        public void Disposing_the_engine_refuses_its_rebuild()
        {
            using var file = new TempFile();
            var engine = new LiteEngine(new EngineSettings { Filename = file.Filename });
            var db = new LiteDatabase(engine, null, false);
            db.Timeout = TimeSpan.FromSeconds(10);
            db.GetCollection("a").Insert(Row(1));
            db.BeginTransaction().GetCollection("a").Insert(Row(2));
            Exception error = null;
            var rebuild = new Thread(() => error = Record.Exception(() => engine.Rebuild(null)));
            rebuild.Start();
            Thread.Sleep(400);
            engine.Dispose();
            rebuild.Join();
            error.Should().BeOfType<LiteException>().Which.ErrorCode.Should().Be(LiteException.ENGINE_DISPOSED);
        }
    }
}
