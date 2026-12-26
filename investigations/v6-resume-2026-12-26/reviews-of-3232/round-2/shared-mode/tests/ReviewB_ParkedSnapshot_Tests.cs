#if NET8_0_OR_GREATER
using System;
using System.IO;
using System.Linq;
using System.Threading;
using FluentAssertions;
using LiteDB.Client.Shared;
using LiteDB.Tests;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Internals
{
    [Collection("SharedOneFilePublication")]
    public class ReviewB_ParkedSnapshot_Tests
    {
        private static string Ids(LiteDatabase db) => string.Join(",", db.GetCollection("c").FindAll().Select(d => d["_id"].AsInt32));

        // Default settings on storage whose directory cannot be synced (#2242): every commit fences "uncertain".
        [OneFileTheory]
        [InlineData(0, true)]     // control: storage syncs
        [InlineData(22, false)]   // control: no read between the commits, nothing is parked
        [InlineData(22, true)]
        public void Read_after_an_idle_tenure_sees_every_acknowledged_commit(int errno, bool readBetween)
        {
            using var file = new TempFile();
            NativeFileSync.SimulateDirectoryErrno = _ => errno;
            try
            {
                using var db = new LiteDatabase($"filename={file.Filename};connection=shared");
                var c = db.GetCollection("c");
                c.Insert(new BsonDocument { ["_id"] = 1 });
                if (readBetween) Ids(db).Should().Be("1");
                c.Insert(new BsonDocument { ["_id"] = 2 });
                Thread.Sleep(500); // the tenure ends unasked after 100 ms
                Ids(db).Should().Be("1,2");
            }
            finally { NativeFileSync.SimulateDirectoryErrno = null; }
        }

        [OneFileTheory]
        [InlineData(true, true)]     // control: durable commits
        [InlineData(false, false)]   // control: nothing parked
        [InlineData(false, true)]
        public void Read_after_an_abandoned_transaction_sees_every_acknowledged_commit(bool durable, bool readBetween)
        {
            using var file = new TempFile();
            using var db = new LiteDatabase($"filename={file.Filename};connection=shared;durable commits={durable}");
            var c = db.GetCollection("c");
            var thread = new Thread(() =>
            {
                c.Insert(new BsonDocument { ["_id"] = 1 });
                if (readBetween) Ids(db);
                c.Insert(new BsonDocument { ["_id"] = 2 });
                db.BeginTrans();
                c.Insert(new BsonDocument { ["_id"] = 3 });
            });
            thread.Start();
            thread.Join();
            Thread.Sleep(500);
            Ids(db).Should().Be("1,2");
        }
    }
}
#endif
