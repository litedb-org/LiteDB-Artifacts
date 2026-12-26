using System;
using System.Collections.Generic;
using System.Linq;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.RevC
{
    public class ScanAheadImpact_Tests
    {
        private readonly ITestOutputHelper _out;
        public ScanAheadImpact_Tests(ITestOutputHelper o) { _out = o; }

        // Remove duplicates by name inside one transaction that has already written to the collection.
        [Theory]
        [InlineData("Direct", "handle", true)]
        [InlineData("Direct", "legacy", true)]
        [InlineData("Shared", "handle", true)]
        [InlineData("Direct", "handle", false)]
        public void Dedupe(string cs, string mode, bool writeFirst)
        {
            using var file = new TempFile();
            Exception failed, peerAfter, reopen;
            using (var db = new LiteDatabase($"Filename={file.Filename};Connection={cs}"))
            using (var peer = new LiteDatabase($"Filename={file.Filename};Connection={cs}"))
            {
                db.GetCollection("people").Insert(Enumerable.Range(1, 100).Select(i => new BsonDocument { ["_id"] = i, ["name"] = "n" + (i / 2) }));
                peer.GetCollection("other").Insert(new BsonDocument { ["_id"] = 1 });
                using var tx = mode == "handle" ? db.BeginTransaction() : null;
                if (tx == null) db.BeginTrans();
                var people = tx?.GetCollection("people") ?? db.GetCollection("people");
                if (writeFirst) people.Update(new BsonDocument { ["_id"] = 50, ["name"] = "changed" });
                failed = Record.Exception(() =>
                {
                    foreach (var person in people.FindAll())
                        people.DeleteMany("name = @0 AND _id > @1", person["name"], person["_id"]);
                    if (tx != null) tx.Commit(); else db.Commit();
                });
                _out.WriteLine("loop: " + failed?.Message);
                tx?.Dispose();
                peerAfter = Record.Exception(() => peer.GetCollection("other").Insert(new BsonDocument { ["_id"] = 2 }));
                _out.WriteLine("other connection of the file: " + peerAfter?.Message);
            }
            reopen = Record.Exception(() => { using var again = new LiteDatabase(file.Filename); _out.WriteLine("rows after reopen " + again.GetCollection("people").Count()); });
            _out.WriteLine("reopen: " + reopen?.Message + " flag " + System.IO.File.ReadAllBytes(file.Filename)[191]);
            Assert.Null(failed); Assert.Null(peerAfter);
        }

        // No explicit transaction at all: the statement's own input query.
        [Fact]
        public void Automatic_statement_with_its_query_as_input()
        {
            using var file = new TempFile();
            using var db = new LiteDatabase(file.Filename);
            var rows = db.GetCollection("rows");
            rows.EnsureIndex("rank");
            rows.Insert(Enumerable.Range(1, 100).Select(i => new BsonDocument { ["_id"] = i, ["rank"] = i }));
            var error = Record.Exception(() =>
                _out.WriteLine("updated " + rows.Update(rows.Find("rank > 0 AND rank < 90").Where(d => d["_id"] % 10 == 0).Select(d => new BsonDocument { ["_id"] = d["_id"].AsInt32 + 1, ["rank"] = -1 }))));
            _out.WriteLine("error " + error?.Message);
            Assert.Null(Record.Exception(() => db.GetCollection("x").Insert(new BsonDocument())));
            Assert.Equal(8, rows.Count("rank = -1"));
        }
    }
}
