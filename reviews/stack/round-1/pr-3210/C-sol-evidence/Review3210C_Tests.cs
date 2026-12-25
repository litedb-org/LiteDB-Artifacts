using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace LiteDB.Tests.Issues
{
    public class Review3210C_Tests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Public_transaction_reader_and_readonly_matrix(bool shared)
        {
            using var file = new TempFile();
            string Connection(bool readOnly = false) => $"Filename={file.Filename};Connection={(shared ? "Shared" : "Direct")};ReadOnly={readOnly};Shared Linger=0";
            using (var db = new LiteDatabase(Connection()))
            {
                var c = db.GetCollection("rows");
                Assert.True(db.BeginTrans());
                c.Insert(new BsonDocument { ["_id"] = 1 });
                Assert.True(db.Rollback());
                Assert.Equal(0, c.Count());
                Assert.True(db.BeginTrans());
                c.Insert(new BsonDocument { ["_id"] = 2 });
                Assert.True(db.Commit());
                using (var tx = db.BeginTransaction())
                {
                    tx.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 3 });
                    tx.Commit();
                }
                using var peer = new LiteDatabase(Connection());
                using var reader = peer.Execute("select $ from rows");
                Assert.True(reader.Read());
                db.Dispose();
                int count = 1;
                while (reader.Read()) count++;
                Assert.Equal(2, count);
                foreach (var system in new[] { "$dump", "$indexes", "$transactions", "$snapshots", "$page_list" })
                    using (var result = peer.Execute("select $ from " + system)) while (result.Read()) { }
            }
            using (var readOnly = new LiteDatabase(Connection(true)))
            {
                Assert.True(readOnly.BeginTrans());
                Assert.Equal(2, readOnly.GetCollection("rows").Count());
                Assert.True(readOnly.Commit());
                Assert.True(readOnly.BeginTrans());
                Assert.True(readOnly.Rollback());
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Closing_with_open_public_results_leaves_peer_usable(bool shared)
        {
            using var file = new TempFile();
            var connection = $"Filename={file.Filename};Connection={(shared ? "Shared" : "Direct")};Shared Linger=0";
            using var db = new LiteDatabase(connection);
            db.GetCollection("rows").Insert(Enumerable.Range(1, 10).Select(i => new BsonDocument { ["_id"] = i }));
            using var peer = new LiteDatabase(connection);
            using var reader = db.Execute("select $ from rows");
            Assert.True(reader.Read());
            Task.Run(db.Dispose).GetAwaiter().GetResult();
            reader.Dispose();
            Assert.Equal(10, peer.GetCollection("rows").Count());
            peer.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 11 });
            Assert.Equal(11, peer.GetCollection("rows").Count());
        }

        [Fact]
        public void Caller_stream_remains_open_and_commits_survive_reopen()
        {
            using var data = new MemoryStream();
            using (var db = new LiteDatabase(data))
                db.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 });
            Assert.True(data.CanRead);
            using (var db = new LiteDatabase(data))
                Assert.Equal(1, db.GetCollection("rows").Count());
        }

        [Fact]
        public void Lazy_input_can_close_its_database_without_disturbing_peer()
        {
            using var file = new TempFile();
            using var peer = new LiteDatabase(file.Filename);
            using var db = new LiteDatabase(file.Filename);
            peer.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 1 });
            IEnumerable<BsonDocument> Rows()
            {
                yield return new BsonDocument { ["_id"] = 2 };
                db.Dispose();
            }
            var error = Assert.Throws<LiteException>(() => db.GetCollection("rows").Insert(Rows()));
            Assert.Equal(137, error.ErrorCode);
            Assert.Equal(1, peer.GetCollection("rows").Count());
            peer.GetCollection("rows").Insert(new BsonDocument { ["_id"] = 3 });
            Assert.Equal(2, peer.GetCollection("rows").Count());
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void Read_transform_disposal_preserves_other_database(bool shared, bool closeSelf)
        {
            using var file = new TempFile();
            Action during = null;
            Func<string, BsonValue, BsonValue> transform = (_, value) =>
            {
                var action = during;
                during = null;
                action?.Invoke();
                return value;
            };
            LiteDB.Engine.ILiteEngine Open()
            {
                var settings = new LiteDB.Engine.EngineSettings { Filename = file.Filename, ReadTransform = transform };
                return shared ? (LiteDB.Engine.ILiteEngine)new SharedEngine(settings) : new LiteDB.Engine.LiteEngine(settings);
            }
            using var db = new LiteDatabase(Open());
            using var peer = new LiteDatabase(Open());
            db.GetCollection("rows").Insert(Enumerable.Range(1, 10).Select(i => new BsonDocument { ["_id"] = i }));
            during = closeSelf ? db.Dispose : peer.Dispose;
            var read = 0;
            var error = Record.Exception(() =>
            {
                foreach (var row in db.GetCollection("rows").FindAll()) read++;
            });
            Assert.Null(during);
            if (closeSelf)
            {
                if (shared && error == null) Assert.Equal(10, read); // buffered snapshot completed under the call
                else Assert.True(error is ObjectDisposedException || error is LiteException le && le.ErrorCode == 137, error?.ToString() ?? "Direct result did not stop");
                Assert.Equal(10, peer.GetCollection("rows").Count());
            }
            else
            {
                Assert.Null(error);
                Assert.Equal(10, read);
                Assert.Equal(10, db.GetCollection("rows").Count());
            }
            GC.KeepAlive(transform);
        }
    }
}
