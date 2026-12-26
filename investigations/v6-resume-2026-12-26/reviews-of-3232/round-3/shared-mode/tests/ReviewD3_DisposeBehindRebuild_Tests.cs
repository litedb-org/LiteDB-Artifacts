using System;
using System.Diagnostics;
using System.Threading;
using FluentAssertions;
using LiteDB.Tests;
using Xunit;

namespace LiteDB.Internals
{
    [Collection("DirectProcessHost")]
    public class ReviewD3_DisposeBehindRebuild_Tests
    {
        // A thread left a transaction (or a result) open, a Rebuild waits for it, and the database is disposed.
        // D-38 (b), (d): Dispose ends that transaction and does not wait for ordinary calls.
        [Theory]
        [InlineData("connection=direct", "transaction", false)] // control: no Rebuild
        [InlineData("connection=direct", "none", true)]         // control: nothing open
        [InlineData("connection=direct", "transaction", true)]
        [InlineData("connection=direct", "reader", true)]
        [InlineData("connection=shared", "transaction", true)]
        [InlineData("connection=shared;shared one file=false", "transaction", true)]
        public void Dispose_ends_what_a_waiting_rebuild_waits_for(string mode, string open, bool rebuild)
        {
            using var file = new TempFile();
            using var db = new LiteDatabase("filename=" + file.Filename + ";" + mode);
            db.Timeout = TimeSpan.FromSeconds(8); // the default is 60
            for (var i = 1; i <= 500; i++) db.GetCollection("a").Insert(new BsonDocument { ["_id"] = i, ["t"] = new string('x', 500) });

            using var end = new ManualResetEventSlim();
            using var ready = new ManualResetEventSlim();
            var idle = new Thread(() =>
            {
                if (open == "transaction") { db.BeginTrans(); db.GetCollection("a").Insert(new BsonDocument { ["_id"] = 1000 }); }
                var rows = open == "reader" ? db.GetCollection("a").FindAll().GetEnumerator() : null;
                rows?.MoveNext();
                ready.Set();
                end.Wait();
            });
            idle.Start();
            ready.Wait();

            Exception error = null;
            var rebuilding = new Thread(() => error = Record.Exception(() => db.Rebuild()));
            if (rebuild) { rebuilding.Start(); Thread.Sleep(500); }
            var clock = Stopwatch.StartNew();
            db.Dispose();
            var waited = clock.Elapsed;
            if (rebuild) rebuilding.Join();
            end.Set();
            idle.Join();
            using (var again = new LiteDatabase(file.Filename)) again.GetCollection("a").Count().Should().Be(500);
            waited.Should().BeLessThan(TimeSpan.FromSeconds(3), "Rebuild ended with: " + error?.Message);
        }
    }
}
