using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using LiteDB.Engine;
using LiteDB.Vector;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Engine
{
    public class ReviewC3_More_Tests
    {
        private readonly ITestOutputHelper _out;
        public ReviewC3_More_Tests(ITestOutputHelper o) => _out = o;

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void E_vector_delete_ahead(bool limit)
        {
            using var file = new TempFile(); using var db = new LiteDatabase(file.Filename);
            var rows = db.GetCollection("rows");
            rows.Insert(Enumerable.Range(1, 40).Select(i => new BsonDocument { ["_id"] = i, ["v"] = new BsonVector(new[] { (float)i, 1f }) }));
            rows.EnsureIndex("v", "$.v", new VectorIndexOptions(2, VectorDistanceMetric.Euclidean));
            db.BeginTrans(); rows.Update(new BsonDocument { ["_id"] = 40, ["v"] = new BsonVector(new[] { 40f, 1f }) });
            var got = new List<int>(); var gone = new HashSet<int>(); var bad = 0;
            var q = limit ? rows.Query().TopKNear("v", new[] { 0f, 1f }, 20) : rows.Query().WhereNear("v", new[] { 0f, 1f }, 30);
            foreach (var d in q.ToEnumerable())
            {
                var id = d["_id"].AsInt32; got.Add(id); if (gone.Contains(id)) bad++;
                if (rows.Delete(id + 1)) gone.Add(id + 1);
            }
            db.Commit();
            _out.WriteLine($"limit={limit} got {string.Join(",", got)} deleted-but-returned {bad}");
            Assert.Equal(0, bad);
        }

        [Theory]
        [InlineData("direct")]
        [InlineData("shared")]
        [InlineData("shared;shared one file=false")]
        public void F_interrupts_leave_nothing(string mode)
        {
            using var file = new TempFile(); using var db = new LiteDatabase($"filename={file.Filename};connection={mode}");
            db.Timeout = TimeSpan.FromSeconds(5);
            for (var c = 0; c < 3; c++) db.GetCollection("c" + c).Insert(Enumerable.Range(1, 200).Select(i => new BsonDocument { ["_id"] = i, ["n"] = 0 }));
            var stop = false; var expected = new int[3]; var unknown = new int[3]; var other = new List<string>(); var commits = 0; var interrupts = 0;
            var threads = Enumerable.Range(0, 3).Select(c => new Thread(() =>
            {
                var r = new Random(c);
                while (!Volatile.Read(ref stop))
                {
                    ILiteTransaction tx = null; var committing = false;
                    try
                    {
                        tx = db.BeginTransaction(); var col = tx.GetCollection("c" + c);
                        for (var k = 0; k < 3; k++) { var id = r.Next(1, 201); var d = col.FindById(id); d["n"] = d["n"].AsInt32 + 1; col.Update(d); }
                        foreach (var d in col.Query().Where("n >= 0").Limit(20).ToEnumerable()) if (r.Next(9) == 0) break;
                        if (r.Next(4) == 0) { tx.Rollback(); continue; }
                        committing = true; tx.Commit(); committing = false; expected[c] += 3; commits++;
                    }
                    catch (Exception e)
                    {
                        if (committing) unknown[c]++;
                        var b = e.GetBaseException(); if (!(b is ThreadInterruptedException)) lock (other) other.Add((committing ? "commit " : "") + e.GetType().Name + ": " + e.Message);
                    }
                    finally { for (var i = 0; i < 5; i++) try { tx?.Dispose(); break; } catch (ThreadInterruptedException) { } catch (Exception e) { lock (other) other.Add("dispose " + e.GetType().Name + ": " + e.Message); break; } }
                }
                for (var i = 0; i < 3; i++) try { Thread.Sleep(1); } catch (ThreadInterruptedException) { }
            }) { IsBackground = true }).ToArray();
            foreach (var t in threads) t.Start();
            var rnd = new Random(9); var until = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < until) { Thread.Sleep(rnd.Next(0, 3)); threads[rnd.Next(3)].Interrupt(); interrupts++; }
            stop = true; var joined = threads.All(t => t.Join(15000));
            foreach (var g in other.GroupBy(x => x)) _out.WriteLine($"{g.Count()} x {g.Key}");
            Assert.True(joined, "a thread hangs");
            var after = Record.Exception(() => { for (var c = 0; c < 3; c++) db.GetCollection("c" + c).Insert(new BsonDocument { ["_id"] = 1000, ["n"] = 0 }); });
            var sums = Enumerable.Range(0, 3).Select(c => db.GetCollection("c" + c).FindAll().Sum(d => d["n"].AsInt32)).ToArray();
            _out.WriteLine($"{mode}: commits {commits}, interrupts {interrupts}, sums {string.Join("/", sums)}, expected {string.Join("/", expected)}, unknown {string.Join("/", unknown)}, after {after?.Message}");
            Assert.Null(after);
            for (var c = 0; c < 3; c++) Assert.InRange(sums[c], expected[c], expected[c] + 3 * unknown[c]);
            if (mode == "direct") { var e = (LiteEngine)typeof(LiteDatabase).GetField("_engine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(db); Assert.Empty(e.GetMonitor().GetTransactionsSnapshot()); }
        }
    }
}
