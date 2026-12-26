using System;
using System.Collections.Generic;
using System.Linq;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.RevC
{
    public class ScanAhead_Tests
    {
        private readonly ITestOutputHelper _out;
        public ScanAhead_Tests(ITestOutputHelper o) { _out = o; }

        // Delete (or update the indexed field of) a document that the open scan has not reached.
        [Theory]
        [InlineData("handle", true, "delete", "pk")]
        [InlineData("handle", false, "delete", "pk")]
        [InlineData("legacy", true, "delete", "pk")]
        [InlineData("legacy", false, "delete", "pk")]
        [InlineData("handle", true, "delete", "range")]
        [InlineData("legacy", true, "delete", "range")]
        [InlineData("handle", true, "update", "v")]
        [InlineData("legacy", true, "update", "v")]
        [InlineData("handle", true, "update", "vrange")]
        [InlineData("handle", true, "deletemany", "pk")]
        [InlineData("handle", true, "deleteall", "pk")]
        [InlineData("legacy", true, "deleteall", "pk")]
        [InlineData("handle", true, "input", "v")]
        [InlineData("legacy", true, "input", "v")]
        public void Ahead(string mode, bool writeFirst, string op, string scan)
        {
            using var file = new TempFile();
            using (var db = new LiteDatabase(file.Filename))
            {
                db.GetCollection("a").EnsureIndex("v");
                db.GetCollection("a").Insert(Enumerable.Range(1, 200).Select(x => new BsonDocument { ["_id"] = x, ["v"] = x, ["p"] = new string('x', 200) }));
                db.GetCollection("keep").Insert(new BsonDocument { ["_id"] = 1 });
                var handle = mode == "handle";
                Exception error;
                var seen = new List<int>();
                using (var tx = handle ? db.BeginTransaction() : null)
                {
                    if (!handle) db.BeginTrans();
                    var rows = tx?.GetCollection("a") ?? db.GetCollection("a");
                    if (writeFirst) rows.Insert(new BsonDocument { ["_id"] = 1000, ["v"] = 1000 });
                    IEnumerable<BsonDocument> Q() => scan == "pk" ? rows.FindAll() : scan == "range" ? rows.Find("_id >= 1") :
                        scan == "v" ? rows.Find(Query.All("v")) : rows.Find("v >= 1");
                    error = Record.Exception(() =>
                    {
                        if (op == "input")
                        {
                            rows.Update(Q().Select(d => { var id = d["_id"].AsInt32; seen.Add(id); return new BsonDocument { ["_id"] = id + 1, ["v"] = -id }; }).Take(500));
                            return;
                        }
                        foreach (var d in Q())
                        {
                            var id = d["_id"].AsInt32;
                            seen.Add(id);
                            if (seen.Count > 1000) throw new Exception("endless");
                            if (id >= 100) continue;
                            if (op == "delete") rows.Delete(id + 1);
                            else if (op == "deletemany") rows.DeleteMany("_id > " + id + " AND _id <= " + (id + 3));
                            else if (op == "deleteall") { if (id == 5) rows.DeleteAll(); }
                            else rows.Update(new BsonDocument { ["_id"] = id + 1, ["v"] = 5000 + id });
                        }
                    });
                    _out.WriteLine("seen " + seen.Count + ": " + string.Join(",", seen.Take(30)));
                    _out.WriteLine("loop: " + error?.GetType().Name + " " + error?.Message);
                    var commit = Record.Exception(() => { if (handle) tx.Commit(); else db.Commit(); });
                    _out.WriteLine("commit: " + commit?.GetType().Name + " " + commit?.Message);
                }
                var after = Record.Exception(() => db.GetCollection("keep").Count());
                _out.WriteLine("other collection after: " + after?.Message);
            }
            var bytes = System.IO.File.ReadAllBytes(file.Filename);
            _out.WriteLine("invalid flag: " + bytes[191]);
        }
    }
}
