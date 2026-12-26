using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Threading;
using FluentAssertions;
using LiteDB.Client.Direct;
using LiteDB.Engine;
using LiteDB.Tests;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Internals
{
    [Collection("DirectProcessHost")]
    public class ReviewD4_Dispose_Tests
    {
        private readonly ITestOutputHelper _out;
        public ReviewD4_Dispose_Tests(ITestOutputHelper o) => _out = o;
        static BsonDocument Row(int id) => new BsonDocument { ["_id"] = id, ["t"] = new string('x', 500) };

        // Half of an explicit transaction is saved. hold: use the hook to keep the window open; otherwise free running.
        [Theory]
        [InlineData(true)]   // Dispose beside Rebuild
        [InlineData(false)]  // control: Dispose without Rebuild
        public void A_half_transaction(bool rebuild)
        {
            using var file = new TempFile();
            var db = new LiteDatabase("filename=" + file.Filename);
            db.Timeout = TimeSpan.FromSeconds(20);
            for (var i = 1; i <= 300; i++) db.GetCollection("a").Insert(Row(i));
            using var begun = new ManualResetEventSlim();
            using var go = new ManualResetEventSlim();
            using var done = new ManualResetEventSlim();
            object commit = null; Exception second = null;
            var t1 = new Thread(() =>
            {
                db.BeginTrans();
                db.GetCollection("a").Insert(Row(1000));
                begun.Set();
                go.Wait();
                second = Record.Exception(() => { db.GetCollection("a").Insert(Row(1001)); });
                var e = Record.Exception(() => commit = db.Commit());
                if (e != null) commit = e.GetType().Name + ": " + e.Message;
                done.Set();
            });
            t1.Start();
            begun.Wait();
            Exception rebuildError = null;
            Thread t2 = null;
            try
            {
                if (rebuild)
                {
                    DirectProcessHost.BeforeMaintenanceRelease = f => { if (Path.GetFileName(f) != Path.GetFileName(file.Filename)) return; go.Set(); done.Wait(5000); };
                    t2 = new Thread(() => rebuildError = Record.Exception(() => db.Rebuild()));
                    t2.Start();
                    Thread.Sleep(300);
                }
                db.Dispose();
                go.Set();
                t2?.Join();
                t1.Join();
            }
            finally { DirectProcessHost.BeforeMaintenanceRelease = null; }
            using var again = new LiteDatabase(file.Filename);
            var has1000 = again.GetCollection("a").FindById(1000) != null;
            var has1001 = again.GetCollection("a").FindById(1001) != null;
            _out.WriteLine($"1000={has1000} 1001={has1001} second={second?.Message} commit={commit} rebuild={rebuildError?.Message}");
            has1001.Should().Be(has1000);
        }

        // The same on the engine. hook: the window is held open; otherwise it runs freely.
        [Theory]
        [InlineData(true, true)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, false, false)]
        public void E_half_transaction_engine(bool rebuild, bool hook, bool retry = true)
        {
            var half = 0; var falseCommits = 0; var rounds = hook ? 1 : retry ? 60 : 300; var random = new Random(1);
            for (var round = 0; round < rounds; round++)
            {
                using var file = new TempFile();
                var db = new LiteEngine(new EngineSettings { Filename = file.Filename });
                db.Insert("a", Enumerable.Range(1, 20).Select(Row), BsonAutoId.Int32);
                using var begun = new ManualResetEventSlim();
                using var go = new ManualResetEventSlim();
                using var done = new ManualResetEventSlim();
                var closed = false; var delay = random.NextDouble() * 20;
                Exception second = null; object commit = null;
                var t1 = new Thread(() =>
                {
                    db.BeginTrans();
                    db.Insert("a", new[] { Row(1000) }, BsonAutoId.Int32);
                    begun.Set();
                    go.Wait();
                    do second = Record.Exception(() => { db.Insert("a", new[] { Row(1001) }, BsonAutoId.Int32); });
                    while (retry && !hook && second != null && !Volatile.Read(ref closed));
                    var e = Record.Exception(() => commit = db.Commit());
                    if (e != null) commit = e.Message;
                    done.Set();
                });
                t1.Start(); begun.Wait();
                Thread t2 = null; Exception re = null;
                try
                {
                    if (rebuild)
                    {
                        if (hook) DirectProcessHost.BeforeMaintenanceRelease = f => { _out.WriteLine("hook " + Path.GetFileName(f)); if (Path.GetFileName(f) != Path.GetFileName(file.Filename)) return; go.Set(); _out.WriteLine("t1 done " + done.Wait(5000)); };
                        t2 = new Thread(() => re = Record.Exception(() => db.Rebuild()));
                        t2.Start(); Thread.Sleep(hook ? 300 : 30);
                    }
                    if (!hook) new Thread(() => { Thread.SpinWait(1); if (retry) Thread.Sleep(3); else { var c = Stopwatch.StartNew(); while (c.Elapsed.TotalMilliseconds < delay) { } } go.Set(); }).Start();
                    db.Dispose();
                    Volatile.Write(ref closed, true);
                    go.Set(); t2?.Join(); t1.Join();
                }
                finally { DirectProcessHost.BeforeMaintenanceRelease = null; }
                using var again = new LiteDatabase(file.Filename);
                var has1000 = again.GetCollection("a").FindById(1000) != null;
                var has1001 = again.GetCollection("a").FindById(1001) != null;
                if (has1000 != has1001) half++;
                if (commit is false) falseCommits++;
                if (hook) _out.WriteLine(second?.GetType().Name ?? "second insert succeeded");
                if (hook) _out.WriteLine($"1000={has1000} 1001={has1001} second={second?.Message} commit={commit} rebuild={re?.Message}");
            }
            _out.WriteLine($"rounds={rounds} half={half} commit-returned-false={falseCommits}");
            half.Should().Be(0);
        }

        // Dispose from the lazy input of an own insert.
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)] // control
        [InlineData(true, true)]   // the call belongs to another thread, blocked in its input
        [InlineData(false, true)]  // control
        public void B_dispose_with_running_call(bool rebuild, bool otherThread)
        {
            using var file = new TempFile();
            var db = new LiteDatabase("filename=" + file.Filename);
            db.Timeout = TimeSpan.FromSeconds(8);
            db.GetCollection("a").Insert(Row(1));
            var waited = TimeSpan.Zero;
            Thread t2 = null;
            using var inside = new ManualResetEventSlim();
            using var go = new ManualResetEventSlim();
            void StartRebuild()
            {
                if (!rebuild) return;
                t2 = new Thread(() => Record.Exception(() => db.Rebuild()));
                t2.Start();
                Thread.Sleep(300);
            }
            void Dispose() { var c = Stopwatch.StartNew(); db.Dispose(); waited = c.Elapsed; }
            IEnumerable<BsonDocument> Input()
            {
                yield return Row(2);
                if (otherThread) { inside.Set(); go.Wait(); }
                else { StartRebuild(); Dispose(); }
                yield return Row(3);
            }
            Exception error = null;
            var t1 = new Thread(() => error = Record.Exception(() => db.GetCollection("a").Insert(Input())));
            t1.Start();
            if (otherThread) { inside.Wait(); StartRebuild(); Dispose(); go.Set(); }
            t1.Join(); t2?.Join();
            _out.WriteLine($"waited={waited} error={error?.Message}");
            waited.Should().BeLessThan(TimeSpan.FromSeconds(4));
        }

        // The rollback in Dispose cannot write.
        [Theory]
        [InlineData(true, 1)]
        [InlineData(true, 2)]
        [InlineData(true, 3)]
        [InlineData(false, 1)]
        public void C_rollback_fails_in_dispose(bool rebuild, int n)
        {
            using var file = new TempFile();
            var engine = new LiteEngine(new EngineSettings { Filename = file.Filename });
            var db = new LiteDatabase(engine);
            db.Timeout = TimeSpan.FromSeconds(8);
            for (var i = 1; i <= 300; i++) db.GetCollection("a").Insert(Row(i));
            using var begun = new ManualResetEventSlim();
            using var go = new ManualResetEventSlim();
            var t1 = new Thread(() =>
            {
                db.BeginTrans();
                for (var i = 1000; i < 1300; i++) db.GetCollection("a").Insert(Row(i));
                begun.Set(); go.Wait();
            });
            t1.Start(); begun.Wait();
            Thread t2 = null; Exception rebuildError = null;
            if (rebuild)
            {
                t2 = new Thread(() => rebuildError = Record.Exception(() => db.Rebuild()));
                t2.Start(); Thread.Sleep(300);
            }
            var fails = 0; engine.SimulateDiskWriteFail = _ => { fails++; throw new IOException("No space left on device"); };
            var error = Record.Exception(() => engine.Dispose());
            t2?.Join(); go.Set(); t1.Join();
            Exception again = null; var count = 0;
            again = Record.Exception(() => { using var d = new LiteDatabase(file.Filename); count = d.GetCollection("a").Count(); });
            _out.WriteLine($"fails={fails} dispose={error?.Message} rebuild={rebuildError?.Message} again={again} count={count}");
            var shared = Record.Exception(() => { using var d = new LiteDatabase("filename=" + file.Filename + ";connection=shared"); count = d.GetCollection("a").Count(); });
            _out.WriteLine($"shared={shared?.Message}");
            var second = Record.Exception(() => engine.Dispose());
            var shared2 = Record.Exception(() => { using var d = new LiteDatabase("filename=" + file.Filename + ";connection=shared"); count = d.GetCollection("a").Count(); });
            _out.WriteLine($"shared after second dispose={shared2?.Message}");
            var again2 = Record.Exception(() => { using var d = new LiteDatabase(file.Filename); count = d.GetCollection("a").Count(); });
            _out.WriteLine($"second dispose={second?.Message} again={again2?.Message} count={count}");
            again.Should().BeNull();
            shared.Should().BeNull();
            count.Should().Be(300);
        }

        // Rebuild and Dispose start at the same moment while a transaction is open.
        [Theory]
        [InlineData("rebuild")]
        [InlineData("checkpoint")]
        public void F_same_moment(string what)
        {
            var slow = 0; var refused = 0; var ok = 0; var other = new List<string>();
            for (var round = 0; round < 250 && slow == 0; round++)
            {
                using var file = new TempFile();
                var db = new LiteDatabase("filename=" + file.Filename);
                db.Timeout = TimeSpan.FromSeconds(5);
                db.GetCollection("a").Insert(Row(1));
                using var ready = new ManualResetEventSlim(); using var end = new ManualResetEventSlim();
                var idle = new Thread(() => { db.BeginTrans(); db.GetCollection("a").Insert(Row(2)); ready.Set(); end.Wait(); });
                idle.Start(); ready.Wait();
                using var barrier = new Barrier(2);
                Exception me = null;
                var m = new Thread(() => { barrier.SignalAndWait(); Thread.SpinWait(round % 50 * 20); me = Record.Exception(() => { if (what == "rebuild") db.Rebuild(); else db.Checkpoint(); }); });
                m.Start();
                barrier.SignalAndWait();
                Thread.SpinWait((round * 7) % 50 * 40);
                var clock = Stopwatch.StartNew();
                db.Dispose();
                if (clock.Elapsed.TotalSeconds > 3) slow++;
                m.Join(); end.Set(); idle.Join();
                if (me == null) ok++; else if (me.Message.Contains("disposed")) refused++; else other.Add(me.Message);
                using (var again = new LiteDatabase(file.Filename)) again.GetCollection("a").Count().Should().Be(1);
            }
            _out.WriteLine($"slow={slow} ok={ok} refused={refused} other={string.Join("|", other.Distinct())}");
            slow.Should().Be(0);
        }

        // What a commit answers is what the file holds, also beside Dispose and maintenance.
        [Theory]
        [InlineData("connection=direct", "rebuild", false)]
        [InlineData("connection=direct", "rebuild", true)]
        [InlineData("connection=direct", "checkpoint", true)]
        [InlineData("connection=direct", "none", false)]
        [InlineData("connection=shared", "rebuild", false)]
        [InlineData("connection=shared", "rebuild", true)]
        public void G_commit_answers(string mode, string what, bool handles)
        {
            var random = new Random(5); var wrong = new List<string>(); var tally = new Dictionary<string, int>(); var longest = 0.0;
            var total = Stopwatch.StartNew();
            for (var round = 0; round < 200 && total.Elapsed.TotalSeconds < 14; round++)
            {
                using var file = new TempFile();
                var text = "filename=" + file.Filename + ";" + mode;
                var db = new LiteDatabase(text);
                db.Timeout = TimeSpan.FromSeconds(6);
                db.GetCollection("a").Insert(Enumerable.Range(1, 50).Select(Row));
                var answers = new System.Collections.Concurrent.ConcurrentDictionary<int, string>();
                using var barrier = new Barrier(5);
                var threads = new List<Thread>();
                for (var n = 0; n < 3; n++)
                {
                    var id = 1000 * (n + 1); var pause = random.Next(3000); var col = "c" + n;
                    threads.Add(new Thread(() =>
                    {
                        barrier.SignalAndWait();
                        for (var k = 0; k < 200; k++)
                        {
                            var key = id + k * 2; var committing = false;
                            try
                            {
                                if (handles)
                                {
                                    using var t = db.BeginTransaction();
                                    t.GetCollection(col).Insert(Row(key)); Thread.SpinWait(pause); t.GetCollection(col).Insert(Row(key + 1));
                                    committing = true; t.Commit(); answers[key] = "yes";
                                }
                                else
                                {
                                    db.BeginTrans();
                                    db.GetCollection(col).Insert(Row(key)); Thread.SpinWait(pause); db.GetCollection(col).Insert(Row(key + 1));
                                    committing = true; answers[key] = db.Commit() ? "yes" : "false";
                                }
                            }
                            catch (Exception e)
                            {
                                answers[key] = (committing && e.Message.Contains("commit") ? "unknown " : "no ") + e.GetType().Name + " " + e.Message;
                                if (!e.Message.Contains("exclusive")) return;
                                try { if (!handles) db.Rollback(); } catch { }
                            }
                        }
                    }));
                }
                var d1 = random.Next(8); var d2 = random.Next(12);
                Exception me = null;
                threads.Add(new Thread(() => { barrier.SignalAndWait(); Thread.Sleep(d1); me = Record.Exception(() => { if (what == "rebuild") db.Rebuild(); else if (what == "checkpoint") db.Checkpoint(); }); }));
                threads.ForEach(t => t.Start());
                barrier.SignalAndWait(); Thread.Sleep(d2);
                var clock = Stopwatch.StartNew();
                var error = Record.Exception(() => db.Dispose());
                longest = Math.Max(longest, clock.Elapsed.TotalMilliseconds);
                threads.ForEach(t => t.Join());
                if (error != null) wrong.Add("dispose " + error.Message);
                void Tally(string x) { tally.TryGetValue(x, out var o); tally[x] = o + 1; }
                Tally(what + " " + (me?.Message ?? "ok"));
                using var again = new LiteDatabase(file.Filename);
                if (again.GetCollection("a").Count() != 50) wrong.Add("a");
                foreach (var a in answers)
                {
                    var col = again.GetCollection("c" + (a.Key / 1000 - 1));
                    var one = col.FindById(a.Key) != null; var two = col.FindById(a.Key + 1) != null;
                    Tally(a.Value);
                    if (one != two) wrong.Add($"half {a.Key}: {a.Value}");
                    if (a.Value == "yes" && !one) wrong.Add("lost " + a.Key);
                    if ((a.Value.StartsWith("no ") || a.Value == "false") && one) wrong.Add("saved in spite of " + a.Value);
                    if (a.Value == "false") wrong.Add("false");
                }
            }
            foreach (var t in tally) _out.WriteLine(t.Value + " x " + t.Key);
            _out.WriteLine($"longest dispose {longest:F0} ms; wrong {wrong.Count}: " + string.Join(" | ", wrong.Distinct().Take(8)));
            wrong.Should().BeEmpty();
        }

        // Dispose beside a waiting Checkpoint, and Dispose from several threads.
        [Theory]
        [InlineData("rebuild", 1)]
        [InlineData("rebuild", 4)]
        [InlineData("checkpoint", 1)]
        [InlineData("checkpoint", 4)]
        public void D_many(string what, int disposers)
        {
            for (var round = 0; round < 15; round++)
            {
                using var file = new TempFile();
                var db = new LiteDatabase("filename=" + file.Filename);
                db.Timeout = TimeSpan.FromSeconds(10);
                for (var i = 1; i <= 100; i++) db.GetCollection("a").Insert(Row(i));
                using var ready = new CountdownEvent(2);
                using var end = new ManualResetEventSlim();
                var idle = new Thread(() => { db.BeginTrans(); db.GetCollection("a").Insert(Row(1000)); ready.Signal(); end.Wait(); });
                var reader = new Thread(() => { var r = db.GetCollection("a").FindAll().GetEnumerator(); r.MoveNext(); ready.Signal(); end.Wait(); });
                idle.Start(); reader.Start(); ready.Wait();
                Exception me = null;
                var m = new Thread(() => me = Record.Exception(() => { if (what == "rebuild") db.Rebuild(); else db.Checkpoint(); }));
                m.Start();
                Thread.Sleep(round * 3);
                var clock = Stopwatch.StartNew();
                var errors = new Exception[disposers];
                var ts = Enumerable.Range(0, disposers).Select(n => new Thread(() => errors[n] = Record.Exception(() => db.Dispose()))).ToList();
                ts.ForEach(t => t.Start()); ts.ForEach(t => t.Join());
                var w = clock.Elapsed;
                m.Join(); end.Set(); idle.Join(); reader.Join();
                using (var again = new LiteDatabase(file.Filename)) again.GetCollection("a").Count().Should().Be(100);
                errors.Should().OnlyContain(e => e == null);
                w.Should().BeLessThan(TimeSpan.FromSeconds(4));
                if (round % 5 == 0) _out.WriteLine($"{w.TotalMilliseconds:F0} ms, {me?.GetType().Name} {me?.Message}");
            }
        }
    }
}
