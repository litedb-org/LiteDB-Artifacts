using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using LiteDB.Engine;
using LiteDB.Tests.Issues;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Internals
{
    /// <summary>Real files, grouped commits of several threads, failed writebacks reported to one sync, kills, power losses.</summary>
    [Collection(NativeFileSyncCollection.Name)]
    public class ReviewAFiles_Tests
    {
        private readonly ITestOutputHelper _out;
        public ReviewAFiles_Tests(ITestOutputHelper output) => _out = output;

        internal sealed class FileModel
        {
            private const int Block = 512;
            internal string Path;
            private byte[] _seen, _durable;
            private readonly HashSet<long> _dirty = new HashSet<long>();
            internal FileModel(string path, FileModel old = null)
            {
                Path = path;
                if (old == null) { _seen = Read(path); _durable = (byte[])_seen.Clone(); }
                else lock (old._dirty) { _seen = (byte[])old._seen.Clone(); _durable = (byte[])old._durable.Clone(); _dirty = new HashSet<long>(old._dirty); }
            }
            internal FileModel(string path, byte[] durable) { Path = path; _seen = Array.Empty<byte>(); _durable = durable; _dirty.Clear(); }
            internal static byte[] Read(string path)
            {
                if (!File.Exists(path)) return Array.Empty<byte>();
                using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var bytes = new byte[f.Length];
                var n = f.ReadAtLeast(bytes, bytes.Length, false);
                return n == bytes.Length ? bytes : bytes.AsSpan(0, n).ToArray();
            }
            internal void Rewritten(long start, int count) { lock (_dirty) for (var b = start / Block; b <= (start + count - 1) / Block; b++) _dirty.Add(b); }
            private void Look()
            {
                var now = Read(Path);
                for (long b = 0; b * Block < now.Length; b++)
                {
                    var at = (int)(b * Block); var n = Math.Min(Block, now.Length - at);
                    if (at + n > _seen.Length || !now.AsSpan(at, n).SequenceEqual(_seen.AsSpan(at, n))) _dirty.Add(b);
                }
                _seen = now;
                if (now.Length < _durable.Length) Array.Resize(ref _durable, now.Length);
            }
            internal void Lost(Random r, bool torn)
            {
                lock (_dirty) { Look(); if (torn) Store(b => r.Next(2) == 0); Array.Resize(ref _durable, _seen.Length); _dirty.Clear(); }
            }
            private void Store(Func<long, bool> which)
            {
                if (_durable.Length < _seen.Length) Array.Resize(ref _durable, _seen.Length);
                foreach (var b in _dirty.Where(b => b * Block < _seen.Length && which(b)))
                    Buffer.BlockCopy(_seen, (int)(b * Block), _durable, (int)(b * Block), (int)Math.Min(Block, _seen.Length - b * Block));
            }
            internal void Synced() { lock (_dirty) { Look(); Store(b => true); _dirty.Clear(); } }
            internal byte[] Durable(Random r, bool some)
            {
                lock (_dirty)
                {
                    if (!some) return (byte[])_durable.Clone();
                    Look();
                    var keep = _durable; _durable = (byte[])keep.Clone();
                    Store(b => r.Next(2) == 0);
                    var result = _durable; _durable = keep;
                    return result;
                }
            }
        }

        private const int Writers = 3;

        private static LiteEngine Open(string file, string password, int syncs, bool readOnly = false) =>
            new LiteEngine(new EngineSettings { Filename = file, Password = password, CheckpointSyncs = syncs, CheckpointSyncsExperimental = syncs != 4, BypassDirectHost = true, TransactionPageLimit = 8, ReadOnly = readOnly });

        private static int[] Read(LiteDatabase db)
        {
            var result = new int[Writers];
            for (var w = 0; w < Writers; w++)
            {
                var docs = db.GetCollection("w" + w).FindAll().ToList();
                foreach (var d in docs) if (d["x"].AsString != new string((char)('a' + d["v"].AsInt32 % 26), d["n"].AsInt32)) throw new Exception("wrong document");
                result[w] = docs.Count == 0 ? 0 : docs.Max(d => d["v"].AsInt32);
                // each commit v writes ids v%5 and 5+v%3
                foreach (var d in docs)
                {
                    var id = d["_id"].AsInt32; var mod = id < 5 ? 5 : 3; var want = result[w];
                    while (want > 0 && want % mod != (id < 5 ? id : id - 5)) want--;
                    if (d["v"].AsInt32 != want) throw new Exception($"w{w} id {id} has {d["v"]} not {want} of {result[w]}");
                }
            }
            return result;
        }

        private static string Run(int seed, List<string> trace, string dir)
        {
            var random = new Random(seed);
            var password = seed % 4 == 3 ? "secret" : null;
            var syncs = seed % 8 < 6 ? 4 : 2;
            var confirmed = new int[Writers]; var tried = new int[Writers];
            string file = null, log = null;
            FileModel data = null, wal = null;
            var pending = 0; var armed = false; var gate = new object(); var incarnation = 0; var loseSyncs = 0;
            void Bind(string f, FileModel d, FileModel l) { lock (gate) { file = f; log = NativeFileSyncCollection.LogPath(f); data = d; wal = l; } }
            string NewPath() => Path.Combine(dir, $"{seed}-{++incarnation}.db");
            var first = NewPath();
            Bind(first, new FileModel(first), new FileModel(NativeFileSyncCollection.LogPath(first)));
            DiskService.WrittenAgain = (p, s, c) => { lock (gate) { if (p == file) data.Rewritten(s, c); else if (p == log) wal.Rewritten(s, c); } };
            NativeFileSync.SimulateErrno = p =>
            {
                lock (gate)
                {
                    var m = p == file ? data : p == log ? wal : null;
                    if (m == null) return 0;
                    var bit = m == data ? 1 : 2;
                    if (armed && (pending & bit) == 0 && random.Next(12) == 0) { m.Lost(random, random.Next(2) == 0); pending |= bit; trace.Add("lost " + (bit == 1 ? "data" : "log")); }
                    // The first sync that ends after it gets the error; one that runs beside it gets none.
                    if ((pending & bit) != 0) { pending &= ~bit; loseSyncs++; return 5; }
                    m.Synced();
                    return 0;
                }
            };
            string Check(string when)
            {
                byte[] d, l;
                lock (gate) { var some = random.Next(2) == 0; l = wal.Durable(random, some); d = data.Durable(random, some); }
                var path = NewPath();
                File.WriteAllBytes(path, d); File.WriteAllBytes(NativeFileSyncCollection.LogPath(path), l);
                try
                {
                    using var db = new LiteDatabase(Open(path, password, 4));
                    var found = Read(db);
                    for (var w = 0; w < Writers; w++) if (found[w] < confirmed[w] || found[w] > tried[w]) return $"{when}: w{w} found {found[w]} confirmed {confirmed[w]} tried {tried[w]}";
                }
                catch (Exception ex) { if (confirmed.Any(x => x > 0)) return $"{when}: {ex}"; }
                finally { File.Delete(path); File.Delete(NativeFileSyncCollection.LogPath(path)); }
                return null;
            }
            LiteEngine engine = null; LiteDatabase database = null; IBsonDataReader pin = null;
            void Close() { try { pin?.Dispose(); } catch { } pin = null; try { database?.Dispose(); } catch { } try { engine?.Dispose(); } catch { } database = null; engine = null; }
            try
            {
                for (var step = 0; step < 14; step++)
                {
                    if (database == null)
                    {
                        armed = random.Next(6) != 0;
                        try
                        {
                            engine = Open(file, password, syncs);
                            var hidden = password == null ? 0 : 8192; var dm = data; var lm = wal;
                            engine.SimulateDataWriteFail = page => dm.Rewritten(hidden + page.Position, 8192);
                            engine.SimulateDiskWriteFail = page => lm.Rewritten(hidden + page.Position / 8192 * WalChecksum.FrameSize, WalChecksum.FrameSize);
                            database = new LiteDatabase(engine, disposeOnClose: false);
                            database.CheckpointSize = random.Next(3) == 0 ? 40 : 0;
                            var seen = Read(database);
                            for (var w = 0; w < Writers; w++) if (seen[w] < confirmed[w] || seen[w] > tried[w]) return $"step {step}: reopened w{w} {seen[w]} confirmed {confirmed[w]} tried {tried[w]}";
                            for (var w = 0; w < Writers; w++) tried[w] = seen[w]; // the next number, so that a commit that never was is written again
                            for (var w = 0; w < Writers; w++) confirmed[w] = Math.Min(confirmed[w], seen[w]);
                        }
                        catch (Exception ex)
                        {
                            trace.Add("open failed " + ex.Message); Close();
                            if (!(ex is IOException) && confirmed.Any(x => x > 0)) return $"step {step} open: {ex}";
                            pending = 0;
                            var bad0 = Check($"step {step} open"); if (bad0 != null) return bad0;
                            continue;
                        }
                    }
                    var stop = false;
                    var tasks = new List<Thread>();
                    var unexpected = new List<string>();
                    if (pin == null && random.Next(3) == 0 && confirmed[0] > 0) { try { pin = engine.Query("w0", new Query()); pin.Read(); trace.Add("pin"); } catch (Exception) { } }
                    else if (pin != null && random.Next(2) == 0) { try { pin.Dispose(); } catch { } pin = null; trace.Add("unpin"); }
                    var count = random.Next(3, 9); var threads = random.Next(1, Writers + 1);
                    var seeds = Enumerable.Range(0, Writers).Select(_ => random.Next()).ToArray();
                    var db = database;
                    for (var i = 0; i < threads; i++)
                    {
                        var w = i;
                        tasks.Add(new Thread(() =>
                        {
                            var own = new Random(seeds[w]);
                            for (var n = 0; n < count && !stop; n++)
                            {
                                var v = tried[w] + 1; Volatile.Write(ref tried[w], v);
                                try
                                {
                                    db.BeginTrans();
                                    foreach (var id in new[] { v % 5, 5 + v % 3 })
                                    {
                                        var len = own.Next(3) == 0 ? 30000 : 400;
                                        db.GetCollection("w" + w).Upsert(new BsonDocument { ["_id"] = id, ["v"] = v, ["n"] = len, ["x"] = new string((char)('a' + v % 26), len) });
                                    }
                                    db.Commit();
                                    Volatile.Write(ref confirmed[w], v);
                                }
                                catch (Exception ex) { if (!(ex is IOException) && !(ex is LiteException) && !(ex is ObjectDisposedException) && !(ex is ArgumentNullException)) lock (unexpected) unexpected.Add(ex.ToString()); return; }
                            }
                        }));
                    }
                    var doCheckpoint = random.Next(2) == 0;
                    tasks.Add(new Thread(() => { if (!doCheckpoint) return; try { Thread.Sleep(3); db.Checkpoint(); } catch (Exception) { } }));
                    trace.Add($"step {step}: {threads} writers x {count}{(doCheckpoint ? " checkpoint" : "")}");
                    tasks.ForEach(t => t.Start());
                    string bad = null;
                    if (random.Next(3) == 0)
                    {
                        // The process is killed at some moment: its files as they are, with what the system knows of them.
                        Thread.Sleep(random.Next(12));
                        lock (gate)
                        {
                            // a commit between the copies would mix two moments: the log second
                            var was = file; var path = NewPath(); var oldLog = log;
                            for (var again = 0; ; again++)
                            {
                                var a = FileModel.Read(oldLog); var b = FileModel.Read(was); var c = FileModel.Read(oldLog); var e = FileModel.Read(was);
                                if ((!a.AsSpan().SequenceEqual(c) || !b.AsSpan().SequenceEqual(e)) && again < 200) continue;
                                if (again >= 200 || trace[trace.Count - 1].StartsWith("lost")) { path = null; break; } // killed before it could write again: a documented limit
                                File.WriteAllBytes(path, b); File.WriteAllBytes(NativeFileSyncCollection.LogPath(path), a);
                                break;
                            }
                            if (path != null)
                            {
                                var at = (int[])confirmed.Clone(); stop = true;
                                trace.Add("kill"); 
                                Bind(path, new FileModel(path, data), new FileModel(NativeFileSyncCollection.LogPath(path), wal));
                                pending = 0;
                                snapshot = at;
                            }
                        }
                        stop = true;
                        tasks.ForEach(t => t.Join());
                        if (snapshot != null) { confirmed = snapshot; snapshot = null; }
                        armed = false;
                        Close();
                    }
                    else
                    {
                        tasks.ForEach(t => t.Join());
                        if (unexpected.Count > 0) return $"step {step}: {unexpected[0]}";
                        if (engineStopped(engine)) { trace.Add("stopped"); Close(); }
                        else if (random.Next(4) == 0) { trace.Add("close"); Close(); }
                        bad = Check($"step {step}");
                    }
                    if (bad != null) return bad;
                    if (database == null)
                    {
                        pending = 0;
                        bad = Check($"step {step} closed");
                        if (bad != null) return bad;
                    }
                }
                return null;
            }
            finally { Close(); NativeFileSync.SimulateErrno = null; DiskService.WrittenAgain = null; }
        }

        private static int[] snapshot;
        private static bool engineStopped(LiteEngine e) => ((EngineState)typeof(LiteEngine).GetField("_state", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(e)).Stopped;

        [Fact]
        public void Run_files()
        {
            string E(string n, string d) => Environment.GetEnvironmentVariable(n) ?? d;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var dir = Directory.CreateTempSubdirectory("reva").FullName;
            var report = new List<string>(); int bad = 0, total = 0; var ops = new Dictionary<string, int>();
            try
            {
                for (var seed = int.Parse(E("MODEL_SEED", "0")); clock.Elapsed.TotalSeconds < int.Parse(E("MODEL_SECONDS", "40")); seed++)
                {
                    var trace = new List<string>(); string problem;
                    snapshot = null;
                    try { problem = Run(seed, trace, dir); } catch (Exception ex) { problem = "test: " + ex; }
                    total++;
                    foreach (var t in trace) { var k = string.Concat(t.Where(c => !char.IsDigit(c))); k = k.Substring(0, Math.Min(k.Length, 40)); ops.TryGetValue(k, out var n); ops[k] = n + 1; }
                    foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
                    if (problem != null && bad++ < 5) report.Add($"SEED {seed}: {(problem.Length > 1500 ? problem.Substring(0, 1500) : problem)}\n   {string.Join("\n   ", trace.Skip(Math.Max(0, trace.Count - 14)))}");
                }
            }
            finally { Directory.Delete(dir, true); }
            var text = $"{bad} of {total} bad\n{string.Join("\n", report)}\nops: {string.Join(", ", ops.Select(x => x.Key + "=" + x.Value))}\n";
            File.WriteAllText(E("MODEL_REPORT", "/work/out5/a/files.txt"), text);
            Assert.True(bad == 0, text);
        }

        /// <summary>
        /// A database on a caller's FileStream has no log on disk. A checkpoint whose data sync failed, a reopen, and a
        /// checkpoint whose sync succeeds: does the file hold what the second one says is saved?
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Stream_database_after_a_failed_checkpoint(bool fail)
        {
            using var tmp = new TempFile();
            var path = tmp.Filename;
            File.Delete(path);
            var data = new FileModel(path);
            var arm = false; var failed = 0;
            DiskService.WrittenAgain = (p, s, c) => { if (p == path) data.Rewritten(s, c); };
            NativeFileSync.SimulateErrno = p =>
            {
                if (p != path) return 0;
                if (arm && fail) { arm = false; failed++; data.Lost(null, false); return 5; }
                data.Synced(); return 0;
            };
            try
            {
                using (var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite))
                {
                    var db = new LiteDatabase(file);
                    for (var i = 0; i < 8; i++) db.GetCollection("c" + i).Insert(new BsonDocument { ["_id"] = 1, ["x"] = new string('x', 3000) });
                    arm = true;
                    var error = Record.Exception(() => db.GetCollection("c8").Insert(new BsonDocument { ["_id"] = 1, ["x"] = new string('x', 3000) }));
                    _out.WriteLine($"first checkpoint: {error?.Message ?? "ok"} failed {failed} arm {arm} {file.Name} {path}");
                    Assert.Equal(fail, error != null);
                    try { db.Dispose(); } catch (Exception ex) { _out.WriteLine("dispose: " + ex.Message); }
                }
                arm = false;
                using (var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite))
                using (var db = new LiteDatabase(file))
                {
                    _out.WriteLine("reopened, collections: " + db.GetCollectionNames().Count());
                    db.GetCollection("later").Insert(new BsonDocument { ["_id"] = 1 }); // checkpoints and syncs before it returns
                }
                NativeFileSync.SimulateErrno = null;
                using var after = new TempFile();
                File.WriteAllBytes(after.Filename, data.Durable(null, false));
                using var lost = new LiteDatabase(Open(after.Filename, null, 4));
                Assert.Equal(10, lost.GetCollectionNames().Count());
                for (var i = 0; i < 9; i++) Assert.Equal(3000, lost.GetCollection("c" + i).FindById(1)["x"].AsString.Length);
                Assert.NotNull(lost.GetCollection("later").FindById(1));
                Assert.Equal(fail ? 1 : 0, failed);
            }
            finally { NativeFileSync.SimulateErrno = null; DiskService.WrittenAgain = null; }
        }
    }
}
