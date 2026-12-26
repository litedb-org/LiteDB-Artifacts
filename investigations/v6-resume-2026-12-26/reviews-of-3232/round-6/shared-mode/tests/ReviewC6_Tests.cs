#if NET8_0_OR_GREATER
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Engine
{
    /// <summary>Review C6. A callback of a retained Read, whose nested call stopped the core, makes one more call.</summary>
    public class ReviewC6_Tests
    {
        private const int Limit = 12;
        private readonly Safe _output;
        public ReviewC6_Tests(ITestOutputHelper output) => _output = new Safe { Out = output };
        private sealed class Safe { public ITestOutputHelper Out; public void WriteLine(string s) { try { Out.WriteLine(s); } catch (InvalidOperationException) { } } }

        public enum Mode { One, Two, TwoPinned }

        private static BsonDocument Row(int id, int length) => new BsonDocument { ["_id"] = id, ["p"] = new string('x', length) };
        private static LiteEngine Core(SharedEngine e) =>
            (LiteEngine)typeof(SharedEngine).GetField("_engine", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(e);

        private static object Next(SharedEngine e, string next)
        {
            switch (next)
            {
                case "insert": return e.Insert("large", new[] { Row(1001, 10) }, BsonAutoId.Int32);
                case "lazy": return e.Insert("large", Enumerable.Range(1001, 1).Select(i => Row(i, 10)), BsonAutoId.Int32);
                case "forupdate": using (var r = e.Query("large", new Query { ForUpdate = true })) { r.Read(); return "read"; }
                case "query": using (var r = e.Query("large", new Query())) { r.Read(); return "read"; }
                case "pragma": return e.Pragma("USER_VERSION");
                case "begin": return e.BeginTrans();
                case "commit": return e.Commit();
                case "rollback": return e.Rollback();
                case "checkpoint": return e.Checkpoint();
                case "rebuild": return e.Rebuild(new RebuildOptions());
                case "handle": using (e.BeginHandle()) return "handle";
                case "dispose": e.Dispose(); return "disposed";
                case "dispose+insert": e.Dispose(); return e.Insert("large", new[] { Row(1001, 10) }, BsonAutoId.Int32);
                default: throw new ArgumentException(next);
            }
        }

        [Theory]
        [CombinatorialLike]
        public void After_a_stop(Mode mode, string next, bool stop)
        {
            using var file = new TempFile();
            using (var db = new LiteDatabase(new LiteEngine(new EngineSettings { Filename = file.Filename })))
                db.GetCollection("large").Insert(Enumerable.Range(1, 400).Select(id => Row(id, 5000)));

            SharedEngine engine = null;
            var active = false;
            var calls = 0;
            Exception error = null; object result = null;
            var clock = new Stopwatch();
            var returned = false;
            var settings = new EngineSettings { Filename = file.Filename, SharedOneFile = mode == Mode.One };
            settings.ReadTransform = (_, value) =>
            {
                if (!Volatile.Read(ref active) || calls++ != 0) return value;
                if (stop)
                {
                    var core = Core(engine);
                    core.SimulateDiskReadFail = core.SimulateDiskWriteFail = _ => throw new IOException("first");
                    var first = Record.Exception(() => engine.Insert("large", new[] { Row(1000, 20000) }, BsonAutoId.Int32));
                    _output.WriteLine("nested: " + first?.GetType().Name + ": " + first?.Message);
                    Thread.Sleep(100); // the holder has seen the forced end
                }
                clock.Start();
                error = Record.Exception(() => result = Next(engine, next));
                clock.Stop();
                returned = true;
                _output.WriteLine($"next {next}: {clock.ElapsedMilliseconds} ms, {result} {error?.GetType().Name}: {error?.Message}");
                return value;
            };
            engine = new SharedEngine(settings);
            engine.PinIdleLimit = TimeSpan.FromSeconds(30);
            engine.PinHoldLimit = TimeSpan.FromSeconds(30);
            IBsonDataReader leased = null;
            var worker = new Thread(() =>
            {
                try
                {
                    if (mode == Mode.TwoPinned)
                    {
                        leased = engine.Query("large", new Query());
                        leased.Read();
                        engine.Insert("other", new[] { Row(1, 10) }, BsonAutoId.Int32);
                        Assert.NotNull(engine.Pin);
                    }
                    using (var reader = engine.Query("large", new Query { ForUpdate = true }))
                    {
                        reader.Read();
                        Volatile.Write(ref active, true);
                        while (reader.Read()) { }
                    }
                }
                catch (Exception e) { _output.WriteLine("outer: " + e.GetType().Name + ": " + e.Message); }
                try { leased?.Dispose(); } catch (Exception e) { _output.WriteLine("leased dispose: " + e.GetType().Name + ": " + e.Message); }
            }) { IsBackground = true };
            worker.Start();
            var ended = worker.Join(TimeSpan.FromSeconds(Limit));
            Assert.True(ended, $"HANG over {Limit} s; the next call returned: {returned}");

            // Same thread and connection, then another connection of the same process.
            var after = new Thread(() =>
            {
                if (!next.StartsWith("dispose"))
                {
                    var e = Record.Exception(() => engine.Insert("after", new[] { Row(1, 10) }, BsonAutoId.Int32));
                    _output.WriteLine("same connection after: " + (e == null ? "ok" : e.GetType().Name + ": " + e.Message));
                    returned = e == null;
                    var d = Record.Exception(() => engine.Dispose());
                    if (d != null) _output.WriteLine("dispose: " + d.GetType().Name + ": " + d.Message);
                }
                using var peer = new SharedEngine(new EngineSettings { Filename = file.Filename, SharedOneFile = mode == Mode.One });
                peer.Insert("peer", new[] { Row(1, 10) }, BsonAutoId.Int32);
                _output.WriteLine("peer ok");
            }) { IsBackground = true };
            after.Start();
            Assert.True(after.Join(TimeSpan.FromSeconds(Limit)), "HANG after the read");
            Assert.True(returned, "the connection did not go on");
            using var check = new LiteDatabase(file.Filename);
            Assert.Equal(1, check.GetCollection("peer").Count());
            _output.WriteLine("large: " + check.GetCollection("large").Count());
        }

        private static string Seeded(TempFile file)
        {
            using var db = new LiteDatabase(new LiteEngine(new EngineSettings { Filename = file.Filename }));
            db.GetCollection("large").Insert(Enumerable.Range(1, 400).Select(id => Row(id, 5000)));
            return file.Filename;
        }

        private static string Text(Exception e) => e == null ? "ok" : e.GetType().Name + ": " + e.Message;

        // Runs the callback once inside a ForUpdate read on its own thread; false when it hangs.
        private bool InCallback(EngineSettings settings, Action<SharedEngine> callback, Action<SharedEngine> before = null, Action<SharedEngine> after = null, bool transaction = false, int limit = Limit)
        {
            SharedEngine engine = null;
            var active = false; var calls = 0;
            settings.ReadTransform = (_, value) =>
            {
                if (Volatile.Read(ref active) && calls++ == 0) callback(engine);
                return value;
            };
            engine = new SharedEngine(settings);
            Exception failure = null;
            var worker = new Thread(() =>
            {
                try
                {
                    before?.Invoke(engine);
                    try
                    {
                        using var reader = engine.Query("large", new Query { ForUpdate = !transaction });
                        reader.Read();
                        Volatile.Write(ref active, true);
                        var rows = 1;
                        while (reader.Read()) rows++;
                        _output.WriteLine("outer: rows " + rows);
                    }
                    catch (Exception e) { _output.WriteLine("outer: " + Text(e)); }
                    after?.Invoke(engine);
                    engine.Dispose();
                }
                catch (Exception e) { failure = e; }
            }) { IsBackground = true };
            worker.Start();
            var ok = worker.Join(TimeSpan.FromSeconds(limit));
            if (failure != null) throw new Exception("worker failed", failure);
            return ok;
        }

        private void Stop(SharedEngine engine)
        {
            var core = Core(engine);
            core.SimulateDiskReadFail = core.SimulateDiskWriteFail = _ => throw new IOException("first");
            _output.WriteLine("nested: " + Text(Record.Exception(() => engine.Insert("large", new[] { Row(1000, 20000) }, BsonAutoId.Int32))));
            Thread.Sleep(100);
        }

        [Theory, InlineData(true), InlineData(false)]
        public void B_dispose_on_another_thread_then_a_nested_write(bool oneFile)
        {
            using var file = new TempFile(); Seeded(file);
            Exception error = null; Thread disposer = null;
            Assert.True(this.InCallback(new EngineSettings { Filename = file.Filename, SharedOneFile = oneFile }, e =>
            {
                disposer = new Thread(e.Dispose) { IsBackground = true };
                disposer.Start();
                Thread.Sleep(300);
                error = Record.Exception(() => e.Insert("large", new[] { Row(1001, 10) }, BsonAutoId.Int32));
                _output.WriteLine("next: " + Text(error));
            }), "HANG");
            Assert.True(disposer.Join(5000));
            Assert.IsType<ObjectDisposedException>(error);
        }

        [Theory, InlineData(true), InlineData(false)]
        public void C_refused_rebuild_then_a_nested_write_on_a_healthy_connection(bool oneFile)
        {
            using var file = new TempFile(); Seeded(file);
            Exception error = null;
            Assert.True(this.InCallback(new EngineSettings { Filename = file.Filename, SharedOneFile = oneFile }, e =>
            {
                _output.WriteLine("next rebuild: " + Text(Record.Exception(() => e.Rebuild(new RebuildOptions()))));
                Thread.Sleep(100);
                error = Record.Exception(() => e.Insert("large", new[] { Row(1001, 10) }, BsonAutoId.Int32));
                _output.WriteLine("next insert: " + Text(error));
            }), "HANG");
            Assert.Null(error);
        }

        [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
        public void D_transaction_lost_in_a_callback_is_reported(bool oneFile, bool commitInside)
        {
            using var file = new TempFile(); Seeded(file);
            Exception inside = null, begin = null, after = null;
            Assert.True(this.InCallback(new EngineSettings { Filename = file.Filename, SharedOneFile = oneFile }, e =>
            {
                this.Stop(e);
                if (commitInside) { inside = Record.Exception(() => e.Commit()); _output.WriteLine("next commit: " + Text(inside)); }
                else { begin = Record.Exception(() => e.BeginTrans()); _output.WriteLine("next begin: " + Text(begin)); }
            }, before: e => { e.BeginTrans(); e.Insert("tx", new[] { Row(1, 10) }, BsonAutoId.Int32); },
            after: e => { after = Record.Exception(() => e.Commit()); _output.WriteLine("same commit after: " + Text(after)); }, transaction: true), "HANG");
            Assert.IsType<IOException>(commitInside ? inside : after);
            using var db = new LiteDatabase(file.Filename);
            Assert.Equal(0, db.GetCollection("tx").Count());
        }

        [Theory, InlineData(true), InlineData(false)]
        public void E_begin_in_a_callback_while_a_peer_begin_waits(bool stop)
        {
            using var file = new TempFile(); Seeded(file);
            SharedEngine peer = null;
            var clock = new Stopwatch();
            Thread other = null;
            var settings = new EngineSettings { Filename = file.Filename, SharedOneFile = true };
            var ok = this.InCallback(settings, e =>
            {
                other = new Thread(() => { var r = Record.Exception(() => { peer.BeginTrans(); peer.Rollback(); }); _output.WriteLine("peer begin: " + Text(r)); }) { IsBackground = true };
                other.Start();
                Thread.Sleep(300);
                if (stop) this.Stop(e);
                clock.Start();
                var r2 = Record.Exception(() => { e.BeginTrans(); e.Rollback(); });
                _output.WriteLine($"next begin: {clock.ElapsedMilliseconds} ms {Text(r2)}");
            }, before: _ => peer = new SharedEngine(settings.Clone()), limit: 80);
            Assert.True(ok, "HANG");
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "waited " + clock.Elapsed);
        }

        [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
        public void F_result_read_by_another_thread_with_a_nested_call(bool oneFile, bool openerExits)
        {
            using var file = new TempFile(); Seeded(file);
            SharedEngine engine = null; var active = false; var calls = 0;
            var settings = new EngineSettings { Filename = file.Filename, SharedOneFile = oneFile };
            settings.ReadTransform = (_, value) =>
            {
                if (Volatile.Read(ref active) && calls++ == 0)
                    _output.WriteLine("next insert: " + Text(Record.Exception(() => engine.Insert("large", new[] { Row(1001, 10) }, BsonAutoId.Int32))));
                return value;
            };
            engine = new SharedEngine(settings);
            IBsonDataReader reader = null;
            using var leave = new ManualResetEventSlim();
            var opener = new Thread(() => { reader = engine.Query("large", new Query { ForUpdate = true }); reader.Read(); active = true; if (!openerExits) leave.Wait(); }) { IsBackground = true };
            opener.Start();
            while (!Volatile.Read(ref active)) Thread.Sleep(5);
            var other = new Thread(() => { try { reader.Read(); _output.WriteLine("outer: read"); reader.Dispose(); } catch (Exception e) { _output.WriteLine("outer: " + Text(e)); } }) { IsBackground = true };
            other.Start();
            var ok = other.Join(TimeSpan.FromSeconds(Limit));
            leave.Set();
            Assert.True(ok, "HANG");
        }

        /// <summary>How long the wait of the two-file pin lasts.</summary>
        [Fact]
        public void G_how_long()
        {
            using var file = new TempFile(); Seeded(file);
            var clock = new Stopwatch(); IBsonDataReader leased = null;
            var ok = this.InCallback(new EngineSettings { Filename = file.Filename, SharedOneFile = false }, e =>
            {
                this.Stop(e);
                clock.Start();
                var r = Record.Exception(() => e.Pragma("USER_VERSION"));
                _output.WriteLine($"next pragma: {clock.ElapsedMilliseconds} ms {Text(r)}");
            }, before: e => { e.PinIdleLimit = e.PinHoldLimit = TimeSpan.FromSeconds(30); leased = e.Query("large", new Query()); leased.Read(); e.Insert("other", new[] { Row(1, 10) }, BsonAutoId.Int32); },
            after: e => { leased.Dispose(); _output.WriteLine("same after: " + Text(Record.Exception(() => e.Insert("large", new[] { Row(1002, 10) }, BsonAutoId.Int32)))); }, limit: 90);
            Assert.True(ok, "HANG over 90 s");
        }

        /// <summary>The opener exits while the callback of another thread's Read runs.</summary>
        [Fact]
        public void F2_opener_exits_inside_the_callback()
        {
            using var file = new TempFile(); Seeded(file);
            SharedEngine engine = null; var active = false; var calls = 0;
            using var leave = new ManualResetEventSlim();
            var settings = new EngineSettings { Filename = file.Filename, SharedOneFile = true };
            settings.ReadTransform = (_, value) =>
            {
                if (Volatile.Read(ref active) && calls++ == 0)
                {
                    leave.Set(); Thread.Sleep(300);
                    _output.WriteLine("next insert: " + Text(Record.Exception(() => engine.Insert("large", new[] { Row(1001, 10) }, BsonAutoId.Int32))));
                }
                return value;
            };
            engine = new SharedEngine(settings);
            IBsonDataReader reader = null;
            var opener = new Thread(() => { reader = engine.Query("large", new Query { ForUpdate = true }); reader.Read(); active = true; leave.Wait(); }) { IsBackground = true };
            opener.Start();
            while (!Volatile.Read(ref active)) Thread.Sleep(5);
            var other = new Thread(() => { try { reader.Read(); reader.Dispose(); } catch (Exception e) { _output.WriteLine("outer: " + Text(e)); } }) { IsBackground = true };
            other.Start();
            Assert.True(other.Join(TimeSpan.FromSeconds(Limit)), "HANG");
        }

        /// <summary>A second process waits for the writer while the callback stops the core.</summary>
        [Theory, InlineData(true), InlineData(false)]
        public void H_second_process(bool twoReadsDeep)
        {
            using var file = new TempFile(); Seeded(file);
            Process child = null;
            string line = null;
            var ok = this.InCallback(new EngineSettings { Filename = file.Filename, SharedOneFile = true }, e =>
            {
                child = Process.Start(new ProcessStartInfo("dotnet", $"/work/out6/c/child/bin/child.dll \"{file.Filename}\"") { RedirectStandardOutput = true });
                line = child.StandardOutput.ReadLine(); // opening
                Thread.Sleep(1500);
                Assert.False(child.HasExited);
                this.Stop(e);
                if (twoReadsDeep) _output.WriteLine("next: " + Text(Record.Exception(() => { using var r = e.Query("large", new Query { ForUpdate = true }); while (r.Read()) { } })));
                Assert.False(child.HasExited);
            }, after: e =>
            {
                Assert.True(child.WaitForExit(8000), "the second process does not get the writer");
                _output.WriteLine("peer process: " + child.StandardOutput.ReadToEnd().Trim());
                _output.WriteLine("same after: " + Text(Record.Exception(() => e.Insert("after", new[] { Row(1, 10) }, BsonAutoId.Int32))));
                _output.WriteLine("large " + e.Query("large", new Query()).ToList().Count + " child " + e.Query("child", new Query()).ToList().Count);
            }, limit: 25);
            try { if (!child.HasExited) child.Kill(); } catch (InvalidOperationException) { }
            Assert.True(ok, "HANG");
        }

        /// <summary>Retained reads two deep: the inner read's callback stops the core and calls again.</summary>
        [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true)]
        public void I_two_reads_deep(bool oneFile, bool disposeInside)
        {
            using var file = new TempFile(); Seeded(file);
            SharedEngine engine = null; var depth = 0; var done = false; Exception next = null, outerNext = null;
            var settings = new EngineSettings { Filename = file.Filename, SharedOneFile = oneFile };
            settings.ReadTransform = (_, value) =>
            {
                if (depth == 1)
                {
                    depth = 2;
                    using (var inner = engine.Query("large", new Query { ForUpdate = true }))
                    {
                        inner.Read(); depth = 3;
                        _output.WriteLine("inner: " + Text(Record.Exception(() => { while (inner.Read()) { } })));
                    }
                    outerNext = Record.Exception(() => engine.Insert("large", new[] { Row(1002, 10) }, BsonAutoId.Int32));
                    _output.WriteLine("next in outer callback: " + Text(outerNext));
                }
                else if (depth == 3 && !done)
                {
                    done = true;
                    this.Stop(engine);
                    if (disposeInside) engine.Dispose();
                    next = Record.Exception(() => engine.Insert("large", new[] { Row(1001, 10) }, BsonAutoId.Int32));
                    _output.WriteLine("next in inner callback: " + Text(next));
                }
                return value;
            };
            engine = new SharedEngine(settings);
            var worker = new Thread(() =>
            {
                try { using var reader = engine.Query("large", new Query { ForUpdate = true }); reader.Read(); depth = 1; while (reader.Read()) { } }
                catch (Exception e) { _output.WriteLine("outer: " + Text(e)); }
                if (!disposeInside)
                {
                    _output.WriteLine("same after: " + Text(Record.Exception(() => engine.Insert("after", new[] { Row(1, 10) }, BsonAutoId.Int32))));
                    engine.Dispose();
                }
            }) { IsBackground = true };
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(Limit)), "HANG");
            Assert.NotNull(next); Assert.NotNull(outerNext);
            using var db = new LiteDatabase(file.Filename);
            Assert.Equal(400, db.GetCollection("large").Count());
        }

        public sealed class CombinatorialLikeAttribute : Xunit.Sdk.DataAttribute
        {
            public override System.Collections.Generic.IEnumerable<object[]> GetData(MethodInfo testMethod)
            {
                foreach (Mode mode in Enum.GetValues(typeof(Mode)))
                    foreach (var next in new[] { "insert", "lazy", "forupdate", "query", "pragma", "begin", "commit", "rollback", "checkpoint", "rebuild", "handle", "dispose", "dispose+insert" })
                        foreach (var stop in new[] { true, false })
                            yield return new object[] { mode, next, stop };
            }
        }
    }
}
#endif
