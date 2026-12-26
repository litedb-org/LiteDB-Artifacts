using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using LiteDB.Tests;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Internals
{
    [Collection("DirectProcessHost")]
    public class RevD4_Tests
    {
        private readonly ITestOutputHelper _output;
        public RevD4_Tests(ITestOutputHelper output) => _output = output;

        // Pairs of rows are saved in one transaction: a half pair, or a lost confirmed one, is damage.
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void Dispose_beside_everything(bool shared, bool sibling)
        {
            var worst = TimeSpan.Zero; var rebuilt = 0; var refused = 0; var other = new ConcurrentDictionary<string, int>();
            for (var seed = 0; seed < 60; seed++)
            {
                var random = new Random(seed);
                using var file = new TempFile();
                var text = (shared ? "connection=shared;" : "") + "filename=" + file.Filename;
                var db = new LiteDatabase(text);
                db.Timeout = TimeSpan.FromSeconds(20);
                db.GetCollection("a").Insert(new BsonDocument { ["_id"] = 0 });
                var second = sibling ? new LiteDatabase(text) : null;
                var saved = new ConcurrentBag<int>();
                var ids = 1;
                var threads = new List<Thread>();
                void Run(Action action)
                {
                    var thread = new Thread(() =>
                    {
                        for (var i = 0; i < 200; i++)
                        {
                            try { action(); }
                            catch (Exception ex)
                            {
                                other.AddOrUpdate(ex.GetType().Name + ": " + ex.Message.Substring(0, Math.Min(70, ex.Message.Length)), 1, (_, n) => n + 1);
                                if (ex is ObjectDisposedException || ex is LiteException { ErrorCode: LiteException.ENGINE_DISPOSED }) return;
                            }
                        }
                    }) { IsBackground = true };
                    threads.Add(thread);
                    thread.Start();
                }
                void Pair(Action<int> insert, Action commit)
                {
                    var id = Interlocked.Add(ref ids, 2);
                    insert(id); Thread.Sleep(random.Next(3)); insert(id + 1); commit(); saved.Add(id);
                }
                Run(() => { using var t = db.BeginTransaction(); Pair(id => t.GetCollection("a").Insert(new BsonDocument { ["_id"] = id }), () => t.Commit()); });
                Run(() => { db.BeginTrans(); try { Pair(id => db.GetCollection("a").Insert(new BsonDocument { ["_id"] = id }), () => db.Commit()); } catch { try { db.Rollback(); } catch { } throw; } });
                Run(() => { db.Rebuild(); Interlocked.Increment(ref rebuilt); });
                Run(() => { db.Checkpoint(); Thread.Sleep(1); });
                Thread.Sleep(random.Next(60));
                var clock = Stopwatch.StartNew();
                var disposers = Enumerable.Range(0, 2).Select(_ => new Thread(() => { db.Dispose(); db.Dispose(); }) { IsBackground = true }).ToList();
                disposers.ForEach(t => t.Start());
                foreach (var t in disposers.Concat(threads)) Assert.True(t.Join(15000), "hangs, seed " + seed);
                if (clock.Elapsed > worst) worst = clock.Elapsed;
                if (second != null)
                {
                    second.Rebuild(); // the last facade: must work, whatever the Dispose refused
                    second.Dispose();
                }
                using var again = new LiteDatabase("filename=" + file.Filename);
                var rows = new HashSet<int>(again.GetCollection("a").FindAll().Select(d => d["_id"].AsInt32));
                foreach (var id in saved) Assert.True(rows.Contains(id) && rows.Contains(id + 1), "lost " + id + " seed " + seed);
                foreach (var id in rows.Where(id => id > 0)) Assert.True(rows.Contains(((id - 3) ^ 1) + 3), "half pair " + id + " seed " + seed);
            }
            _output.WriteLine($"shared={shared} sibling={sibling} worst={worst.TotalMilliseconds} rebuilt={rebuilt}");
            foreach (var e in other.OrderByDescending(e => e.Value).Take(12)) _output.WriteLine("  " + e.Value + " x " + e.Key);
        }
    }
}
