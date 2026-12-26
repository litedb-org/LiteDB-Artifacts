using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using LiteDB.Engine;
using LiteDB.Tests;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Internals
{
    [Collection("FailedSyncFiles")]
    public class FailedGroupSync_Tests
    {
        private readonly ITestOutputHelper _output;
        public FailedGroupSync_Tests(ITestOutputHelper output) => _output = output;

        private void Say(string text)
        {
            _output.WriteLine(text);
            var file = Environment.GetEnvironmentVariable("MODEL_REPORT");
            if (file != null) File.AppendAllText(file, text + "\n");
        }

        private static byte[] Bytes(string name)
        {
            using var stream = new FileStream(name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        private static LiteDatabase Open(string name) =>
            new LiteDatabase(new LiteEngine(new EngineSettings { Filename = name, BypassDirectHost = true, TransactionPageLimit = 1000 }));

        private static BsonDocument Doc(int id, int v = 0) => new BsonDocument { ["_id"] = id, ["v"] = v, ["x"] = new string('x', 3000) };

        /// <summary>
        /// The device after a power loss: <paramref name="good"/> is what the last good sync covered, <paramref name="failed"/>
        /// what the failed sync should have written. A frame of it that nobody wrote again never arrived.
        /// </summary>
        private int Lose(byte[] good, byte[] failed, List<(long From, long To)> again, byte[] final)
        {
            var lost = 0;
            for (var start = 0; start < Math.Min(failed.Length, final.Length); start += WalChecksum.FrameSize)
            {
                var count = Math.Min(WalChecksum.FrameSize, Math.Min(failed.Length, final.Length) - start);
                var old = new byte[count];
                if (start < good.Length) Buffer.BlockCopy(good, start, old, 0, Math.Min(count, good.Length - start));
                var now = failed.Skip(start).Take(count).ToArray();
                if (old.SequenceEqual(now)) continue; // not written
                var rewritten = again.Any(x => x.From <= start && x.To >= start + count);
                var later = !now.SequenceEqual(final.Skip(start).Take(count)); // written later, and synced
                Say($"frame {start / WalChecksum.FrameSize}: covered by the failed sync, written again: {rewritten || later}");
                if (rewritten || later) continue;
                Buffer.BlockCopy(old, 0, final, start, count);
                lost++;
            }
            return lost;
        }

        private void Finish(TempFile file, byte[] good, byte[] failed, List<(long From, long To)> again)
        {
            NativeFileSync.SimulateErrno = null;
            using (var db = Open(file.Filename)) db.GetCollection("late").Insert(Doc(200)); // confirmed after a good sync
            using var copy = new TempFile();
            var log = Bytes(FileHelper.GetLogFile(file.Filename));
            var lost = this.Lose(good, failed, again, log);
            File.WriteAllBytes(copy.Filename, Bytes(file.Filename));
            File.WriteAllBytes(FileHelper.GetLogFile(copy.Filename), log);
            using var after = Open(copy.Filename);
            Assert.True(after.GetCollection("late").FindById(200) != null, $"the confirmed commit is gone; {lost} frames were never written again");
        }

        /// <summary>
        /// The device sync of a commit fails while a checkpoint holds the log's writer. The checkpoint syncs the log next:
        /// that sync succeeds, because the system reported the error once and counts the pages as clean.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Group_sync_that_fails_beside_a_checkpoint(bool checkpoint)
        {
            using var file = new TempFile();
            var log = FileHelper.GetLogFile(file.Filename);
            var again = new List<(long, long)>();
            byte[] good = null, failed = null;
            using var failing = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            var armed = 0;
            NativeFileSync.SimulateErrno = path =>
            {
                if (!path.EndsWith(Path.GetFileName(log))) return 0;
                if (Interlocked.CompareExchange(ref armed, 2, 1) != 1) return 0;
                failed = Bytes(log);
                failing.Set();
                goOn.Wait(TimeSpan.FromSeconds(20));
                return 5;
            };
            try
            {
                using (var db = Open(file.Filename))
                {
                    db.Pragma("CHECKPOINT", 0);
                    for (var i = 0; i < 4; i++) db.GetCollection("c").Insert(Doc(i));
                    good = Bytes(log);
                    armed = 1;
                    Exception error = null;
                    var writer = new Thread(() => { try { db.GetCollection("c").Insert(Doc(100)); } catch (Exception ex) { error = ex; } });
                    DiskService.RewriteProbe = (from, to) => { lock (again) again.Add((from, to)); };
                    writer.Start();
                    Assert.True(failing.Wait(TimeSpan.FromSeconds(20)));
                    if (checkpoint) db.Checkpoint();
                    goOn.Set();
                    writer.Join();
                    Assert.NotNull(error);
                    Say($"{error.GetType().Name}: {error.Message}; rewritten: {string.Join(" ", again)}");
                }
                DiskService.RewriteProbe = null;
                this.Finish(file, good, failed, again);
            }
            finally { NativeFileSync.SimulateErrno = null; DiskService.RewriteProbe = null; }
        }

        /// <summary>
        /// An engine that removed a torn tail at its open reuses slots of the log while the first grouped sync runs;
        /// the sync of the commit that wrote them fails.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Slot_reused_during_a_group_sync(bool during)
        {
            using var file = new TempFile();
            var log = FileHelper.GetLogFile(file.Filename);
            using (var engine = new LiteEngine(new EngineSettings { Filename = file.Filename, BypassDirectHost = true }))
            using (var db = new LiteDatabase(engine))
            {
                db.Pragma("CHECKPOINT", 0);
                db.GetCollection("late").Insert(Doc(1));
                db.GetCollection("a").Insert(Doc(1));
                for (var v = 0; v < 12; v++) db.GetCollection("b").Upsert(Doc(1, v));
                using var reader = engine.Query("late", new Query());
                MvccCheckpoint_Tests.RunThread(() => db.Checkpoint());
            }
            File.AppendAllText(log, new string('z', 100)); // a write that was cut off
            var again = new List<(long, long)>();
            byte[] good = null, failed = null;
            using var syncing = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            var stage = 0;
            NativeFileSync.SimulateErrno = path =>
            {
                if (!path.EndsWith(Path.GetFileName(log)) || stage == 0) return 0;
                if (stage == 1) // the first commit's sync: succeeds
                {
                    stage = 2;
                    good = Bytes(log);
                    syncing.Set();
                    if (during) goOn.Wait(TimeSpan.FromSeconds(20));
                    return 0;
                }
                if (stage != 2) return 0;
                stage = 3;
                failed = Bytes(log);
                return 5;
            };
            try
            {
                using (var db = Open(file.Filename))
                {
                    Exception error = null;
                    stage = 1;
                    var first = new Thread(() => db.GetCollection("a").Upsert(Doc(1, 1)));
                    first.Start();
                    Assert.True(syncing.Wait(TimeSpan.FromSeconds(20)));
                    if (!during) first.Join();
                    DiskService.RewriteProbe = (from, to) => { lock (again) again.Add((from, to)); };
                    var length = new FileInfo(log).Length;
                    var second = new Thread(() => { try
                    {
                        db.BeginTrans();
                        for (var i = 1; i < 12; i++) db.GetCollection("b").Upsert(Doc(i, 77));
                        db.Commit();
                    } catch (Exception ex) { error = ex; } });
                    second.Start();
                    if (during)
                    {
                        SpinWait.SpinUntil(() => new FileInfo(log).Length > length, 10000);
                        Thread.Sleep(300);
                        goOn.Set();
                        first.Join();
                    }
                    second.Join();
                    Assert.NotNull(error);
                    Say($"{error.GetType().Name}: {error.Message}; rewritten: {string.Join(" ", again)}");
                }
                DiskService.RewriteProbe = null;
                this.Finish(file, good, failed, again);
            }
            finally { NativeFileSync.SimulateErrno = null; DiskService.RewriteProbe = null; }
        }
    }
}
