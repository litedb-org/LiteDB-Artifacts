using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Internals
{
    /// <summary>Random operations, failed syncs, kills, reopens and power losses over a model of the page cache.</summary>
    public class ReviewAModel_Tests
    {
        private const int Sector = 512;

        [Flags]
        public enum Faults { None = 0, Burst = 1, Torn = 2, Evict = 4, Kill = 8, KillAny = 16, KillData = 32, Loss = 64, Ops = 128, OptOut = 256, Mid = 512, All = 1023 }

        private sealed class World
        {
            internal int KillIn = -1;
            internal Device Data, Log;
            internal Action<string> Event = x => { };
            internal Func<bool> KillAfterDataFailure = () => false;
            internal void Kill(string where) { Data.Dead = Log.Dead = true; KillIn = -1; Event("  killed inside " + where); }
            internal bool Tick() => KillIn > 0 && --KillIn == 0;
        }

        private sealed class Device : MemoryStream, IDurableStream
        {
            internal World W;
            internal string Name => this == W?.Data ? "data" : "log";
            internal int DurableLength => _durable.Length;
            private readonly Random _random;
            private readonly Func<bool> _fail;
            private readonly HashSet<long> _dirty = new HashSet<long>();
            private readonly bool _torn;
            private byte[] _durable = Array.Empty<byte>();
            private long _cut = long.MaxValue; // shortest length since the last sync
            internal bool Dead;

            internal Device(Random random, Func<bool> fail, bool torn, Device old = null, byte[] durable = null)
            {
                _random = random; _fail = fail; _torn = torn;
                if (old != null)
                {
                    var bytes = old.ToArray();
                    base.Write(bytes, 0, bytes.Length);
                    _dirty = new HashSet<long>(old._dirty);
                    _durable = old._durable;
                    _cut = old._cut;
                    old.Dead = true;
                }
                else if (durable != null)
                {
                    base.Write(durable, 0, durable.Length);
                    _durable = (byte[])durable.Clone();
                }
                this.Position = 0;
            }

            private void Alive() { if (Dead) throw new IOException("killed"); }

            public void FlushToDisk()
            {
                this.Alive();
                if (W != null) { W.Event(null); if (W.Tick()) { W.Kill("sync of " + Name); this.Alive(); } }
                var fail = _fail();
                _durable = this.Image(x => !fail || (_torn && _random.Next(2) == 0), true);
                _dirty.Clear();
                _cut = long.MaxValue;
                if (fail && W != null && this == W.Log && Environment.GetEnvironmentVariable("MODEL_KILL_REWRITE") == null) W.KillIn = -1; // a kill before the log is written again: a documented limit
                if (fail && W != null && W.KillAfterDataFailure() && this == W.Data) W.Kill("failed sync of data");
                if (fail) throw new IOException("The device failed.");
            }

            private byte[] Image(Func<long, bool> arrives, bool length)
            {
                var image = new byte[length ? this.Length : _durable.Length];
                Buffer.BlockCopy(_durable, 0, image, 0, (int)Math.Min(_durable.Length, image.Length));
                if (length && _cut < image.Length) Array.Clear(image, (int)_cut, image.Length - (int)_cut);
                foreach (var sector in _dirty.OrderBy(x => x))
                {
                    var start = sector * Sector;
                    if (start >= Math.Min(image.Length, this.Length) || !arrives(sector)) continue;
                    Buffer.BlockCopy(this.GetBuffer(), (int)start, image, (int)start, (int)Math.Min(Sector, Math.Min(image.Length, this.Length) - start));
                }
                return image;
            }

            /// <summary>0: only what was synced; 1: everything; 2: random sectors of what was not.</summary>
            internal byte[] AfterPowerLoss(int mode) => mode == 0 ? (byte[])_durable.Clone() : this.Image(x => mode == 1 || _random.Next(2) == 0, true);

            /// <summary>Sectors that a reader sees, that the device does not have, and that no sync would write.</summary>
            internal string Hidden()
            {
                var all = new List<long>();
                for (var s = 0L; s * Sector < this.Length; s++)
                {
                    if (_dirty.Contains(s)) continue;
                    for (var i = s * Sector; i < Math.Min(this.Length, s * Sector + Sector); i++)
                        if (this.GetBuffer()[i] != (i < _durable.Length ? _durable[i] : (byte)0)) { all.Add(s); break; }
                }
                return $"{all.Count} of {this.Length / Sector} ({string.Join(",", all.Take(6))}..{all.LastOrDefault()}) dirty {_dirty.Count}";
            }

            /// <summary>The system drops clean pages: they are read from the device again.</summary>
            internal void Evict()
            {
                for (var page = 0L; page * 4096 < this.Length; page++)
                {
                    if (_random.Next(2) == 0 || Enumerable.Range(0, 8).Any(i => _dirty.Contains(page * 8 + i))) continue;
                    for (var i = page * 4096; i < Math.Min(this.Length, page * 4096 + 4096); i++)
                        this.GetBuffer()[i] = i < _durable.Length ? _durable[i] : (byte)0;
                }
            }

            public override void SetLength(long value)
            {
                this.Alive();
                if (W != null) { W.Event(null); if (W.Tick()) { W.Kill("setlength of " + Name); this.Alive(); } }
                if (value < this.Length) { _cut = Math.Min(_cut, value); _dirty.RemoveWhere(x => x * Sector >= value); }
                base.SetLength(value);
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                this.Alive();
                var die = false;
                if (W != null)
                {
                    W.Event(null);
                    if (W.Tick()) { die = true; var at = this.Position; var stop = _random.Next(3) == 0 ? at : Math.Min(at + count, (at / 4096 + _random.Next(1, 4)) * 4096); count = (int)(stop - at); }
                }
                for (var s = this.Position / Sector; count > 0 && s <= (this.Position + count - 1) / Sector; s++) _dirty.Add(s);
                if (count > 0) base.Write(buffer, offset, count);
                if (die) { W.Kill("write to " + Name); this.Alive(); }
            }

#if NETCOREAPP
            public override void Write(ReadOnlySpan<byte> buffer) => this.Write(buffer.ToArray(), 0, buffer.Length);
#endif
            public override void WriteByte(byte value) => this.Write(new[] { value }, 0, 1);
        }

        private static LiteEngine Open(Stream data, Stream log, string password, int syncs, bool durable = true, bool readOnly = false) => new LiteEngine(new EngineSettings
        {
            DataStream = data, LogStream = log, Password = password, CheckpointSyncs = syncs, CheckpointSyncsExperimental = syncs != 4,
            TransactionPageLimit = 8, DurableCommits = durable, ReadOnly = readOnly
        });

        private static string Read(LiteDatabase db)
        {
            var text = new StringBuilder();
            foreach (var name in db.GetCollectionNames().OrderBy(x => x, StringComparer.Ordinal))
                foreach (var doc in db.GetCollection(name).FindAll().OrderBy(x => x["_id"].AsInt32))
                {
                    Assert.Equal(new string((char)('a' + doc["v"].AsInt32 % 26), doc["n"].AsInt32), doc["x"].AsString);
                    text.Append(name).Append(':').Append(doc["_id"].AsInt32).Append('=').Append(doc["v"].AsInt32).Append(';');
                }
            return text.ToString();
        }

        private static string Text(SortedDictionary<string, SortedDictionary<int, int>> state) =>
            string.Concat(state.SelectMany(c => c.Value.Select(d => $"{c.Key}:{d.Key}={d.Value};")));

        private static SortedDictionary<string, SortedDictionary<int, int>> Parse(string text)
        {
            var state = new SortedDictionary<string, SortedDictionary<int, int>>(StringComparer.Ordinal);
            foreach (var part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var a = part.Split(':', '=');
                if (!state.TryGetValue(a[0], out var c)) state[a[0]] = c = new SortedDictionary<int, int>();
                c[int.Parse(a[1])] = int.Parse(a[2]);
            }
            return state;
        }

        internal static string Run(int seed, Faults faults, string password, int syncs, bool legacy, List<string> trace, int steps = 45)
        {
            var random = new Random(seed);
            var left = 0;
            var armed = false;
            var count = 0;
            bool Fail()
            {
                count++;
                if (!armed) return false;
                if (left > 0) { left--; trace.Add($"  sync {count} fails"); return true; }
                if (random.Next(14) != 0) return false;
                if ((faults & Faults.Burst) != 0) left = random.Next(4);
                trace.Add($"  sync {count} fails");
                return true;
            }
            var torn = (faults & Faults.Torn) != 0;
            var data = new Device(random, Fail, torn);
            var log = new Device(random, Fail, torn);
            var current = "";
            var allowed = new HashSet<string> { "" };
            var confirmed = false;

            if (legacy)
            {
                using (var plainData = new MemoryStream())
                using (var plainLog = new MemoryStream())
                {
                    using (var db = new LiteDatabase(Open(plainData, plainLog, password, 4)))
                        for (var i = 0; i < 12; i++)
                            db.GetCollection("c" + i.ToString("00") + new string('n', 40)).Insert(Doc(1, i, 200));
                    ChecksumTestFiles.MakeLegacy(plainData, plainLog, password);
                    using (var db = new LiteDatabase(Open(new MemoryStream().WithA(plainData.ToArray()), new MemoryStream().WithA(plainLog.ToArray()), password, 4)))
                        current = Read(db);
                    var tail = (faults & Faults.Ops) != 0 ? random.Next(2) : 0;
                    data = new Device(random, Fail, torn, durable: plainData.ToArray());
                    log = new Device(random, Fail, torn, durable: Array.Empty<byte>());
                    // 5.x was killed: its log is in the cache only, perhaps with a torn last page
                    var bytes = plainLog.ToArray();
                    log.Write(bytes, 0, bytes.Length);
                    if (tail != 0) log.Write(new byte[4096], 0, 4096); else log.FlushToDisk();
                }
                allowed = new HashSet<string> { current };
                confirmed = true;
            }
            armed = true;
            var world = new World();
            var midway = new List<(byte[] D, byte[] L, string When)>();
            var durableSession = true;
            void Bind() { world.Data = data; world.Log = log; data.W = log.W = world; }
            Bind();
            world.Event = x =>
            {
                if (x != null) { trace.Add(x); return; }
                if ((faults & Faults.Mid) == 0 || !confirmed || random.Next(60) != 0 || midway.Count > 3) return;
                var m = random.Next(3);
                midway.Add((data.AfterPowerLoss(m), log.AfterPowerLoss(random.Next(3)), "sync " + count));
            };
            world.KillAfterDataFailure = () => (faults & Faults.KillData) != 0 && data.DurableLength > 4 * 8192 && (syncs == 0 || random.Next(2) == 0);
            LiteEngine engine = null;
            LiteDatabase database = null;
            IBsonDataReader pinned = null;

            void Close()
            {
                try { pinned?.Dispose(); } catch (Exception) { }
                pinned = null;
                try { database?.Dispose(); } catch (Exception) { }
                database = null; engine = null;
            }

            void Reincarnate() // new streams over the same system cache
            {
                data = new Device(random, Fail, torn, data);
                log = new Device(random, Fail, torn, log);
                Bind();
            }

            var step = 0;
            string Check(string when, HashSet<string> before = null)
            {
                foreach (var image in midway)
                {
                    try
                    {
                        using var after = new LiteDatabase(Open(new MemoryStream().WithA(image.D), new MemoryStream().WithA(image.L), password, 4));
                        var got = Read(after);
                        if (!allowed.Contains(got) && before?.Contains(got) != true) return $"{when}: power loss midway at {image.When}: found [{got}] expected [{string.Join(" | ", allowed)}]";
                    }
                    catch (Exception ex) { return $"{when}: power loss midway at {image.When} then {ex}"; }
                }
                midway.Clear();
                foreach (var mode in new[] { 0, 1 + step % 2 })
                {
                    string found;
                    var d = data.AfterPowerLoss(mode);
                    var l = log.AfterPowerLoss(mode);
                    try
                    {
                        using var after = new LiteDatabase(Open(new MemoryStream().WithA(d), new MemoryStream().WithA(l), password, 4));
                        found = Read(after);
                    }
                    catch (Exception ex)
                    {
                        if (!confirmed) continue;
                        return $"{when}: power loss (mode {mode}) then {ex.GetType().Name}: {ex.Message}";
                    }
                    if (confirmed && !allowed.Contains(found)) return $"{when}: power loss (mode {mode}) lost a confirmed state; hidden data {data.Hidden()}, log {log.Hidden()}, lengths {log.Length} {l.Length}, first bad log byte {Enumerable.Range(0, (int)log.Length).FirstOrDefault(i => i >= l.Length || log.GetBuffer()[i] != l[i])}; found [{found}] expected [{string.Join(" | ", allowed)}]";
                }
                return null;
            }

            try
            {
                for (; step < steps; step++)
                {
                    if (database == null)
                    {
                        world.KillIn = -1;
                        if ((faults & Faults.Loss) != 0 && confirmed && random.Next(8) == 0)
                        {
                            var how = random.Next(3); var how2 = random.Next(3);
                            trace.Add($"POWER LOSS {how} {how2}");
                            data = new Device(random, Fail, torn, durable: data.AfterPowerLoss(how));
                            log = new Device(random, Fail, torn, durable: log.AfterPowerLoss(how2));
                            Bind();
                            left = 0;
                        }
                        trace.Add($"  hidden sectors: data {data.Hidden()}; log {log.Hidden()}");
                        Reincarnate();
                        if ((faults & Faults.Ops) != 0) syncs = random.Next(3) == 0 ? 2 : 4;
                        if ((faults & Faults.OptOut) != 0) durableSession = random.Next(3) != 0;
                        if ((faults & Faults.KillAny) != 0 && random.Next(3) == 0) world.KillIn = random.Next(1, 60);
                        if ((faults & Faults.Ops) != 0 && confirmed && random.Next(10) == 0)
                        {
                            trace.Add("read-only open");
                            try
                            {
                                using var ro = new LiteDatabase(Open(data, log, password, 4, readOnly: true));
                                var saw = Read(ro);
                                if (!allowed.Contains(saw)) return $"step {step}: read-only found [{saw}] expected [{string.Join(" | ", allowed)}]";
                            }
                            catch (Exception ex) when (!(ex is Xunit.Sdk.XunitException))
                            {
                                if (!data.Dead && Root(ex).Message != "The device failed." ) return $"step {step}: read-only open: {ex}";
                            }
                            if (data.Dead) Reincarnate();
                        }
                        if ((faults & Faults.Evict) != 0 && random.Next(3) == 0) { data.Evict(); log.Evict(); trace.Add("evict"); }
                        try
                        {
                            trace.Add("open");
                            engine = Open(data, log, password, syncs, durableSession);
                            database = new LiteDatabase(engine);
                            var seen = Read(database);
                            if (confirmed && !allowed.Contains(seen)) return $"step {step}: reopened without power loss, found [{seen}] expected [{string.Join(" | ", allowed)}]";
                            current = seen;
                        }
                        catch (Exception ex) when (!(ex is Xunit.Sdk.XunitException))
                        {
                            trace.Add($"  open failed: {ex.GetType().Name} {ex.Message}");
                            Close();
                            if (!(Root(ex) is IOException io && (io.Message == "The device failed." || io.Message == "killed")) && confirmed && left == 0)
                                return $"step {step}: cannot reopen: {ex.GetType().Name}: {ex.Message}";
                            var bad = Check($"step {step} after failed open");
                            if (bad != null) return bad;
                            continue;
                        }
                    }
                    var op = random.Next((faults & Faults.Ops) != 0 ? 27 : 20);
                    if ((faults & Faults.KillAny) != 0 && world.KillIn < 0 && random.Next(6) == 0) world.KillIn = random.Next(1, 80);
                    var next = Parse(current);
                    var began = false;
                    var old = new HashSet<string>(allowed);
                    try
                    {
                        if (op < 13)
                        {
                            var ops = random.Next(1, 5);
                            var name = "c" + random.Next(24).ToString("00") + new string('n', 40);
                            trace.Add($"commit {ops} in {name.Substring(0, 3)}");
                            void Work()
                            {
                                database.BeginTrans();
                                for (var i = 0; i < ops; i++)
                                {
                                    if (i > 1) name = "c" + random.Next(24).ToString("00") + new string('n', 40);
                                    if (!next.TryGetValue(name, out var docs)) next[name] = docs = new SortedDictionary<int, int>();
                                    var id = random.Next(6);
                                    var value = random.Next(1000);
                                    if (random.Next(6) == 0) { database.GetCollection(name).Delete(id); docs.Remove(id); }
                                    else { database.GetCollection(name).Upsert(Doc(id, value, random.Next(3) == 0 ? 30000 : 300)); docs[id] = value; }
                                }
                                began = true;
                                database.Commit();
                            }
                            if (pinned != null) MvccCheckpoint_Tests.RunThread(Work); else Work();
                            // A commit that changed nothing writes and syncs nothing.
                            if (Text(next) != current)
                            {
                                current = Text(next);
                                if (durableSession) { allowed = new HashSet<string> { current }; confirmed = true; }
                                else allowed.Add(current);
                            }
                        }
                        else if (op >= 20 && op < 23)
                        {
                            trace.Add("big rollback");
                            void Work()
                            {
                                database.BeginTrans();
                                for (var i = 0; i < random.Next(2, 6); i++) database.GetCollection("c" + random.Next(24).ToString("00") + new string('n', 40)).Upsert(Doc(random.Next(6), 7, 30000));
                                database.Rollback();
                            }
                            if (pinned != null) MvccCheckpoint_Tests.RunThread(Work); else Work();
                        }
                        else if (op >= 23 && op < 26)
                        {
                            var kind = random.Next(3);
                            trace.Add("index " + kind);
                            void Work()
                            {
                                if (current == "") return;
                                var c = database.GetCollection(current.Substring(0, current.IndexOf(':')));
                                if (kind == 0) c.EnsureIndex("i" + random.Next(3), "$.v");
                                else if (kind == 1) c.DropIndex("i" + random.Next(3));
                                else c.EnsureIndex("l" + random.Next(3), "SUBSTRING($.x, 0, 200)");
                            }
                            if (pinned != null) MvccCheckpoint_Tests.RunThread(Work); else Work();
                        }
                        else if (op == 26 && pinned == null && current != "")
                        {
                            var name = current.Substring(0, current.IndexOf(':'));
                            trace.Add("drop");
                            next.Remove(name);
                            began = true;
                            database.DropCollection(name);
                            current = Text(next);
                            if (durableSession) { allowed = new HashSet<string> { current }; confirmed = true; } else allowed.Add(current);
                        }
                        else if (op < 15) { trace.Add("checkpoint"); if (pinned != null) MvccCheckpoint_Tests.RunThread(() => database.Checkpoint()); else { database.Checkpoint(); allowed = new HashSet<string> { current }; if (current != "") confirmed = true; } }
                        else if (op < 17)
                        {
                            if (pinned != null) { trace.Add("unpin"); pinned.Dispose(); pinned = null; }
                            else if (current != "")
                            {
                                trace.Add("pin");
                                pinned = engine.Query(current.Substring(0, current.IndexOf(':')), new Query());
                                pinned.Read();
                            }
                        }
                        else if (op < 19 || (faults & Faults.Kill) == 0) { trace.Add("close"); Close(); }
                        else
                        {
                            trace.Add("kill");
                            Reincarnate();
                            Close();
                        }
                    }
                    catch (Exception ex) when (!(ex is Xunit.Sdk.XunitException))
                    {
                        trace.Add($"  failed: {Root(ex).GetType().Name} {Root(ex).Message}");
                        if (!(Root(ex) is IOException)) return $"step {step}: unexpected {ex}";
                        if (began) allowed.Add(Text(next));
                        Close();
                    }
                    var problem = Check($"step {step}", old);
                    if (problem != null) return problem;
                }
                return null;
            }
            finally { Close(); }
        }

        private static Exception Root(Exception ex)
        {
            while (ex.InnerException != null) ex = ex.InnerException;
            return ex;
        }

        private static BsonDocument Doc(int id, int value, int n) => new BsonDocument
        {
            ["_id"] = id, ["v"] = value, ["n"] = n, ["x"] = new string((char)('a' + value % 26), n)
        };

        /// <summary>
        /// 5.x was killed: its last commits are in the cache only, behind them a torn page. The sync that trims it fails, the
        /// next open converts the database, and the power fails during that: old state or new one, nothing between.
        /// </summary>
        [Theory]
        [InlineData(false, 4096)]
        [InlineData(false, 0)]
        [InlineData(true, 0)]
        [InlineData(true, 4096)]
        public void Legacy_log_with_a_torn_page(bool fail, int tail)
        {
            var plainData = new MemoryStream(); var plainLog = new MemoryStream();
            string before, after;
            var name = new string('n', 40);
            using (var db = new LiteDatabase(Open(plainData, plainLog, null, 4)))
            {
                db.CheckpointSize = 0;
                for (var i = 0; i < 12; i++) db.GetCollection("c" + i + name).Insert(Doc(1, i, 6000));
                db.Checkpoint();
                before = Read(db);
                db.BeginTrans();
                for (var i = 0; i < 12; i++) db.GetCollection("c" + i + name).Update(Doc(1, i + 100, 6000));
                db.Commit();
                after = Read(db);
                var d0 = plainData.ToArray(); var l0 = plainLog.ToArray();
                plainData = new MemoryStream().WithA(d0); plainLog = new MemoryStream().WithA(l0);
            }
            ChecksumTestFiles.MakeLegacy(plainData, plainLog, null);
            var random = new Random(1);
            var syncs = 0; var arm = fail;
            bool Fail() { syncs++; if (!arm) return false; arm = false; return true; }
            var data = new Device(random, Fail, false, durable: plainData.ToArray());
            var log = new Device(random, Fail, false);
            var bytes = plainLog.ToArray();
            log.Write(bytes, 0, bytes.Length); log.Write(new byte[tail], 0, tail);
            if (fail) Assert.ThrowsAny<IOException>(() => { using var db = new LiteDatabase(Open(data, log, null, 4)); });
            data = new Device(random, Fail, false, data); log = new Device(random, Fail, false, log);
            var world = new World { Data = data, Log = log }; data.W = log.W = world;
            var images = new List<(byte[], byte[], string)>(); var events = 0;
            world.Event = x => { events++; if (events > 2) for (var i = 0; i < 8; i++) images.Add((data.AfterPowerLoss(2), log.AfterPowerLoss(i < 6 ? 2 : i - 6), $"event {events} sync {syncs} log mode {(i < 6 ? 2 : i - 6)}")); };
            using (var db = new LiteDatabase(Open(data, log, null, 4))) Assert.Equal(after, Read(db));
            var bad = new List<string>();
            foreach (var (d, l, w) in images)
            {
                try
                {
                    using var db = new LiteDatabase(Open(new MemoryStream().WithA(d), new MemoryStream().WithA(l), null, 4));
                    var found = Read(db);
                    if (found != before && found != after) bad.Add("mixed: " + found.Replace(name, ""));
                }
                catch (Exception ex) { bad.Add(w + " " + ex.GetType().Name + ": " + ex.Message.Substring(0, Math.Min(150, ex.Message.Length))); }
            }
            Assert.True(bad.Count == 0, $"{bad.Count} of {images.Count}\n" + string.Join("\n", bad.Where(b => b != null).Take(1).Concat(bad.Skip(Math.Max(0, bad.Count - 2))).Concat(new[] { $"events {events}, syncs {syncs}" })));
        }

        [Fact]
        public void Run_model()
        {
            string E(string n, string d) => Environment.GetEnvironmentVariable(n) ?? d;
            var faults = (Faults)int.Parse(E("MODEL_FAULTS", "1023"));
            var from = int.Parse(E("MODEL_SEED", "0"));
            var steps = int.Parse(E("MODEL_STEPS", "60"));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var seconds = int.Parse(E("MODEL_SECONDS", "40"));
            var only = E("MODEL_ONE", "");
            var report = new List<string>();
            var total = 0; var bad = 0; var done = new Dictionary<string, int>();
            void One(int seed)
            {
                var password = seed % 4 == 3 ? "secret" : null;
                var syncs = seed % 8 < 4 ? 4 : 2;
                var legacy = seed % 3 == 0;
                var trace = new List<string>();
                string problem;
                try { problem = Run(seed, faults, password, syncs, legacy, trace, steps); } catch (Exception ex) { problem = "test: " + ex; }
                lock (report)
                {
                    total++;
                    foreach (var t in trace) { var k = t.TrimStart().StartsWith("sync ") ? "failed sync" : System.Text.RegularExpressions.Regex.Replace(t.Trim(), "(hidden|failed:|open failed:).*|[0-9]+| in c.*", "$1"); done.TryGetValue(k, out var n); done[k] = n + 1; }
                    if (problem == null) return;
                    if (bad++ < 6) report.Add($"SEED {seed} password={password} syncs={syncs} legacy={legacy}: {(problem.Length > 1800 ? problem.Substring(0, 1800) : problem)}\n    {string.Join("\n    ", trace.Skip(Math.Max(0, only != "" ? 0 : trace.Count - 14)).Select(x => x.Length > 300 ? x.Substring(0, 300) : x))}");
                }
            }
            if (only != "") One(int.Parse(only));
            else System.Threading.Tasks.Parallel.For(from, from + 100000, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 2 }, (seed, loop) => { if (clock.Elapsed.TotalSeconds > seconds) loop.Stop(); else One(seed); });
            var text = $"faults {faults}: {bad} of {total} runs bad\n{string.Join("\n", report)}\nops: {string.Join(", ", done.OrderBy(x => x.Key).Select(x => x.Key + "=" + x.Value))}\n".Replace(new string('n', 40), "");
            File.WriteAllText(E("MODEL_REPORT", "/work/out5/a/model.txt"), text);
            Assert.True(bad == 0, text);
        }
    }

    internal static class ReviewAStreams
    {
        internal static MemoryStream WithA(this MemoryStream stream, byte[] bytes)
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Position = 0;
            return stream;
        }
    }
}
