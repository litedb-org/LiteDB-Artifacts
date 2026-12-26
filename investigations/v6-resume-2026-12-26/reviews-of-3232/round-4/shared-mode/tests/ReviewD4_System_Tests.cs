using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FluentAssertions;
using LiteDB.Tests;
using LiteDB.Vector;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Internals
{
    [Collection("DirectProcessHost")]
    public class ReviewD4_System_Tests
    {
        private readonly ITestOutputHelper _out;
        public ReviewD4_System_Tests(ITestOutputHelper o) => _out = o;
        static BsonDocument Row(int id, Random r) => new BsonDocument { ["_id"] = id, ["x"] = id % 17, ["t"] = new string('x', r.Next(10, 3000)),
            ["v"] = new BsonVector(new[] { (float)r.NextDouble(), (float)r.NextDouble(), (float)r.NextDouble() }) };

        [Theory]
        [InlineData("connection=direct;initial size=8MB", 1)]
        [InlineData("connection=direct", 2)]
        [InlineData("connection=shared;initial size=8MB", 3)]
        [InlineData("connection=shared", 4)]
        public void S_system_collections_beside_changes(string mode, int seed)
        {
            using var file = new TempFile();
            var errors = new ConcurrentDictionary<string, (int n, string first)>();
            var counts = new ConcurrentDictionary<string, int>();
            var text = "filename=" + file.Filename + ";" + mode;
            void Note(string who, Exception e) => errors.AddOrUpdate(who + ": " + e.GetType().Name + " " + e.Message, _ => (1, e.ToString()), (_, o) => (o.n + 1, o.first));
            using (var db = new LiteDatabase(text))
            using (var db2 = new LiteDatabase(text))
            {
                db.Execute("PRAGMA CHECKPOINT = 100");
                for (var c = 0; c < 4; c++)
                {
                    var r = new Random(c);
                    db.GetCollection("c" + c).Insert(Enumerable.Range(1, 60).Select(i => Row(i, r)));
                    db.GetCollection("c" + c).EnsureIndex("x");
                    db.GetCollection("c" + c).EnsureIndex("v", BsonExpression.Create("$.v"), new VectorIndexOptions(3, VectorDistanceMetric.Euclidean));
                }
                var clock = Stopwatch.StartNew();
                bool Go() => clock.ElapsedMilliseconds < 9000;
                var threads = new List<Thread>();
                for (var w = 0; w < 3; w++)
                {
                    var n = w; var d = w % 2 == 0 ? db : db2;
                    threads.Add(new Thread(() =>
                    {
                        var r = new Random(seed * 100 + n);
                        while (Go())
                        {
                            var name = n == 0 ? "tmp" : "c" + n;
                            try
                            {
                                var what = r.Next(8);
                                counts.AddOrUpdate("write" + what, 1, (_, o) => o + 1);
                                if (what == 0) { if (n == 0) d.DropCollection(name); }
                                else if (what == 1) d.GetCollection(name).DropIndex("x");
                                else if (what == 2) d.GetCollection(name).EnsureIndex("x");
                                else if (what == 3) { d.GetCollection(name).DropIndex("v"); }
                                else if (what == 4) { d.GetCollection(name).EnsureIndex("v", BsonExpression.Create("$.v"), new VectorIndexOptions(3, VectorDistanceMetric.Euclidean)); }
                                else
                                {
                                    d.BeginTrans();
                                    try
                                    {
                                        for (var i = 0; i < 40; i++) { d.GetCollection(name).Upsert(Row(r.Next(1, 300), r)); if (r.Next(3) == 0) d.GetCollection(name).Delete(r.Next(1, 300)); }
                                        if (r.Next(2) == 0) Thread.Sleep(5);
                                        if (r.Next(3) == 0) d.Rollback(); else d.Commit();
                                    }
                                    catch { d.Rollback(); throw; }
                                }
                            }
                            catch (Exception e) { Note("writer", e); }
                        }
                    }));
                }
                foreach (var query in new[] { "SELECT $ FROM $dump", "SELECT $ FROM $page_list", "SELECT $ FROM $indexes", "SELECT $ FROM $cols", "SELECT $ FROM $dump(150)", "SELECT $ FROM $page_list(150)", "VECTOR", "SELECT $ FROM $snapshots" })
                {
                    var d = threads.Count % 2 == 0 ? db : db2;
                    threads.Add(new Thread(() =>
                    {
                        while (Go())
                        {
                            try
                            {
                                if (query == "VECTOR")
                                {
                                    var hits = d.GetCollection("c1").Query().TopKNear("v", new[] { 0.5f, 0.5f, 0.5f }, 5).ToList();
                                    if (hits.Count > 5) throw new Exception("too many");
                                }
                                else
                                {
                                    using var reader = d.Execute(query);
                                    while (reader.Read()) { if (query.Contains("dump") && reader.Current["pageID"].AsInt32 == 0 && reader.Current["pageType"].AsString != "Header") throw new Exception("bad page " + reader.Current); }
                                }
                                counts.AddOrUpdate(query, 1, (_, o) => o + 1);
                            }
                            catch (Exception e) { Note(query, e); }
                            Thread.Sleep(2);
                        }
                    }));
                }
                threads.ForEach(t => t.Start()); threads.ForEach(t => t.Join());
            }
            foreach (var c in counts.OrderBy(x => x.Key)) _out.WriteLine(c.Key + " = " + c.Value);
            foreach (var e in errors) _out.WriteLine(e.Value.n + " x " + e.Key + "\n" + e.Value.first.Replace(" at ", " @@ "));
            using (var again = new LiteDatabase(file.Filename))
            {
                for (var c = 0; c < 4; c++)
                {
                    var rows = again.GetCollection("c" + c).FindAll().ToList();
                    rows.Select(x => x["_id"].AsInt32).Distinct().Count().Should().Be(rows.Count);
                }
                using var dump = again.Execute("SELECT $ FROM $dump");
                while (dump.Read()) { }
            }
            errors.Should().BeEmpty();
        }
    }
}
