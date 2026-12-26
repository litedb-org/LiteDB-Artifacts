using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FluentAssertions;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Engine
{
    [Collection("DirectProcessHost")]
    public class R7B_Tests
    {
        private readonly ITestOutputHelper _out;
        public R7B_Tests(ITestOutputHelper o) => _out = o;
        private const int Limit = 8000;
        private static string NewFile() { var d = Path.Combine(Path.GetTempPath(), "r7b-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return Path.Combine(d, "data.db"); }
        private static BsonDocument Row(int id, int size = 500) => new BsonDocument { ["_id"] = id, ["payload"] = new string('x', size) };
        private static Thread Start(Action a) { var t = new Thread(() => a()) { IsBackground = true }; t.Start(); return t; }
        private static bool Blocked(Thread t) => SpinWait.SpinUntil(() => (t.ThreadState & ThreadState.WaitSleepJoin) != 0, 4000);

        // a later Dispose, in a log stream callback of a reader, beside the checkpoint whose callback disposed first
        [Theory] [InlineData("length")] [InlineData("write")] [InlineData("read")] [InlineData("flush")]
        public void S4_reader_callback_dispose_after_nested(string at)
        {
          for (var round = 0; round < 25; round++) {
            var log = new CbStream();
            var engine = new LiteEngine(new EngineSettings { Filename = NewFile(), LogStream = log, CacheSize = 1 });
            engine.Pragma(Pragmas.CHECKPOINT, 0);
            engine.Insert("rows", Enumerable.Range(1, 400).Select(i => Row(i, 6000)), BsonAutoId.Int32);
            using var go = new ManualResetEventSlim();
            using var ready = new ManualResetEventSlim();
            Thread checkpoint = null, reader = null; Exception re = null, ce = null;
            var nested = false; var second = 0; var returned = false;
            reader = Start(() => re = Record.Exception(() =>
            {
                using var r = engine.Query("rows", new Query()); r.Read(); ready.Set(); if (at == "length") go.Wait();
                while (r.Read()) { }
            }));
            ready.Wait(Limit).Should().BeTrue();
            log.Callback = op =>
            {
                if (Thread.CurrentThread == checkpoint && !nested && op == at)
                {
                    nested = true; go.Set(); Thread.Sleep(300); engine.Dispose();
                }
                else if (Thread.CurrentThread == reader && nested && second++ == 0) { engine.Dispose(); returned = true; }
            };
            checkpoint = new Thread(() => ce = Record.Exception(() => engine.Checkpoint())) { IsBackground = true };
            checkpoint.Start();
            var c = checkpoint.Join(Limit); var d = reader.Join(Limit);
            _out.WriteLine($"nested={nested} second={second} returned={returned} checkpointEnded={c} readerEnded={d} ce={ce?.Message} re={re?.Message}");
            (c && d).Should().BeTrue();
            engine.Dispose();
          }
        }

        // Dispose in an insert's callback while another thread is in Checkpoint/Rebuild
        [Theory] [InlineData(false)] [InlineData(true)]
        public void S12_insert_callback_dispose_beside_maintenance(bool rebuild)
        {
            var log = new CbStream();
            var engine = new LiteEngine(new EngineSettings { Filename = NewFile(), LogStream = log });
            engine.Pragma(Pragmas.CHECKPOINT, 0);
            engine.Insert("rows", new[] { Row(1) }, BsonAutoId.Int32);
            Thread insert = null, m = null; Exception ie = null, me = null; var done = false;
            log.Callback = op =>
            {
                if (Thread.CurrentThread != insert || done) return;
                done = true;
                m = Start(() => me = Record.Exception(() => { if (rebuild) engine.Rebuild(); else engine.Checkpoint(); }));
                Thread.Sleep(500);
                engine.Dispose();
            };
            insert = new Thread(() => ie = Record.Exception(() => engine.Insert("rows", new[] { Row(2) }, BsonAutoId.Int32))) { IsBackground = true };
            insert.Start();
            var i = insert.Join(Limit); var j = m.Join(Limit);
            _out.WriteLine($"insertEnded={i} maintEnded={j} ie={ie} me={me}");
            (i && j).Should().BeTrue();
        }

        // Two disposes, one of them in the insert's callback, at every operation of the insert
        [Theory]
        [InlineData(false, null, true)] [InlineData(true, null, true)] [InlineData(false, "pw", true)] [InlineData(true, "pw", true)]
        [InlineData(false, null, false)]
        public void T3_two_disposes(bool host, string password, bool ownLog)
        {
            var results = new List<string>(); var bad = 0;
            for (var n = 0; n < 60; n++)
            foreach (var auto in new[] { false, true })
            {
                var log = new CbStream(); var data = new CbStream(); var file = NewFile();
                EngineSettings S() => host ? new EngineSettings { Filename = file, LogStream = log, Password = password }
                    : new EngineSettings { DataStream = data, LogStream = ownLog ? log : null, Password = password };
                var engine = new LiteEngine(S());
                engine.Pragma(Pragmas.CHECKPOINT, auto ? 1 : 0);
                engine.Insert("rows", new[] { Row(1) }, BsonAutoId.Int32);
                Thread insert = null, other = null; Exception ie = null, oe = null, de = null; var ops = 0; var fired = "";
                Action<string> cb = op =>
                {
                    if (Thread.CurrentThread != insert || ops++ != n) return;
                    fired = op;
                    other = Start(() => oe = Record.Exception(engine.Dispose));
                    Blocked(other); Thread.Sleep(15);
                    de = Record.Exception(engine.Dispose);
                };
                log.Callback = cb; data.Callback = cb;
                insert = new Thread(() => ie = Record.Exception(() => engine.Insert("rows", new[] { Row(2) }, BsonAutoId.Int32))) { IsBackground = true };
                insert.Start();
                var a = insert.Join(Limit); var b = other?.Join(Limit) ?? true;
                log.Callback = data.Callback = null;
                if (other == null) { engine.Dispose(); continue; }
                string count = "?";
                if (a && b)
                {
                    try { using var cold = new LiteEngine(S()); using var r = cold.Query("rows", new Query()); var c = 0; while (r.Read()) c++; count = c.ToString(); }
                    catch (Exception e) { count = e.Message; }
                }
                var ok = a && b && (ie == null ? count == "2" : count == "1" || count == "2") && oe == null && de == null;
                if (!ok) bad++;
                var line = $"n={n} auto={auto} op={fired} ended={a}/{b} insert={ie?.GetType().Name}:{(ie as LiteException)?.ErrorCode}:{ie?.Message} other={oe?.Message} nested={de?.Message} rows={count} ok={ok}";
                results.Add(line); _out.WriteLine(line);
                if (!(a && b)) break;
            }
            results.Should().NotBeEmpty();
            bad.Should().Be(0);
        }
    
        // the checkpoint's callback disposes while a handle call waits for the log stream
        [Theory] [InlineData(true)] [InlineData(false)]
        public void S25_handle_call_waits(bool twoDisposers)
        {
            var log = new CbStream();
            var engine = new LiteEngine(new EngineSettings { Filename = NewFile(), LogStream = log, CacheSize = 1 });
            engine.Pragma(Pragmas.CHECKPOINT, 0);
            engine.Insert("rows", Enumerable.Range(1, 400).Select(i => Row(i, 6000)), BsonAutoId.Int32);
            var db = new LiteDatabase(engine);
            using var go = new ManualResetEventSlim(); using var ready = new ManualResetEventSlim();
            Thread cp = null, h, other = null; Exception he = null, ce = null; var nested = false;
            h = Start(() => he = Record.Exception(() =>
            {
                var tx = db.BeginTransaction(); var col = tx.GetCollection("rows"); col.FindById(1); ready.Set(); go.Wait();
                for (var i = 1; i <= 400; i++) col.FindById(i);
            }));
            ready.Wait(Limit).Should().BeTrue();
            log.Callback = op =>
            {
                if (Thread.CurrentThread != cp || nested) return;
                nested = true; go.Set(); Thread.Sleep(300);
                if (twoDisposers) { other = Start(engine.Dispose); Thread.Sleep(300); }
                engine.Dispose();
            };
            cp = new Thread(() => ce = Record.Exception(() => engine.Checkpoint())) { IsBackground = true }; cp.Start();
            var a = cp.Join(Limit); var b = h.Join(Limit); var c = other?.Join(Limit) ?? true;
            _out.WriteLine($"nested={nested} checkpoint={a} handle={b} other={c} he={he?.Message} ce={ce?.Message}");
            nested.Should().BeTrue();
            (a && b && c).Should().BeTrue();
        }

        // the elected Dispose fails in the rollback of an idle handle after the nested one left
        [Fact]
        public void T5_elected_fails()
        {
            var log = new CbStream(); var file = NewFile();
            var engine = new LiteEngine(new EngineSettings { Filename = file, LogStream = log, CacheSize = 1 });
            engine.Pragma(Pragmas.CHECKPOINT, 0);
            engine.Insert("rows", new[] { Row(1) }, BsonAutoId.Int32);
            var db = new LiteDatabase(engine);
            var tx = db.BeginTransaction(); tx.GetCollection("big").Insert(Enumerable.Range(1, 9000).Select(i => Row(i, 6000)));
            Thread insert = null, other = null; Exception ie = null, oe = null, ne = null; var fired = false;
            log.Callback = op =>
            {
                if (Thread.CurrentThread == other && op == "write") throw new IOException("injected");
                if (Thread.CurrentThread != insert || fired || op != "write") return;
                fired = true; other = new Thread(() => oe = Record.Exception(engine.Dispose)) { IsBackground = true }; other.Start(); Thread.Sleep(500);
                ne = Record.Exception(engine.Dispose);
            };
            insert = new Thread(() => ie = Record.Exception(() => engine.Insert("rows", new[] { Row(2) }, BsonAutoId.Int32))) { IsBackground = true }; insert.Start();
            var a = insert.Join(Limit); var b = other?.Join(Limit);
            string Free() { try { using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return "free"; } catch (Exception e) { return e.Message; } }
            _out.WriteLine($"T5 fired={fired} insertEnded={a} otherEnded={b} ie={ie?.Message} other={oe?.GetType().Name}:{oe?.Message} nested={ne?.Message} file={Free()}");
            if (a && b == true) { var again = Record.Exception(engine.Dispose); _out.WriteLine($"T5 again={again?.Message} file={Free()}"); }
        }

        private sealed class CbStream : MemoryStream
        {
            internal volatile Action<string> Callback;
            [ThreadStatic] static bool _in;
            private void Call(string op) { if (_in) return; _in = true; try { Callback?.Invoke(op); } finally { _in = false; } }
            public override long Length { get { Call("length"); return base.Length; } }
            public override void Flush() { Call("flush"); base.Flush(); }
            public override int Read(byte[] b, int o, int c) { Call("read"); return base.Read(b, o, c); }
            public override void Write(byte[] b, int o, int c) { Call("write"); base.Write(b, o, c); }
            public override void SetLength(long v) { Call("setlength"); base.SetLength(v); }
        }
    }
}
