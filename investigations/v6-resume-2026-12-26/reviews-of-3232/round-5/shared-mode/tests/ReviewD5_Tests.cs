using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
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
    public class ReviewD5_Tests
    {
        private readonly ITestOutputHelper _out;
        public ReviewD5_Tests(ITestOutputHelper o) => _out = o;
        static BsonDocument Row(int id) => new BsonDocument { ["_id"] = id, ["t"] = new string('x', 500) };

        // Rebuild waits for an idle transaction; Dispose must refuse it (D-38 g).
        [Theory]
        [InlineData("direct", "ordinary")] // control
        [InlineData("direct", "handle")]
        [InlineData("shared", "ordinary")]
        [InlineData("shared", "handle")]
        public void A_idle_owner(string mode, string kind)
        {
            using var file = new TempFile();
            var db = new LiteDatabase("connection=" + mode + ";filename=" + file.Filename);
            db.Timeout = TimeSpan.FromSeconds(20);
            db.GetCollection("a").Insert(Row(1));
            using var ready = new ManualResetEventSlim(); using var end = new ManualResetEventSlim();
            var idle = new Thread(() =>
            {
                if (kind == "handle") db.BeginTransaction().GetCollection("a").Insert(Row(2));
                else { db.BeginTrans(); db.GetCollection("a").Insert(Row(2)); }
                ready.Set(); end.Wait();
            });
            idle.Start(); ready.Wait();
            Exception error = null;
            var r = new Thread(() => error = Record.Exception(() => db.Rebuild()));
            r.Start(); Thread.Sleep(400);
            var clock = Stopwatch.StartNew();
            var de = Record.Exception(() => db.Dispose());
            var waited = clock.Elapsed;
            r.Join(); end.Set(); idle.Join();
            var backup = Directory.GetFiles(Path.GetDirectoryName(file.Filename), Path.GetFileNameWithoutExtension(file.Filename) + "-backup*");
            _out.WriteLine($"{mode} {kind}: dispose {waited.TotalMilliseconds:F0} ms {de?.Message}; rebuild={(error == null ? "RAN" : error.GetType().Name + " " + error.Message)}; backups={backup.Length}");
            using (var again = new LiteDatabase(file.Filename)) again.GetCollection("a").Count().Should().Be(1);
            foreach (var b in backup) File.Delete(b);
            error.Should().NotBeNull();
        }

        // The input of a handle's call waits for another thread that reads the same database.
        [Theory]
        [InlineData("direct", false, true)] // control
        [InlineData("direct", true, true)]
        [InlineData("direct", true, false)] // control: an ordinary call instead of a handle's
        [InlineData("shared", false, true)]
        [InlineData("shared", true, true)]
        public void B_input_waits_for_reader(string mode, bool rebuild, bool handle)
        {
            using var file = new TempFile();
            var db = new LiteDatabase("connection=" + mode + ";filename=" + file.Filename);
            db.Timeout = TimeSpan.FromSeconds(15);
            db.GetCollection("a").Insert(Row(1));
            db.GetCollection("b").Insert(Row(1));
            using var inside = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
            Exception produced = null, called = null, rebuilt = null;
            IEnumerable<BsonDocument> Input()
            {
                yield return Row(2);
                inside.Set(); go.Wait();
                var producer = new Thread(() => produced = Record.Exception(() => db.GetCollection("b").FindById(1)));
                producer.Start(); producer.Join();
                yield return Row(3);
            }
            var call = new Thread(() => called = Record.Exception(() =>
            {
                if (!handle) { db.GetCollection("a").Insert(Input()); return; }
                using var t = db.BeginTransaction();
                t.GetCollection("a").Insert(Input());
                t.Commit();
            }));
            call.Start(); inside.Wait();
            Thread r = null; var rc = Stopwatch.StartNew(); var rt = TimeSpan.Zero;
            if (rebuild) { r = new Thread(() => { rebuilt = Record.Exception(() => db.Rebuild()); rt = rc.Elapsed; }); r.Start(); Thread.Sleep(400); }
            go.Set(); Thread.Sleep(400);
            var clock = Stopwatch.StartNew();
            var de = Record.Exception(() => db.Dispose());
            var waited = clock.Elapsed;
            var other = Record.Exception(() => { using var s = new LiteDatabase("connection=" + (mode == "direct" ? "shared" : "direct") + ";filename=" + file.Filename); s.GetCollection("a").Count(); });
            r?.Join(); call.Join();
            _out.WriteLine($"{mode} rebuild={rebuild} handle={handle}: dispose {waited.TotalMilliseconds:F0} ms {de?.Message}; rebuild {rt.TotalMilliseconds:F0} ms {rebuilt?.Message}; reader={produced?.Message}; call={called?.Message}; next open={other?.Message}");
            waited.Should().BeLessThan(TimeSpan.FromSeconds(4));
        }

        // The refusal stays on the core; the next database of the file rebuilds and waits all the same.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void C_next_facade(bool stale)
        {
            using var file = new TempFile();
            using var a = new LiteEngine(new EngineSettings { Filename = file.Filename });
            a.Pragma("TIMEOUT", 5);
            a.Insert("a", new[] { Row(1) }, BsonAutoId.Int32);
            object Field(string n) => typeof(LiteEngine).GetField(n, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(a);
            if (stale)
            {
                using var ready = new ManualResetEventSlim(); using var end = new ManualResetEventSlim();
                var t = new Thread(() => { a.BeginTrans(); ready.Set(); end.Wait(); a.Rollback(); });
                t.Start(); ready.Wait();
                Exception e = null;
                var r = new Thread(() => e = Record.Exception(() => a.Rebuild(null)));
                r.Start(); Thread.Sleep(200);
                ((DirectProcessHost)Field("_host")).BeginDispose((DirectFacadeLifetime)Field("_lifetime"));
                r.Join(); end.Set(); t.Join();
                e.Should().BeOfType<LiteException>();
            }
            using var b = new LiteEngine(new EngineSettings { Filename = file.Filename });
            a.Dispose();
            using var ready2 = new ManualResetEventSlim();
            var t2 = new Thread(() => { b.BeginTrans(); ready2.Set(); Thread.Sleep(500); b.Rollback(); });
            t2.Start(); ready2.Wait();
            b.Rebuild(null);
            b.Checkpoint();
            t2.Join();
        }

        // Databases of one file come and go beside Rebuild, Checkpoint, writes: a live one never says it is disposed.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void D_come_and_go(int seed)
        {
            using var file = new TempFile();
            using (var db = new LiteDatabase(file.Filename)) { db.Timeout = TimeSpan.FromSeconds(8); db.GetCollection("a").Insert(Row(1)); }
            var wrong = new ConcurrentQueue<string>(); var tally = new ConcurrentDictionary<string, int>(); var confirmed = 0; var next = 10; var slow = 0L;
            var total = Stopwatch.StartNew();
            var threads = Enumerable.Range(0, 4).Select(n => new Thread(() =>
            {
                var random = new Random(seed * 100 + n);
                while (total.Elapsed.TotalSeconds < 20)
                {
                    LiteDatabase db;
                    try { db = new LiteDatabase(file.Filename); }
                    catch (InvalidOperationException e) { tally.AddOrUpdate("open " + e.Message, 1, (_, o) => o + 1); continue; }
                    catch (Exception e) { wrong.Enqueue("open " + e); return; }
                    var disposing = 0;
                    var helper = new Thread(() =>
                    {
                        for (var k = 0; k < 6; k++)
                        {
                            var what = random.Next(4);
                            try
                            {
                                if (what == 0) db.Rebuild(); else if (what == 1) db.Checkpoint();
                                else { db.GetCollection("a").Insert(Row(Interlocked.Increment(ref next))); Interlocked.Increment(ref confirmed); }
                                tally.AddOrUpdate("ok " + what, 1, (_, o) => o + 1);
                            }
                            catch (Exception e)
                            {
                                var gone = Volatile.Read(ref disposing) != 0;
                                tally.AddOrUpdate(what + " " + e.Message, 1, (_, o) => o + 1);
                                if (!gone && e is LiteException { ErrorCode: LiteException.ENGINE_DISPOSED }) wrong.Enqueue("live: " + what + " " + e.Message);
                                if (!(e is LiteException) && !(e is InvalidOperationException)) wrong.Enqueue(e.ToString());
                                if (gone) return;
                            }
                        }
                    });
                    helper.Start();
                    Thread.Sleep(random.Next(12));
                    try { db.GetCollection("a").Count(); } catch (Exception e) { if (e.Message.Contains("disposed") && !e.Message.Contains("while")) wrong.Enqueue("live count " + e.Message); }
                    Volatile.Write(ref disposing, 1);
                    var c = Stopwatch.StartNew();
                    try { db.Dispose(); } catch (Exception e) { wrong.Enqueue("dispose " + e); }
                    if (c.ElapsedMilliseconds > Interlocked.Read(ref slow)) Interlocked.Exchange(ref slow, c.ElapsedMilliseconds);
                    helper.Join();
                    foreach (var b in Directory.GetFiles(Path.GetDirectoryName(file.Filename), Path.GetFileNameWithoutExtension(file.Filename) + "-backup*")) try { File.Delete(b); } catch { }
                }
            })).ToList();
            threads.ForEach(t => t.Start()); threads.ForEach(t => t.Join());
            foreach (var t in tally) _out.WriteLine(t.Value + " x " + t.Key);
            using var again = new LiteDatabase(file.Filename);
            var count = again.GetCollection("a").Count();
            _out.WriteLine($"confirmed {confirmed} count {count} longest dispose {slow} ms; wrong {wrong.Count} " + string.Join(" | ", wrong.Distinct().Take(5)));
            wrong.Should().BeEmpty();
            count.Should().BeGreaterThanOrEqualTo(confirmed + 1);
        }

        // A LiteDatabase on a raw engine with an open handle; the engine's own user has half a transaction.
        [Theory]
        [InlineData(true)]
        [InlineData(false)] // control
        public void E_half_transaction_raw_engine(bool rebuild)
        {
            using var file = new TempFile();
            var engine = new LiteEngine(new EngineSettings { Filename = file.Filename });
            var db = new LiteDatabase(engine);
            db.Timeout = TimeSpan.FromSeconds(10);
            engine.Insert("a", new[] { Row(1) }, BsonAutoId.Int32);
            db.BeginTransaction().GetCollection("h").Insert(Row(1));
            using var begun = new ManualResetEventSlim(); using var go = new ManualResetEventSlim(); using var done = new ManualResetEventSlim();
            Exception second = null; object commit = null;
            var t1 = new Thread(() =>
            {
                engine.BeginTrans(); engine.Insert("a", new[] { Row(1000) }, BsonAutoId.Int32); begun.Set(); go.Wait();
                second = Record.Exception(() => { engine.Insert("a", new[] { Row(1001) }, BsonAutoId.Int32); });
                var e = Record.Exception(() => commit = engine.Commit()); if (e != null) commit = e.Message;
                done.Set();
            });
            t1.Start(); begun.Wait();
            Thread r = null; Exception re = null;
            try
            {
                if (rebuild)
                {
                    DirectProcessHost.BeforeMaintenanceRelease = f => { if (Path.GetFileName(f) != Path.GetFileName(file.Filename)) return; go.Set(); done.Wait(5000); };
                    r = new Thread(() => re = Record.Exception(() => engine.Rebuild(null))); r.Start(); Thread.Sleep(300);
                }
                db.Dispose(); go.Set(); r?.Join(); t1.Join();
            }
            finally { DirectProcessHost.BeforeMaintenanceRelease = null; }
            using var again = new LiteDatabase(file.Filename);
            var one = again.GetCollection("a").FindById(1000) != null; var two = again.GetCollection("a").FindById(1001) != null;
            _out.WriteLine($"rebuild={rebuild}: 1000={one} 1001={two} second={second?.Message} commit={commit} rebuild={re?.Message ?? "ran"}");
            two.Should().Be(one);
        }

        // Interrupts of the Rebuild, the disposer and both at the same moment.
        [Fact]
        public void F_interrupts()
        {
            var tally = new Dictionary<string, int>(); var random = new Random(3); var slow = 0L;
            for (var round = 0; round < 200; round++)
            {
                using var file = new TempFile();
                var db = new LiteDatabase(file.Filename); db.Timeout = TimeSpan.FromSeconds(10);
                db.GetCollection("a").Insert(Row(1));
                using var ready = new ManualResetEventSlim(); using var end = new ManualResetEventSlim();
                var idle = new Thread(() => { db.BeginTrans(); db.GetCollection("a").Insert(Row(2)); ready.Set(); end.Wait(); });
                idle.Start(); ready.Wait();
                Exception re = null, de = null; var kept = false; var spin = random.Next(4000);
                var r = new Thread(() => re = Record.Exception(() => db.Rebuild()));
                var d = new Thread(() => { Thread.SpinWait(spin); var c = Stopwatch.StartNew(); de = Record.Exception(() => db.Dispose()); slow = Math.Max(slow, c.ElapsedMilliseconds); try { Thread.Sleep(0); Thread.Sleep(1); } catch (ThreadInterruptedException) { kept = true; } });
                r.Start(); Thread.Sleep(random.Next(3)); d.Start();
                var who = round % 3; Thread.SpinWait(random.Next(6000));
                if (who != 0) r.Interrupt(); if (who != 1) d.Interrupt();
                r.Join(); d.Join(); end.Set(); idle.Join();
                de.Should().BeNull();
                var key = who + " " + (re?.GetType().Name + " " + re?.Message) + " kept=" + kept; tally.TryGetValue(key, out var o); tally[key] = o + 1;
                using (var again = new LiteDatabase("connection=shared;shared linger=0;filename=" + file.Filename)) again.GetCollection("a").Count().Should().Be(1);
                Directory.GetFiles(Path.GetDirectoryName(file.Filename), Path.GetFileNameWithoutExtension(file.Filename) + "-*").Where(f => f.Contains("temp") || f.Contains("backup") || f.Contains("rebuild")).Should().BeEmpty();
            }
            foreach (var t in tally) _out.WriteLine(t.Value + " x " + t.Key);
            _out.WriteLine("longest dispose " + slow);
            slow.Should().BeLessThan(4000);
        }
    }
}
