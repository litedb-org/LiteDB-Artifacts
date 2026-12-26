using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using LiteDB.Engine;
using LiteDB.Utils;
using LiteDB.Tests.Issues;
using Xunit;

namespace LiteDB.Tests.Internals
{
    [Collection(NativeFileSyncCollection.Name)]
    public class R6b_Tests
    {
        [Theory]
        [InlineData(null, false, 0)] [InlineData("pw", false, 0)] [InlineData(null, true, 0)] [InlineData("pw", true, 0)]
        [InlineData("pw", true, 1)] [InlineData("pw", true, 65536)] [InlineData(null, true, 1)]
        public void Volatile_large(string password, bool fail, int bufferSize)
        {
            using var file = new TempFile();
            BsonDocument Row() => new BsonDocument { ["_id"] = 1, ["x"] = new string('x', 100_000) };
            FileStream Open() => new FileStream(file.Filename, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite, bufferSize == 0 ? 4096 : bufferSize);
            LiteDatabase Db(Stream s) => new LiteDatabase(new LiteEngine(new EngineSettings { DataStream = s, Password = password }));
            var cache = new LinuxFileCache(file.Filename);
            var lose = false; var again = new List<(long, int)>();
            DiskService.WrittenAgain = (path, start, count) => { if (path == file.Filename) { again.Add((start, count)); cache.WrittenAgain(start, count); } };
            NativeFileSync.SimulateErrno = path =>
            {
                if (path != file.Filename) return 0;
                cache.Writeback(lose); lose = false; return cache.Report();
            };
            try
            {
                using (var stream = Open())
                {
                    var db = Db(stream);
                    db.CheckpointSize = 0;
                    for (var i = 0; i < 40; i++) db.GetCollection("c" + i).Insert(Row());
                    lose = fail;
                    var error = Record.Exception(() => db.Checkpoint());
                    Assert.Equal(fail, error != null);
                    Assert.False(lose);
                    if (fail) Assert.Equal(new FileInfo(file.Filename).Length, again.Sum(x => (long)x.Item2)); 
                    Record.Exception(() => db.Dispose());
                    Assert.True(stream.CanWrite);
                }
                using (var stream = Open())
                using (var db = Db(stream)) { db.CheckpointSize = 1000; db.GetCollection("later").Insert(Row()); }
                NativeFileSync.SimulateErrno = null;
                var bytes = new MemoryStream(); var saved = cache.AfterPowerLoss(); bytes.Write(saved, 0, saved.Length); bytes.Position = 0;
                using var after = Db(bytes);
                for (var i = 0; i < 40; i++) Assert.Equal(100_000, after.GetCollection("c" + i).FindById(1)["x"].AsString.Length);
                Assert.NotNull(after.GetCollection("later").FindById(1));
            }
            finally { NativeFileSync.SimulateErrno = null; DiskService.WrittenAgain = null; }
        }

        [Theory]
        [InlineData("pw", true)] [InlineData("pw", false)] [InlineData(null, true)]
        public void Engine_stopped_by_failed_sync_beside_reads(string password, bool inLog)
        {
            using var file = new TempFile();
            var log = NativeFileSyncCollection.LogPath(file.Filename);
            using (var db = new LiteDatabase(new LiteEngine(new EngineSettings { Filename = file.Filename, Password = password })))
            {
                db.CheckpointSize = 0;
                db.GetCollection("c").InsertBulk(Enumerable.Range(1, 400).Select(i => new BsonDocument { ["_id"] = i, ["x"] = new string('x', 7000) }));
                if (!inLog) db.Checkpoint();
            }
            var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
            var clock = System.Diagnostics.Stopwatch.StartNew(); var runs = 0;
            for (; runs < 400 && clock.Elapsed.TotalSeconds < 28; runs++)
            {
                var db = new LiteDatabase(new LiteEngine(new EngineSettings { Filename = file.Filename, Password = password }));
                var ready = new CountdownEvent(3);
                var ts = Enumerable.Range(0, 3).Select(n => new Thread(() =>
                {
                    var r = new Random(n); var i = 0;
                    try { while (true) { if (++i == 5) ready.Signal(); if (db.GetCollection("c").FindById(r.Next(1, 401))["x"].AsString.Length != 7000) { seen.AddOrUpdate("WRONG", 1, (_, v) => v + 1); return; } } }
                    catch (Exception e) { if (i < 5) ready.Signal(); var k = e.GetType().Name + " " + (e as LiteException)?.ErrorCode + ": " + (e.Message.Length > 110 ? e.Message.Substring(0, 110) : e.Message).Replace(file.Filename, "DB") + " <- " + e.InnerException?.GetType().Name; seen.AddOrUpdate(k, 1, (_, v) => v + 1); }
                })).ToList();
                ts.ForEach(t => t.Start()); ready.Wait();
                NativeFileSync.SimulateErrno = path => path == log ? 5 : 0;
                try { db.GetCollection("w").Insert(new BsonDocument()); seen.AddOrUpdate("no failure", 1, (_, v) => v + 1); } catch (Exception) { } finally { NativeFileSync.SimulateErrno = null; }
                ts.ForEach(t => t.Join()); try { db.Dispose(); } catch { }
            }
            File.WriteAllLines("/tmp/r6b/engine-" + password + inLog + ".txt", seen.OrderByDescending(x => x.Value).Select(x => x.Value + " x " + x.Key).Prepend("runs " + runs));
        }

        /// <summary>The same close, one step later in the crypto stream: during the decryption, or after a part was returned.</summary>
        [Theory]
        [InlineData(false)] [InlineData(true)]
        public void Closed_between_two_reads_of_the_file(bool log)
        {
            var data = new MemoryStream();
            var salt = new byte[16]; var sums = new WalChecksum(); sums.Reset(salt);
            var stream = new Closing(data); var aes = new AesStream("pw", stream);
            var page = new byte[8192]; page[0] = 1;
            if (log) { var w = new ChecksummedWalStream(aes, sums); w.Write(page, 0, 8192); w.Position = 0; stream.After = () => aes.Dispose(); w.Read(page, 0, 8192); }
            else { aes.Write(page, 0, 8192); aes.Position = 0; stream.After = () => aes.Dispose(); aes.ReadRequired(page, 0, 8192); }
        }

        private class Closing : MemoryStream
        {
            private readonly Stream _s; public Action After;
            public Closing(Stream s) { _s = s; }
            private int Half(int n) => After == null ? n : Math.Max(16, n / 2 / 16 * 16);
            public override int Read(byte[] b, int o, int c) { if (After != null && _half) { var a = After; After = null; a(); return 0; } var r = base.Read(b, o, Half(c)); if (After != null) _half = true; return r; }
            public override int Read(Span<byte> b) { if (After != null && _half) { var a = After; After = null; a(); return 0; } var r = base.Read(b.Slice(0, Half(b.Length))); if (After != null) _half = true; return r; }
            private bool _half;
        }

        /// <summary>Close beside an encrypted read: which errors, and is a read that succeeds always right?</summary>
        [Fact]
        public void Close_beside_encrypted_reads()
        {
            using var file = new TempFile();
            var page = new byte[8192]; new Random(1).NextBytes(page);
            using (var s = new AesStream("pw", new FileStream(file.Filename, FileMode.Create, FileAccess.ReadWrite))) for (var i = 0; i < 64; i++) { s.Position = i * 8192; s.Write(page, 0, 8192); }
            var seen = new Dictionary<string, int>();
            for (var run = 0; run < 1500; run++)
            {
                var s = new AesStream("pw", new FileStream(file.Filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                var started = new ManualResetEventSlim();
                string result = null;
                var t = new Thread(() =>
                {
                    var b = new byte[8192];
                    try { for (var i = 0; ; i++) { if (i == 3) started.Set(); s.Position = i % 64 * 8192; s.ReadRequired(b, 0, 8192); if (!b.AsSpan().SequenceEqual(page)) { result = "WRONG BYTES zero=" + b.All(x => x == 0); return; } } }
                    catch (Exception e) { result = e.GetType().Name + " <- " + e.InnerException?.GetType().Name + " " + (e is ObjectDisposedException ? "" : e.ToString().Split('\n').Take(3).Aggregate((x, y) => x + y)); }
                });
                t.Start(); started.Wait(); Thread.SpinWait(run % 400);
                string close = null; try { s.Dispose(); } catch (Exception e) { close = e.GetType().Name + e.Message; }
                t.Join();
                var key = result + " / close " + close; seen[key] = seen.TryGetValue(key, out var n) ? n + 1 : 1;
            }
            File.WriteAllLines("/tmp/r6b/closeread.txt", seen.Select(x => x.Value + " x " + x.Key));
        }
    }
}
