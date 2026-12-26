using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Engine
{
    [Collection(LocalZoneCollection.Collection)]
    public class X3Fuzz_Tests
    {
        [Fact]
        public void Run()
        {
            var from = int.Parse(Environment.GetEnvironmentVariable("X3_FROM") ?? "1");
            var secs = double.Parse(Environment.GetEnvironmentVariable("X3_SECS") ?? "20");
            var max = int.Parse(Environment.GetEnvironmentVariable("X3_MAX") ?? "1000000");
            var outp = Environment.GetEnvironmentVariable("X3_OUT") ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "x3-out.txt");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var fails = 0; var seed = from; var stats = new SortedDictionary<string, int>();
            for (; watch.Elapsed.TotalSeconds < secs && seed < from + max; seed++)
            {
                var run = new X3Run(seed, stats);
                try { run.Go(); }
                catch (Exception e)
                {
                    fails++;
                    File.AppendAllText(outp, $"### seed {seed}\n{string.Join("\n", run.Log.Skip(Math.Max(0, run.Log.Count - 12)))}\n{e.ToString().Substring(0, Math.Min(2500, e.ToString().Length))}\n\n");
                    if (fails >= 25) break;
                }
            }
            File.AppendAllText(outp, $"=== seeds {from}..{seed - 1}, failures {fails}\n" + string.Join(" ", stats.Select(x => x.Key + "=" + x.Value)) + "\n");
            Assert.Equal(0, fails);
        }
    }

    internal class X3Run
    {
        static readonly string[] Zones = { "UTC", "Europe/Moscow", "America/New_York", "Australia/Lord_Howe", "Europe/Vienna", "Pacific/Kiritimati", "Pacific/Pago_Pago" };
        const BindingFlags Hid = BindingFlags.NonPublic | BindingFlags.Instance;
        public readonly List<string> Log = new List<string>();
        readonly Random r; readonly SortedDictionary<string, int> stats;
        readonly int seed;
        Dictionary<int, BsonDocument> model = new Dictionary<int, BsonDocument>();  // by n
        readonly Dictionary<string, (string Expr, bool Unique)> indexes = new Dictionary<string, (string, bool)>();
        bool pending; bool dateIds; bool legacy, narrow; int nextN = 1; int nextId = 1;
        Dictionary<int, BsonDocument> refs = new Dictionary<int, BsonDocument>();
        static readonly Collation Col = Collation.Default;

        public X3Run(int seed, SortedDictionary<string, int> stats) { this.seed = seed; r = new Random(seed); this.stats = stats; }

        void Stat(string s) { stats.TryGetValue(s, out var c); stats[s] = c + 1; }
        void Check(bool ok, string msg) { if (!ok) throw new Exception("MISMATCH " + msg); }
        T Pick<T>(params T[] a) => a[r.Next(a.Length)];
        bool P(double p) => r.NextDouble() < p;
        static DateTime U(long ticks) => new DateTime(ticks, DateTimeKind.Utc);
        static readonly long Hour = TimeSpan.TicksPerHour, Ms = TimeSpan.TicksPerMillisecond;

        // ---------- values
        DateTime Date()
        {
            if (narrow && P(.45)) return P(.5) ? DateTime.MaxValue : DateTime.MinValue;
            switch (r.Next(9))
            {
                case 0: return DateTime.MinValue;
                case 1: return DateTime.MaxValue;
                case 2: return U(r.Next(1, 27 * 4) * Hour / 4);
                case 3: return U(DateTime.MaxValue.Ticks / Ms * Ms - r.Next(0, 27 * 4) * Hour / 4);
                case 4: return new DateTime(2014, 10, 25, 20, 0, 0, DateTimeKind.Utc).AddMinutes(10 * r.Next(24));   // Moscow -> 22:00Z
                case 5: return new DateTime(2020, 11, 1, 4, 30, 0, DateTimeKind.Utc).AddMinutes(10 * r.Next(20));  // New York 5..7Z
                case 6: return new DateTime(2020, 4, 4, 14, 0, 0, DateTimeKind.Utc).AddMinutes(10 * r.Next(12));  // Lord Howe
                case 7: return new DateTime(2020, 10, 25, 0, 0, 0, DateTimeKind.Utc).AddMinutes(10 * r.Next(14)); // Vienna
                default: return new DateTime(2000 + r.Next(3), 1 + r.Next(3), 1 + r.Next(5), 0, 0, 0, DateTimeKind.Utc);
            }
        }
        BsonValue Any() { var x = r.Next(14); return x == 0 ? BsonValue.Null : x == 1 ? new BsonValue(r.Next(5)) : x == 2 ? new BsonValue("s" + r.Next(4)) : x == 3 ? new BsonArray { Date() } : new BsonValue(Date()); }
        BsonArray List() => new BsonArray(Enumerable.Range(0, r.Next(4)).Select(_ => Any()));
        BsonDocument NewDoc()
        {
            var doc = new BsonDocument { ["_id"] = NewId(), ["n"] = nextN++, ["t"] = Any(), ["u"] = Date(), ["s"] = "s" + r.Next(6),
                ["d"] = new BsonDocument { ["t"] = Any(), ["l"] = List() }, ["l"] = List(),
                ["items"] = new BsonArray(Enumerable.Range(0, r.Next(3)).Select(_ => (BsonValue)new BsonDocument { ["t"] = Date(), ["q"] = r.Next(3) })) };
            if (P(.15)) doc.Remove("t");
            if (P(.1)) doc["pad"] = new string('x', r.Next(3000));
            return doc;
        }
        BsonValue NewId() => dateIds && !P(.15) ? (P(.12) ? new BsonDocument { ["k"] = Date() } : P(.1) ? new BsonArray { Date(), 1 } : new BsonValue(Date())) : new BsonValue(nextId++);

        // ---------- canonical text, own view on dates
        static string Canon(BsonValue v)
        {
            if (v.IsDateTime) return "D" + v.UtcInstant.Ticks;
            if (v.IsDocument) return "{" + string.Join(",", v.AsDocument.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + ":" + Canon(x.Value))) + "}";
            if (v.IsArray) return "[" + string.Join(",", v.AsArray.Select(Canon)) + "]";
            if (v.IsNull) return "null";
            return v.Type + ":" + v.RawValue;
        }
        static BsonValue Map(BsonValue v, Func<DateTime, DateTime> f) =>
            v.IsDateTime ? new BsonValue(f(v.UtcInstant)) :
            v.IsDocument ? new BsonDocument(v.AsDocument.ToDictionary(x => x.Key, x => Map(x.Value, f))) :
            v.IsArray ? new BsonArray(v.AsArray.Select(x => Map(x, f))) : v;
        static BsonDocument Clone(BsonDocument d) => Map(d, x => x).AsDocument;
        static Dictionary<int, BsonDocument> Copy(Dictionary<int, BsonDocument> m) => m.ToDictionary(x => x.Key, x => x.Value);

        // the key of an earlier revision on a machine with this offset; ambiguous local times lose their pass
        static DateTime Old(DateTime d, int offset, TimeZoneInfo zone, bool local)
        {
            if (d == DateTime.MinValue) return offset < 0 ? U(-offset * Hour) : d;
            if (d == DateTime.MaxValue) return offset > 0 ? U(DateTime.MaxValue.Ticks / Ms * Ms - offset * Hour) : d;
            if (!local) return d;
            if (d.Year < 2 || d.Year > 9998) return U(Math.Max(1 * Hour, Math.Min(DateTime.MaxValue.Ticks / Ms * Ms - Hour, d.Ticks + (offset % 3) * Hour)));
            var l = DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(d, zone), DateTimeKind.Unspecified);
            return zone.IsAmbiguousTime(l) ? TimeZoneInfo.ConvertTimeToUtc(l, zone) : d;
        }

        internal static BsonValue V3Key(BsonValue k, int off, TimeZoneInfo zone) =>
            k.IsDateTime ? new BsonValue(k.UtcInstant == DateTime.MaxValue && off > 0 ? U(DateTime.MaxValue.Ticks - off * Hour) : k.UtcInstant == DateTime.MinValue && off < 0 ? U(-off * Hour) : k.UtcInstant)
            : k.IsDocument || k.IsArray ? Map(k, d => d.Year < 2 || d.Year > 9998 ? V3Key(d, off, zone).UtcInstant : DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(d, zone), DateTimeKind.Utc)) : k;

        // ---------- indexes and uniqueness in the model
        static IEnumerable<BsonValue> Keys(string expr, BsonDocument d) => BsonExpression.Create(expr).GetIndexKeys(d, Col).ToArray();
        bool Conflict(IEnumerable<BsonDocument> all, BsonDocument doc) => ConflictId(all, doc) || indexes.Values.Where(x => x.Unique).Any(ix =>
        {
            var mine = new HashSet<string>(Keys(ix.Expr, doc).Select(Canon));
            return all.Any(o => o["n"].AsInt32 != doc["n"].AsInt32 && Keys(ix.Expr, o).Any(k => mine.Contains(Canon(k))));
        });
        static bool ConflictId(IEnumerable<BsonDocument> all, BsonDocument doc) => all.Any(o => o["n"].AsInt32 != doc["n"].AsInt32 && Canon(o["_id"]) == Canon(doc["_id"]));
        bool HasDuplicates() => model.Values.Any(d => Conflict(model.Values, d));
        bool FuzzyUnique => pending && indexes.Any(x => x.Value.Unique && x.Key != "n");

        static readonly (string Name, string Expr)[] AllIndexes = {
            ("t", "$.t"), ("u", "$.u"), ("d", "$.d"), ("d_t", "$.d.t"), ("l", "$.l"), ("l_all", "$.l[*]"), ("d_l_all", "$.d.l[*]"), ("items_t", "$.items[*].t"), ("s", "$.s"),
            ("c1", "[$.t]"), ("c2", "$.n+1"), ("c3", "FIRST($.l[*])"), ("c4", "{a:$.u}"), ("c5", "UPPER($.s)"), ("c6", "YEAR($.u)"), ("c7", "HOUR($.u)"), ("c8", "$.items[@.q>0].t") };

        // ---------- building
        void Build(string file, bool twice, bool wrong, byte revision)
        {
            var offs = narrow ? new[] { Pick(-11, -5, -1, 1), Pick(3, 10, 14) } : new[] { Pick(-11, -5, -1, 0, 1, 3, 10, 14), Pick(-11, -5, 0, 3, 14) };
            var zone = TimeZoneInfo.FindSystemTimeZoneById(Pick("Europe/Moscow", "America/New_York", "Australia/Lord_Howe", "Europe/Vienna"));
            var localPass = P(.6);
            indexes["n"] = ("$.n", true);
            foreach (var ix in AllIndexes.Where(_ => P(.4))) indexes[ix.Name] = (ix.Expr, P(.12) && (ix.Name == "t" || ix.Name == "d" || ix.Name == "u"));
            var keys = new Dictionary<int, BsonDocument>();
            var count = narrow ? r.Next(1, 5) : P(.1) ? r.Next(150, 300) : r.Next(0, 45);
            for (var i = 0; i < count; i++)
            {
                var doc = NewDoc();
                var off = Pick(offs);
                var key = !wrong || P(.35) ? doc : Map(doc, x => Old(x, off, zone, localPass)).AsDocument;
                if (Conflict(model.Values, doc)) continue;
                if (Conflict(keys.Values, key)) { key = doc; if (Conflict(keys.Values, key)) continue; }
                model[doc["n"].AsInt32] = doc; keys[doc["n"].AsInt32] = key;
            }
            using (var engine = new LiteEngine(file))
            {
                var before = P(.5);
                void Indexes() { foreach (var ix in indexes) engine.EnsureIndex("rows", ix.Key, BsonExpression.Create(ix.Value.Expr), ix.Value.Unique); }
                if (before) Indexes();
                if (keys.Count > 0) engine.Insert("rows", keys.OrderBy(_ => r.Next()).Select(x => Clone(x.Value)).ToArray(), BsonAutoId.Int32);
                if (!before) Indexes();
                foreach (var x in keys) if (!ReferenceEquals(x.Value, model[x.Key])) IndexMigrationStaleKeys_Tests.RewriteDocument(engine, "rows", x.Value["_id"], Clone(model[x.Key]));
                if (wrong && P(.6)) { Stat("relinked"); RepeatedLocalHour_Tests.V3Relink(engine, "rows", k => V3Key(k, offs[0], zone), r.Next(3)); Log.Add("relinked"); }
                var ids = model.Values.Select(x => x["_id"]).ToArray();
                for (var i = 1; i <= 8 && ids.Length > 0; i++) refs[i] = new BsonDocument { ["_id"] = i, ["r"] = new BsonDocument { ["$id"] = Pick(ids), ["$ref"] = "rows" } };
                if (refs.Count > 0) engine.Insert("refs", refs.Values.Select(Clone).ToArray(), BsonAutoId.Int32);
                if (twice)
                {
                    engine.EnsureIndex("twice", "t", "$.t", true);
                    engine.Insert("twice", new[] { new BsonDocument { ["_id"] = 1, ["t"] = Old(DateTime.MaxValue, 5, zone, false) }, new BsonDocument { ["_id"] = 2, ["t"] = DateTime.MaxValue } }, BsonAutoId.Int32);
                    IndexMigrationStaleKeys_Tests.RewriteDocument(engine, "twice", 1, new BsonDocument { ["_id"] = 1, ["t"] = DateTime.MaxValue });
                }
                engine.Checkpoint();
            }
            OrderedIndexFixtures.SetRevision(file, null, revision);
            Log.Add($"build rows={model.Count} wrong={wrong} twice={twice} rev={revision} offs={offs[0]},{offs[1]} zone={zone.Id} local={localPass} ix={string.Join(" ", indexes.Select(x => x.Key + (x.Value.Unique ? "!" : "")))}");
        }

        public void Go()
        {
            dateIds = P(.55);
            narrow = P(.6); var twice = P(narrow ? .85 : .55); var wrong = twice || P(.8);
            var file = new TempFile();
            using var _ = file;
            legacy = !twice && P(.15); Build(file.Filename, twice, wrong, legacy ? (byte)0 : (byte)Pick(1, 2));
            var sessions = r.Next(1, 4);
            for (var i = 0; i < sessions; i++) Session(file.Filename, i == 0 && !narrow && P(.35), r.Next(6, 30));
            if (twice)
                using (var db = new LiteDatabase(file.Filename))
                    if (OrderedIndexFixtures.Pending(db)) db.GetCollection("twice").Delete(2);
            Session(file.Filename, false, 0);
            if (pending)
            {
                Check(HasDuplicates(), "still pending although nothing collides");
                Stat("stayedPending"); return;
            }
            Integrity(file.Filename);
            Session(file.Filename, false, r.Next(5, 20));
            Integrity(file.Filename);
            Stat("completed");
        }

        void Session(string file, bool readOnly, int ops)
        {
            var zone = Pick(Zones); var shared = !readOnly && P(.15); if (shared) Stat("shared");
            using var local = new LocalZone(zone);
            using var db = new LiteDatabase(new ConnectionString { Filename = file, ReadOnly = readOnly, Connection = shared ? ConnectionType.Shared : ConnectionType.Direct, LegacyIndexScan = readOnly && legacy });
            var utc = P(.5);
            if (!readOnly) db.UtcDate = utc;
            pending = OrderedIndexFixtures.Pending(db);
            Log.Add($"session zone={zone} ro={readOnly} utc={db.UtcDate} pending={pending}");
            Stat(pending ? "sessPending" : "sessCurrent");
            if (narrow && !shared && !readOnly && ops > 0) { Stat("narrow"); if (P(.6)) Transaction(db, true); else OlderReader(db); }
            else if (P(.5)) Full(db, model);
            for (var i = 0; i < ops; i++)
            {
                if (readOnly || P(.55)) { Query(db, model); continue; }
                if (shared) Change(db, false); else if (P(.2)) Transaction(db);
                else if (P(.12)) OlderReader(db);
                else Change(db, false);
                if (P(.2)) Full(db, model);
            }
            for (var i = 0; i < 4; i++) Query(db, model);
            Full(db, model);
        }

        void Transaction(LiteDatabase db, bool quiet = false)
        {
            var saved = Copy(model); var ix = indexes.ToArray(); var alive = true;
            Log.Add("BEGIN"); Check(db.BeginTrans(), "begin");
            if (quiet && P(.6)) Wipe(db);
            for (var i = r.Next(1, 6); i > 0 && alive; i--) { if (P(quiet ? .1 : .35)) Query(db, model); else alive = Change(db, true); }
            if (alive && P(.45)) { Log.Add("COMMIT"); Check(db.Commit(), "commit"); Stat("commit"); return; }
            Log.Add("ROLLBACK"); db.Rollback(); Stat("rollback");
            model = saved; indexes.Clear(); foreach (var x in ix) indexes[x.Key] = x.Value;
            for (var i = quiet ? 8 : 1; i > 0; i--) Query(db, model); Full(db, model);
        }

        void Wipe(LiteDatabase db)
        {
            Log.Add("wipe"); Stat("wipe"); var rows = db.GetCollection("rows"); var c = 0;
            if (P(.5)) c = rows.DeleteMany("$.n >= 0"); else foreach (var d in model.Values) c += rows.Delete(d["_id"]) ? 1 : 0;
            Check(c == model.Count, "wipe " + c); model = new Dictionary<int, BsonDocument>();
            for (var i = 0; i < 8; i++) Query(db, model);
        }

        void OlderReader(LiteDatabase db)
        {
            var old = Copy(model); Exception error = null;
            using var ready = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
            var peek = P(.5);
            Log.Add("older reader starts, peek=" + peek);
            var thread = new Thread(() =>
            {
                try
                {
                    db.BeginTrans();
                    if (peek) Query(db, old); else db.GetCollection("rows").FindById(-1);
                    ready.Set(); go.Wait();
                    for (var i = 0; i < 4; i++) Query(db, old);
                    Full(db, old);
                }
                catch (Exception e) { error = e; }
                finally { ready.Set(); try { db.Rollback(); } catch { } }
            });
            thread.Start(); ready.Wait();
            if (error == null) { if (narrow && P(.4)) Wipe(db); for (var i = r.Next(1, 4); i > 0; i--) { Change(db, false, false); if (P(.5)) Query(db, model); } }
            Log.Add("older reader queries"); go.Set(); thread.Join();
            if (error != null) throw new Exception("older reader: " + error, error);
            Stat("olderReader");
        }

        // ---------- changes. False: the engine threw, and the transaction is gone
        bool Change(LiteDatabase db, bool inTrans, bool ddl = true)
        {
            var rows = db.GetCollection("rows");
            var next = Copy(model);
            Action act; bool must = false, may = false; string what;
            var some = model.Count == 0 ? null : model.Values.ElementAt(r.Next(model.Count));
            switch (r.Next(some == null ? 2 : !ddl ? 10 : inTrans ? 11 : 13))
            {
                case 0: case 1:
                {
                    var doc = NewDoc();
                    if (some != null && P(.15)) doc["_id"] = some["_id"];
                    must = Conflict(model.Values, doc); var hard = ConflictId(model.Values, doc) || !FuzzyUnique && must;
                    may = pending && (HasDate(doc["_id"]) || FuzzyUnique); if (hard) may = false; else if (may) must = false;
                    next[doc["n"].AsInt32] = doc; what = "insert " + Canon(doc); act = () => rows.Insert(Clone(doc)); break;
                }
                case 2: case 3:
                {
                    var doc = NewDoc(); var hit = P(.7); var upsert = P(.5);
                    if (hit) doc["_id"] = some["_id"];
                    var target = model.Values.FirstOrDefault(x => Canon(x["_id"]) == Canon(doc["_id"]));
                    if (target != null) { doc["n"] = target["n"]; if (P(.3)) { doc["t"] = target["t"]; doc["u"] = target["u"]; doc["l"] = target["l"]; } }
                    if (target != null || upsert) next[doc["n"].AsInt32] = doc;
                    must = (target != null || upsert) && Conflict(model.Values, doc);
                    may = pending && (FuzzyUnique || target == null && upsert && HasDate(doc["_id"])); if (may) must = false;
                    what = (upsert ? "upsert " : "update ") + Canon(doc);
                    act = () => { var res = upsert ? rows.Upsert(Clone(doc)) : rows.Update(Clone(doc)); Check(res == (upsert ? target == null : target != null), what + " returned " + res); };
                    break;
                }
                case 4:
                {
                    // read, modify, write what the engine returned
                    may = FuzzyUnique; var u = Date(); var doc = Clone(some); doc["d"]["t"] = u; must = Conflict(model.Values, doc); if (may) must = false;
                    next[doc["n"].AsInt32] = doc; what = "read-modify-write " + Canon(some["_id"]);
                    act = () => { var read = rows.FindById(some["_id"]); Check(read != null, "FindById null"); read["d"]["t"] = u; Check(rows.Update(read), "update false"); }; break;
                }
                case 5: case 6:
                {
                    var id = P(.75) ? some["_id"] : NewId(); var found = model.Values.FirstOrDefault(x => Canon(x["_id"]) == Canon(id));
                    if (found != null) next.Remove(found["n"].AsInt32);
                    what = "delete " + Canon(id); act = () => Check(rows.Delete(id) == (found != null), "delete result"); break;
                }
                case 7:
                {
                    var p = Predicate(model); var hits = Filter(model, p); foreach (var h in hits) next.Remove(h["n"].AsInt32);
                    if (hits.Count > model.Count / 2 && P(.7)) return true;
                    what = "deleteMany " + Show(p); act = () => { var c = rows.DeleteMany(p); Check(c == hits.Count, $"deleteMany {c} expected {hits.Count}"); }; break;
                }
                case 8: case 9:
                {
                    var p = Predicate(model); var hits = Filter(model, p); var d = new BsonValue(Date()); BsonExpression tr; Action<BsonDocument> f;
                    switch (r.Next(4))
                    {
                        case 0: tr = BsonExpression.Create("{ t: @0 }", d); f = x => x["t"] = d; break;
                        case 1: tr = BsonExpression.Create("{ t: $.u }"); f = x => x["t"] = x["u"]; break;
                        case 2: tr = BsonExpression.Create("{ l: [$.u, @0], u: @0 }", d); f = x => { x["l"] = new BsonArray { x["u"], d }; x["u"] = d; }; break;
                        default: tr = BsonExpression.Create("{ s: 'z' }"); f = x => x["s"] = "z"; break;
                    }
                    foreach (var h in hits) { var c = Clone(h); f(c); next[c["n"].AsInt32] = c; }
                    may = indexes.Any(x => x.Value.Unique && x.Key != "n");
                    what = "updateMany " + tr.Source + " " + Canon(d) + " where " + Show(p);
                    act = () => { var c = rows.UpdateMany(tr, p); Check(c == hits.Count, $"updateMany {c} expected {hits.Count}"); }; break;
                }
                case 10:
                {
                    
                    var p = Predicate(model); var hits = Filter(model, p); what = "select into where " + Show(p);
                    act = () =>
                    {
                        if (inTrans) db.GetCollection("target").DeleteAll(); else db.DropCollection("target");
                        db.Execute("SELECT $ INTO target FROM rows WHERE " + p.Source, p.Parameters).ToList();
                        Same(db.GetCollection("target").FindAll().ToList(), hits, "select into");
                        foreach (var h in hits.Take(5)) Check(db.GetCollection("target").FindById(h["_id"]) != null, "target FindById " + Canon(h["_id"]));
                    }; break;
                }
                case 11:
                {
                    if (indexes.Count < 2) return true;
                    var name = indexes.Keys.Where(x => x != "n").ElementAt(r.Next(indexes.Count - 1)); indexes.Remove(name);
                    what = "drop index " + name; act = () => Check(rows.DropIndex(name), "drop index"); break;
                }
                default:
                {
                    var free = AllIndexes.Where(x => !indexes.ContainsKey(x.Name)).ToArray(); if (free.Length == 0) return true;
                    var ix = Pick(free); indexes[ix.Name] = (ix.Expr, false);
                    what = "ensure index " + ix.Name; act = () => Check(rows.EnsureIndex(ix.Name, BsonExpression.Create(ix.Expr)), "ensure index"); break;
                }
            }
            Log.Add(what); var op = what.Split(' ')[0];
            try { act(); }
            catch (LiteException e) when (e.ErrorCode == LiteException.INDEX_DUPLICATE_KEY)
            {
                Check(must || may, "unexpected duplicate key: " + e.Message); Stat(must ? "dupExpected" : "dupTolerated"); Log.Add("  -> duplicate key");
                return false;
            }
            Check(!must, "duplicate accepted"); model = next; Stat(op);
            if (!pending) Check(!HasDuplicates(), "duplicates in model");
            return true;
        }
        static bool HasDate(BsonValue v) => IndexDateKeys.HasDate(v);

        // ---------- predicates
        static string Show(BsonExpression p) => p.Source + " " + Canon(p.Parameters);
        BsonValue Const(Dictionary<int, BsonDocument> m, string path)
        {
            if (m.Count == 0 || P(.25)) return path.Contains("_id") ? NewId() : path == "$.d" ? new BsonDocument { ["t"] = Date(), ["l"] = List() } : path == "$.l" ? List() : path == "$.s" ? "s2" : path == "$.n" || path == "$.n+1" ? new BsonValue(r.Next(40)) : new BsonValue(Date());
            var v = BsonExpression.Create(path).Execute(m.Values.ElementAt(r.Next(m.Count)), Col).ToArray();
            return v.Length == 0 ? new BsonValue(Date()) : v[r.Next(v.Length)];
        }
        static readonly string[] Scalars = { "$._id", "$.t", "$.t", "$.u", "$.u", "$.d", "$.d.t", "$.l", "$.s", "$.n", "[$.t]", "{a:$.u}", "$.n+1", "FIRST($.l[*])", "UPPER($.s)" };
        static readonly string[] Multi = { "$.l[*]", "$.d.l[*]", "$.items[*].t", "$.items[@.q>0].t" };
        string Term(Dictionary<int, BsonDocument> m, BsonDocument args)
        {
            string A(BsonValue v) { var k = "p" + args.Count; args[k] = v; return "@" + k; }
            var multi = P(.3); var path = multi ? Pick(Multi) : Pick(Scalars);
            string[] known; lock (indexes) known = indexes.Values.Select(x => x.Expr).Where(x => (multi ? Multi : Scalars).Contains(x)).ToArray();
            if (known.Length > 0 && P(.7)) path = Pick(known); var any = multi ? Pick(" ANY ", " ANY ", " ANY ", " ALL ") : " ";
            var op = Pick("=", "=", "=", "<", "<=", ">", ">=", "!=", "BETWEEN", "IN");
            if (op == "BETWEEN") { var a = Const(m, path); var b = Const(m, path); if (P(.85) && a.CompareTo(b, Col) > 0) (a, b) = (b, a); return $"{path}{any}BETWEEN {A(a)} AND {A(b)}"; }
            if (op == "IN") return $"{path}{any}IN {A(new BsonArray(Enumerable.Range(0, r.Next(4)).Select(_ => Const(m, path))))}";
            if (!multi && P(.15)) return $"{A(Const(m, path))} {op} {path}";
            if (!multi && P(.08)) return $"$.t {op} $.u";
            return $"{path}{any}{op} {A(Const(m, path))}";
        }
        BsonExpression Predicate(Dictionary<int, BsonDocument> m)
        {
            var args = new BsonDocument(); var s = "(" + Term(m, args) + ")";
            var and = P(.6); for (var i = Pick(0, 0, 0, 1, 1, 2, 3); i > 0; i--) { var t = "(" + Term(m, args) + ")"; s = and || P(.5) ? $"{s} AND {t}" : $"({s} OR {t})"; }
            return BsonExpression.Create(s, args);
        }
        static List<BsonDocument> Filter(Dictionary<int, BsonDocument> m, BsonExpression p) =>
            p == null ? m.Values.ToList() : m.Values.Where(x => { var v = p.ExecuteScalar(x, Col); return v.IsBoolean && v.AsBoolean; }).ToList();

        void Same(IEnumerable<BsonDocument> got, IEnumerable<BsonDocument> want, string what) => SameText(got.Select(x => Canon(x)), want.Select(x => Canon(x)), what);
        void SameText(IEnumerable<string> got, IEnumerable<string> want, string what)
        {
            var g = got.OrderBy(x => x, StringComparer.Ordinal).ToList(); var w = want.OrderBy(x => x, StringComparer.Ordinal).ToList();
            if (!g.SequenceEqual(w)) throw new Exception($"MISMATCH {what}: got {g.Count} want {w.Count}\n  extra: {string.Join("\n         ", g.Except(w).Take(3))}\n  missing: {string.Join("\n         ", w.Except(g).Take(3))}");
        }

        void Full(LiteDatabase db, Dictionary<int, BsonDocument> m)
        {
            var rows = db.GetCollection("rows");
            Same(rows.FindAll().ToList(), m.Values, "FindAll"); Check(rows.Count() == m.Count, "Count");
            foreach (var d in m.Values.Take(60)) { var f = rows.FindById(d["_id"]); Check(f != null && Canon(f) == Canon(d), "FindById " + Canon(d["_id"]) + " got " + (f == null ? "null" : Canon(f))); }
            if (P(.4) && refs.Count > 0)
            {
                Stat("include");
                foreach (var x in db.GetCollection("refs").Query().Include("$.r").ToList())
                {
                    var id = refs[x["_id"].AsInt32]["r"]["$id"]; var want = m.Values.FirstOrDefault(y => Canon(y["_id"]) == Canon(id));
                    if (want == null) Check(!x["r"].IsDocument || !x["r"].AsDocument.ContainsKey("n"), "include of a missing row " + Canon(x));
                    else Check(Canon(new BsonDocument(x["r"].AsDocument.Where(y => y.Key != "$id").ToDictionary(y => y.Key, y => y.Value))) == Canon(want), "include " + Canon(id) + " got " + Canon(x["r"]));
                }
            }
        }

        void Query(LiteDatabase db, Dictionary<int, BsonDocument> m)
        {
            var rows = db.GetCollection("rows"); var p = P(.15) ? null : Predicate(m); var want = Filter(m, p); var kind = r.Next(9);
            var order = Pick(Scalars); if (P(.5)) order = Pick(indexes.Values.Select(x => x.Expr).Where(x => Scalars.Contains(x)).ToArray()); var desc = P(.5); var what = $"query {kind} where {(p == null ? "-" : Show(p))} order {order} desc={desc}";
            lock (Log) Log.Add(what);
            ILiteQueryable<BsonDocument> Q() { var q = rows.Query(); return p == null ? q : q.Where(p); }
            try { what += " plan=" + Q().GetPlan()["index"].ToString(); } catch (Exception e) { throw new Exception("plan failed: " + what, e); }
            Stat("query"); if (what.Contains("plan={\"name\":\"_id\"")) Stat("planPk"); else Stat("planOther");
            BsonValue Key(BsonDocument x, string e) => BsonExpression.Create(e).ExecuteScalar(x, Col);
            switch (kind)
            {
                case 0: case 1: Same(Q().ToList(), want, what); break;
                case 2: Check(Q().Count() == want.Count, what + " count " + Q().Count() + " want " + want.Count); Check(Q().Exists() == want.Count > 0, what + " exists"); break;
                case 3: case 4:
                {
                    var two = P(.4); var all = want.Select(x => (K: Key(x, order), N: x)).ToList();
                    var sorted = (desc ? all.OrderByDescending(x => x.K, Comparer<BsonValue>.Create((a, b) => a.CompareTo(b, Col))) : all.OrderBy(x => x.K, Comparer<BsonValue>.Create((a, b) => a.CompareTo(b, Col)))).ThenBy(x => x.N["n"].AsInt32).Select(x => x.N).ToList();
                    var skip = P(.3) ? r.Next(5) : 0; var take = P(.4) ? r.Next(1, 8) : int.MaxValue;
                    var q = Q().OrderBy(BsonExpression.Create(order), desc ? -1 : 1); if (two) q = q.ThenBy("$.n");
                    ILiteQueryableResult<BsonDocument> res = q; if (skip > 0) res = q.Offset(skip); if (take != int.MaxValue) res = res.Limit(take);
                    var got = res.ToList(); var exp = sorted.Skip(skip).Take(take).ToList();
                    if (two) Check(got.Select(x => Canon(x)).SequenceEqual(exp.Select(x => Canon(x))), what + $" ordered by two, skip {skip} take {take}: {string.Join(",", got.Select(x => x["n"]))} want {string.Join(",", exp.Select(x => x["n"]))}");
                    else { Check(got.Select(x => Canon(Key(x, order))).SequenceEqual(exp.Select(x => Canon(Key(x, order)))), what + $" ordered, skip {skip} take {take}: {string.Join(",", got.Select(x => x["n"]))} want {string.Join(",", exp.Select(x => x["n"]))}");
                        var set = new HashSet<string>(want.Select(x => Canon(x))); Check(got.All(x => set.Contains(Canon(x))) && got.Select(x => x["n"].AsInt32).Distinct().Count() == got.Count, what + " rows"); }
                    break;
                }
                case 5:
                {
                    var f = Pick("_id", "t", "u", "l", "d");
                    var got = Q().Select($"{{ v: $.{f} }}").ToList().Select(x => Canon(x["v"])); SameText(got, want.Select(x => Canon(x[f])), what + " select " + f); 
                    var one = db.Execute($"SELECT $.{f} FROM rows" + (p == null ? "" : " WHERE " + p.Source), p?.Parameters ?? new BsonDocument()).ToList().Select(x => Canon(x.AsDocument[f]));
                    SameText(one, want.Select(x => Canon(x[f])), what + " sql select " + f); break;
                }
                case 6: case 7:
                {
                    var g = Pick("$._id", "$.t", "$.u", "$.d", "$.d.t", "$.l", "$.s", "[$.t]", "{a:$.u}");
                    var got = db.Execute($"SELECT {{ k: @key, c: COUNT(*), m: MIN(*.u), x: MAX(*.u) }} FROM rows" + (p == null ? "" : " WHERE " + p.Source) + " GROUP BY " + g, p?.Parameters ?? new BsonDocument()).ToList();
                    SameText(got.Select(x => Canon(x["k"]) + "#" + x["c"].AsInt32 + Canon(x["m"]) + Canon(x["x"])),
                        want.GroupBy(x => Canon(Key(x, g))).Select(x => x.Key + "#" + x.Count() + "D" + x.Min(y => y["u"].UtcInstant.Ticks) + "D" + x.Max(y => y["u"].UtcInstant.Ticks)), what + " group " + g); break;
                }
                default:
                {
                    if (want.Count == 0) break;
                    var got = db.Execute("SELECT { a: MIN(*.u), b: MAX(*.u), c: COUNT(*) } FROM rows" + (p == null ? "" : " WHERE " + p.Source), p?.Parameters ?? new BsonDocument()).ToList().Single();
                    Check(got["a"].UtcInstant.Ticks == want.Min(x => x["u"].UtcInstant.Ticks) && got["b"].UtcInstant.Ticks == want.Max(x => x["u"].UtcInstant.Ticks) && got["c"].AsInt32 == want.Count, what + " aggregate " + got); break;
                }
            }
        }

        // ---------- index integrity
        void Integrity(string file)
        {
            Log.Add("integrity"); Stat("integrity");
            using var engine = new LiteEngine(file);
            Func<TransactionService, bool> f = t =>
            {
                var snapshot = t.CreateSnapshot(LockMode.Read, "rows", false);
                if (snapshot.CollectionPage == null) { Check(model.Count == 0, "no collection"); return true; }
                var ixs = new IndexService(snapshot, Col, uint.MaxValue); var data = new DataService(snapshot, uint.MaxValue);
                var pk = snapshot.CollectionPage.PK; var docs = new Dictionary<PageAddress, BsonDocument>(); var lists = new Dictionary<PageAddress, HashSet<PageAddress>>();
                Check(snapshot.CollectionPage.GetCollectionIndexes().Select(x => x.Name).Where(x => x != "_id").OrderBy(x => x).SequenceEqual(indexes.Keys.OrderBy(x => x)), "index names");
                foreach (var n in ixs.FindAll(pk, LiteDB.Query.Ascending).ToList())
                {
                    using (var reader = new BufferReader(data.Read(n.DataBlock), true)) docs[n.DataBlock] = data.ReadDocument(reader, null, true, n.DataBlock).GetValue();
                    lists[n.DataBlock] = new HashSet<PageAddress>(ixs.GetNodeList(n.Position).Select(x => x.Position));
                }
                Same(docs.Values, model.Values, "integrity documents");
                var seen = 0;
                foreach (var ix in snapshot.CollectionPage.GetCollectionIndexes())
                {
                    var levels = new List<List<PageAddress>>(); var byAddress = new Dictionary<PageAddress, IndexNode>();
                    var head = ixs.GetNode(ix.Head); var tail = ixs.GetNode(ix.Tail);
                    for (byte l = 0; l < Constants.MAX_LEVEL_LENGTH; l++)
                    {
                        var list = new List<PageAddress>(); var prev = head; var cur = ixs.GetNode(head.Next[l]);
                        while (cur != null && !cur.Position.Equals(ix.Tail))
                        {
                            Check(cur.Prev[l].Equals(prev.Position), $"{ix.Name} level {l} prev link");
                            Check(cur.Levels > l && cur.Slot == ix.Slot, $"{ix.Name} level {l} node levels/slot");
                            if (!prev.Position.Equals(ix.Head)) { var c = prev.Key.CompareTo(cur.Key, Col); Check(ix.Unique ? c < 0 : c <= 0, $"{ix.Name} level {l} order {Canon(prev.Key)} {Canon(cur.Key)}"); }
                            list.Add(cur.Position); byAddress[cur.Position] = cur; Check(list.Count < 100000, "loop"); prev = cur; cur = ixs.GetNode(cur.Next[l]);
                        }
                        Check(list.Count == 0 && head.Next[l].IsEmpty && tail.Prev[l].IsEmpty || cur != null && tail.Prev[l].Equals(prev.Position), $"{ix.Name} level {l} tail link"); levels.Add(list);
                    }
                    for (var l = 1; l < levels.Count; l++) Check(levels[l].SequenceEqual(levels[0].Where(a => byAddress[a].Levels > l)), $"{ix.Name} level {l} is not the subsequence");
                    var expr = ix.Name == "_id" ? "$._id" : indexes[ix.Name].Expr; seen += levels[0].Count;
                    if (ix.Name != "c6" && ix.Name != "c7")
                        SameText(levels[0].Select(a => docs[byAddress[a].DataBlock]["n"].AsInt32 + "|" + Canon(byAddress[a].Key)), docs.Values.SelectMany(d => Keys(expr, d).Select(k => d["n"].AsInt32 + "|" + Canon(k))), "integrity keys " + ix.Name);
                    foreach (var a in levels[0]) Check(lists[byAddress[a].DataBlock].Contains(a), ix.Name + " node is not in the list of its document");
                }
                Check(seen == lists.Values.Sum(x => x.Count), "orphan nodes in lists");
                return true;
            };
            try { typeof(LiteEngine).GetMethod("AutoTransaction", Hid).MakeGenericMethod(typeof(bool)).Invoke(engine, new object[] { f }); }
            catch (TargetInvocationException e) { throw new Exception(e.InnerException.Message, e.InnerException); }
        }
    }
}
