#if NET8_0_OR_GREATER
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteDB.Engine;
using LiteDB.Tests.Issues;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Internals
{
    [Collection(NativeFileSyncCollection.Name)]
    public class ReviewB5_Group_Tests
    {
        private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);
        private readonly ITestOutputHelper _out;
        public ReviewB5_Group_Tests(ITestOutputHelper o) => _out = o;
        private static BsonDocument Row(int id, int v) => new BsonDocument { ["_id"] = id, ["v"] = v, ["x"] = new string((char)('a' + v % 26), 20000) };
        private static object Field(object o, string name) => o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);
        private static LiteEngine Open(string file) => new LiteEngine(new EngineSettings { Filename = file, BypassDirectHost = true });
        private static Task<Exception> Start(Action a) => Task.Factory.StartNew(() => Record.Exception(a), TaskCreationOptions.LongRunning);

        private string PowerLoss(ReviewB5_GroupModel_Tests.Cache data, ReviewB5_GroupModel_Tests.Cache log)
        {
            using var after = new TempFile();
            File.WriteAllBytes(after.Filename, data.Image(null));
            File.WriteAllBytes(NativeFileSyncCollection.LogPath(after.Filename), log.Image(null));
            try
            {
                using var db = new LiteDatabase(Open(after.Filename));
                return "rows " + string.Join(",", db.GetCollection("rows").FindAll().Select(x => x["_id"].AsInt32 + ":" + x["v"].AsInt32));
            }
            catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
        }

        // One engine with a pinned reader, three acknowledged rows (each written twice), and a commit of row 4 in its grouped sync.
        private sealed class Rig : IDisposable
        {
            internal TempFile Tmp = new TempFile(); internal LiteEngine Engine; internal LiteDatabase Db; internal EngineState State;
            internal ReviewB5_GroupModel_Tests.Cache Data, Log; internal readonly ManualResetEventSlim End = new ManualResetEventSlim(); private Task _pin;
            internal string File => Tmp.Filename; internal string LogPath => NativeFileSyncCollection.LogPath(File);
            internal Rig(bool warm)
            {
                Engine = Open(File); Db = new LiteDatabase(Engine, disposeOnClose: false); State = (EngineState)Field(Engine, "_state");
                var rows = Db.GetCollection("rows");
                for (var i = 1; i <= 3; i++) rows.Insert(Row(i, 0));
                using var ready = new ManualResetEventSlim();
                _pin = Task.Factory.StartNew(() => { try { using var r = Engine.Query("rows", new Query()); r.Read(); ready.Set(); End.Wait(Bound * 3); } catch { } }, TaskCreationOptions.LongRunning);
                Assert.True(ready.Wait(Bound));
                if (warm) { for (var v = 1; v <= 3; v++) for (var i = 1; i <= 3; i++) rows.Update(Row(i, v)); Engine.Checkpoint(); }
                for (var v = 4; v <= 6; v++) for (var i = 1; i <= 3; i++) rows.Update(Row(i, v));
                var gate = new object();
                Data = new ReviewB5_GroupModel_Tests.Cache(File, gate); Log = new ReviewB5_GroupModel_Tests.Cache(LogPath, gate);
                DiskService.WrittenAgain = (p, s, c) => { if (p == LogPath) Log.Again(s, c); else if (p == File) Data.Again(s, c); };
            }
            internal string Group => Field(Field(Engine, "_disk"), "_groupSync").ToString();
            public void Dispose() { NativeFileSync.SimulateErrno = null; DiskService.WrittenAgain = null; State.AtCrashPoint = null; State.CheckpointStage = null; End.Set(); Engine.Dispose(); _pin.Wait(Bound); Tmp.Dispose(); }
        }

        /// <summary>No kill: the engine is closed before the power fails.</summary>
        [Theory]
        [InlineData("none")]     // control: the commit fails alone
        [InlineData("prompt")]   // control: the failed call returns before the checkpoint's next barrier
        [InlineData("late")]     // it returns after the checkpoint
        public void A_checkpoint_publishes_its_root_over_lost_frames(string kind)
        {
            using var rig = new Rig(warm: true);
            using var failed = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
            var n = 0;
            NativeFileSync.SimulateErrno = p =>
            {
                if (p == rig.File) { rig.Data.Writeback(false); return 0; }
                if (p != rig.LogPath) return 0;
                if (Interlocked.Increment(ref n) == 1) { rig.Log.Writeback(true); Assert.Equal(5, rig.Log.Report()); failed.Set(); go.Wait(Bound); return 5; }
                rig.Log.Writeback(false);
                if (kind == "prompt") { go.Set(); SpinWait.SpinUntil(() => rig.Group == "Failed", Bound); }
                return rig.Log.Report();
            };
            var commit = Start(() => rig.Db.GetCollection("rows").Insert(Row(4, 0)));
            Assert.True(failed.Wait(Bound));
            Exception cp = null;
            if (kind != "none") cp = Record.Exception(() => rig.Engine.Checkpoint());
            go.Set(); Assert.True(commit.Wait(Bound));
            rig.End.Set(); rig.Engine.Dispose();
            var found = this.PowerLoss(rig.Data, rig.Log);
            _out.WriteLine($"{kind}: commit {commit.Result?.Message}; checkpoint {(kind == "none" ? "-" : cp?.Message ?? "ok")}; log syncs {n}; power loss after Dispose: {found}");
            Assert.StartsWith("rows 1:6,2:6,3:6", found);
        }

        /// <summary>The checkpoint's first barrier passes while the group is only captured; the device call begins and fails beside a later one.</summary>
        [Theory]
        [InlineData(false)] // control: the device call is running at that first barrier
        [InlineData(true)]
        public void A_captured_group_that_fails_later_is_not_noticed(bool captured)
        {
            using var rig = new Rig(warm: false);
            using var paused = new ManualResetEventSlim(); using var go = new ManualResetEventSlim(); using var now = new ManualResetEventSlim();
            var leader = 0; var n = 0;
            rig.State.AtCrashPoint = p => { if (p == "wal-before-durable-flush" && captured) { leader = Environment.CurrentManagedThreadId; paused.Set(); go.Wait(Bound); } };
            rig.State.CheckpointStage = p => { if (p == "retirement-after-record-write") { go.Set(); now.Set(); } };
            NativeFileSync.SimulateErrno = p =>
            {
                if (p == rig.File) { rig.Data.Writeback(false); return 0; }
                if (p != rig.LogPath) return 0;
                Interlocked.Increment(ref n);
                if (new System.Diagnostics.StackTrace().ToString().Contains("FlushDevice"))
                {
                    paused.Set(); now.Wait(Bound); // the retirement records are written, not synced
                    rig.Log.Writeback(true); return rig.Log.Report();
                }
                if (now.IsSet) SpinWait.SpinUntil(() => rig.Group == "Failed", Bound);
                rig.Log.Writeback(false);
                return rig.Log.Report();
            };
            var commit = Start(() => rig.Db.GetCollection("rows").Insert(Row(4, 0)));
            Assert.True(paused.Wait(Bound));
            var cp = Record.Exception(() => rig.Engine.Checkpoint());
            Assert.True(commit.Wait(Bound));
            rig.End.Set(); rig.Engine.Dispose();
            var found = this.PowerLoss(rig.Data, rig.Log);
            _out.WriteLine($"captured {captured}: commit {commit.Result?.Message}; checkpoint {cp?.Message ?? "ok"}; log syncs {n}; power loss after Dispose: {found}");
            Assert.StartsWith("rows 1:6,2:6,3:6", found);
            Assert.NotNull(cp);
        }

        /// <summary>The close checkpoint of a Dispose gets the EIO of frames that a commit's own sync covers.</summary>
        [Theory]
        [InlineData("own")]        // control: the commit's sync gets it
        [InlineData("checkpoint")] // control: a Checkpoint() gets it
        [InlineData("dispose")]
        public void A_commit_is_reported_saved_though_the_close_got_its_error(string who)
        {
            using var rig = new Rig(warm: true);
            using var running = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
            var n = 0;
            NativeFileSync.SimulateErrno = p =>
            {
                if (p == rig.File) { rig.Data.Writeback(false); return 0; }
                if (p != rig.LogPath) return 0;
                if (Interlocked.Increment(ref n) == 1)
                {
                    running.Set(); go.Wait(Bound); // both calls wait for the same blocks
                    if (who == "own") rig.Log.Writeback(true);
                    return rig.Log.Report();
                }
                if (who != "own" && !go.IsSet) rig.Log.Writeback(true); else rig.Log.Writeback(false);
                var result = rig.Log.Report(); // this one looks first
                go.Set();
                return result;
            };
            var commit = Start(() => rig.Db.GetCollection("rows").Insert(Row(4, 0)));
            Assert.True(running.Wait(Bound));
            Exception other = null;
            if (who == "own") go.Set();
            else if (who == "checkpoint") other = Record.Exception(() => rig.Engine.Checkpoint());
            else other = Record.Exception(() => rig.Engine.Dispose());
            Assert.True(commit.Wait(Bound));
            rig.End.Set(); rig.Engine.Dispose();
            var found = this.PowerLoss(rig.Data, rig.Log);
            _out.WriteLine($"{who}: commit {commit.Result?.Message ?? "ok"}; other {other?.Message ?? "ok"}; log syncs {n}; power loss after Dispose: {found}");
            if (commit.Result == null) Assert.Contains("4:0", found);
        }
    }
}
#endif
