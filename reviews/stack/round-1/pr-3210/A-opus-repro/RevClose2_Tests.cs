using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Issues
{
    [Collection("DirectProcessHost")]
    public class RevClose2_Tests
    {
        private readonly ITestOutputHelper _out;
        public RevClose2_Tests(ITestOutputHelper output) => _out = output;
        private static object Field(object t, string n) => t.GetType().GetField(n, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(t);
        private static BsonDocument Row(int i) => new BsonDocument { ["_id"] = i, ["x"] = new string('x', 300) };

        // An I/O failure on one thread stops the engine; its teardown is running when an interrupted thread disposes.
        [Fact]
        public void Interrupted_dispose_beside_a_failure_teardown()
        {
            using var file = new TempFile();
            var engine = new LiteEngine(new EngineSettings { Filename = file.Filename });
            engine.Insert("rows", new[] { Row(1) }, BsonAutoId.Int32);
            engine.Insert("other", new[] { Row(1) }, BsonAutoId.Int32);
            engine.Checkpoint(); // empty log: the teardown deletes it
            var state = (EngineState)Field(engine, "_state");
            using var atDelete = new ManualResetEventSlim();
            using var go = new ManualResetEventSlim();
            state.BeforeEmptyLogDelete = () => { atDelete.Set(); go.Wait(20000); };
            state.BeforePageRead = (_, __) => throw new IOException("injected");
            var failing = Task.Factory.StartNew(() => Record.Exception(() => { using var r = engine.Query("other", new LiteDB.Query()); while (r.Read()) { } }), TaskCreationOptions.LongRunning);
            atDelete.Wait(10000).Should().BeTrue();
            Exception closed = null;
            var closer = new Thread(() => { Thread.CurrentThread.Interrupt(); closed = Record.Exception(engine.Dispose); });
            closer.Start();
            var returned = closer.Join(2000);
            _out.WriteLine($"Dispose returned while teardown runs: {returned}, {closed?.GetType().Name}");
            if (returned)
            {
                var log = LiteDB.FileHelper.GetLogFile(file.Filename);
                var next = new LiteEngine(new EngineSettings { Filename = file.Filename });
                next.Insert("rows", new[] { Row(2) }, BsonAutoId.Int32).Should().Be(1);
                _out.WriteLine($"log after the next database's commit: {File.Exists(log)} {(File.Exists(log) ? new FileInfo(log).Length : 0)}");
                go.Set();
                failing.Wait(10000);
                _out.WriteLine($"log after the old teardown ended: {File.Exists(log)}");
                // a process crash now: copy what is on disk
                var copy = file.Filename + ".crash";
                File.Copy(file.Filename, copy);
                if (File.Exists(log)) File.Copy(log, LiteDB.FileHelper.GetLogFile(copy));
                using (var cold = new LiteEngine(new EngineSettings { Filename = copy }))
                using (var r = cold.Query("rows", new LiteDB.Query())) { var n = 0; while (r.Read()) n++; _out.WriteLine($"rows after a crash: {n} of 2"); }
                next.Dispose();
                File.Delete(copy);
            }
            go.Set();
            closer.Join(5000);
            returned.Should().BeFalse("the files still belong to the old engine");
        }

        // The device sync of a commit fails after the close began.
        [Fact]
        public void Close_does_not_write_after_a_failed_sync()
        {
            using var file = new TempFile();
            var engine = new LiteEngine(new EngineSettings { Filename = file.Filename });
            engine.Insert("rows", Enumerable.Range(1, 20).Select(Row), BsonAutoId.Int32);
            var state = (EngineState)Field(engine, "_state");
            var log = LiteDB.FileHelper.GetLogFile(file.Filename);
            using var syncing = new ManualResetEventSlim();
            using var go = new ManualResetEventSlim();
            var failed = false; var syncs = 0; var writes = 0; var data = 0;
            state.CheckpointStage = s => { if (failed && s == "data-page") data++; };
            NativeFileSync.SimulateErrno = path =>
            {
                if (path != log) return 0;
                if (failed) { syncs++; return 0; }
                if (syncing.IsSet) return 0;
                syncing.Set(); go.Wait(20000); failed = true; return 5;
            };
            try
            {
                var commit = Task.Factory.StartNew(() => Record.Exception(() => engine.Insert("rows", new[] { Row(100) }, BsonAutoId.Int32)), TaskCreationOptions.LongRunning);
                syncing.Wait(10000).Should().BeTrue();
                // hold the close back until the failure is there
                state.CloseBegun = () => { go.Set(); commit.Wait(10000); };
                engine.Dispose();
                _out.WriteLine($"commit: {commit.Result?.GetType().Name} {commit.Result?.Message}; after the failed sync: log syncs {syncs}, data pages {data}");
            }
            finally { NativeFileSync.SimulateErrno = null; go.Set(); }
            (syncs + data + writes).Should().Be(0);
        }

        // The sync of an automatic checkpoint fails after the close began.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Close_does_not_go_on_after_a_failed_checkpoint_sync(bool logSync)
        {
            using var file = new TempFile();
            var engine = new LiteEngine(new EngineSettings { Filename = file.Filename, DurableCommits = false });
            engine.Insert("rows", Enumerable.Range(1, 20).Select(Row), BsonAutoId.Int32);
            engine.Checkpoint();
            engine.Pragma(Pragmas.CHECKPOINT, 3);
            var state = (EngineState)Field(engine, "_state");
            var log = FileHelper.GetLogFile(file.Filename);
            var failed = false; var syncs = 0; var data = 0; Thread closer = null;
            using var returned = new ManualResetEventSlim();
            state.CloseBegun = () => returned.Wait(10000);
            NativeFileSync.SimulateErrno = path =>
            {
                if (failed) { syncs++; return 0; }
                if ((path == log) != logSync || closer != null) return 0;
                closer = new Thread(engine.Dispose); closer.Start();
                SpinWait.SpinUntil(() => state.Disposed, 10000);
                failed = true;
                return 5;
            };
            try
            {
                state.CheckpointStage = s => { if (failed && s == "data-page") data++; };
                var error = Record.Exception(() => engine.Insert("rows", Enumerable.Range(100, 200).Select(Row), BsonAutoId.Int32));
                returned.Set();
                closer.Should().NotBeNull();
                closer.Join(10000).Should().BeTrue();
                _out.WriteLine($"logSync {logSync}: insert: {error?.Message ?? "ok"}; recorded: {state.WriteFailure}; after the failed sync: syncs {syncs}, data pages {data}, log exists {File.Exists(log)}");
            }
            finally { NativeFileSync.SimulateErrno = null; returned.Set(); }
            (syncs + data).Should().Be(0);
        }
    }
}
