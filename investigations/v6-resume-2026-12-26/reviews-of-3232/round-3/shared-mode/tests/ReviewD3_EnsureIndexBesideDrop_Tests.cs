using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using FluentAssertions;
using LiteDB.Tests;
using Xunit;

namespace LiteDB.Internals
{
    [Collection("DirectProcessHost")]
    public class ReviewD3_EnsureIndexBesideDrop_Tests
    {
        // EnsureIndex reads $indexes of the whole database; another thread drops a collection of its own.
        [Theory]
        [InlineData(false, false)] // control: collections come, none goes
        [InlineData(true, false)]
        [InlineData(true, true)]   // the same inside a transaction handle, whose transaction is lost
        public void EnsureIndex_does_not_fail_when_another_collection_is_dropped(bool drop, bool handle)
        {
            using var file = new TempFile();
            using var db = new LiteDatabase(file.Filename);
            for (var i = 0; i < 20; i++) db.GetCollection("fixed" + i).Insert(new BsonDocument { ["_id"] = 1, ["x"] = 1 });
            var errors = new ConcurrentBag<Exception>();
            var stop = false;
            var other = new Thread(() =>
            {
                for (var i = 0; !Volatile.Read(ref stop); i++)
                {
                    var name = "tmp" + (drop ? 0 : i % 200);
                    db.GetCollection(name).Upsert(new BsonDocument { ["_id"] = 1 });
                    if (drop) db.DropCollection(name);
                }
            });
            other.Start();
            var clock = Stopwatch.StartNew();
            var calls = 0;
            while (clock.ElapsedMilliseconds < 8000 && errors.Count < 3)
            {
                calls++;
                try
                {
                    if (handle) { using var t = db.BeginTransaction(); t.GetCollection("fixed1").EnsureIndex("x"); t.Commit(); }
                    else db.GetCollection("fixed1").EnsureIndex("x");
                }
                catch (Exception ex) { errors.Add(ex); }
            }
            Volatile.Write(ref stop, true);
            other.Join();
            errors.Should().BeEmpty("after " + calls + " calls in " + clock.ElapsedMilliseconds + " ms");
        }
    }
}
