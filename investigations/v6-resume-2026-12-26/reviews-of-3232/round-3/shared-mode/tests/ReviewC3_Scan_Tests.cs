using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Engine
{
    public class ReviewC3_Scan_Tests
    {
        private readonly ITestOutputHelper _out;
        public ReviewC3_Scan_Tests(ITestOutputHelper o) => _out = o;

        class Q
        {
            public string Name; public Func<ILiteQueryable<BsonDocument>, ILiteQueryableResult<BsonDocument>> Build;
            public Func<BsonDocument, bool> Match; public string Kind = "full"; public Func<BsonDocument, IComparable> Order; public bool Desc;
            public int Limit = -1, Offset = 0; public bool Inc; public string[] Index = new string[0];
        }

        static readonly Q[] Qs = Make().ToArray();
        static IEnumerable<Q> Make()
        {
            IComparable I(BsonDocument d, string f) => d[f].AsInt32;
            yield return new Q { Name = "all", Build = x => x, Match = d => true };
            yield return new Q { Name = "pk-asc", Build = x => x.Where("_id >= 20"), Match = d => d["_id"] >= 20, Order = d => I(d, "_id") };
            yield return new Q { Name = "pk-desc", Build = x => x.OrderByDescending("_id"), Match = d => true, Order = d => I(d, "_id"), Desc = true };
            yield return new Q { Name = "pk-between-desc", Build = x => x.Where("_id > 10 AND _id < 120").OrderByDescending("_id"), Match = d => d["_id"] > 10 && d["_id"] < 120, Order = d => I(d, "_id"), Desc = true };
            yield return new Q { Name = "uq-in", Build = x => x.Where("uq IN " + JsonSerializer.Serialize(new BsonArray(Enumerable.Range(1, 60).Select(i => new BsonValue(i * 2 * 7919 % 100003))))), Match = d => Enumerable.Range(1, 60).Any(i => d["uq"] == i * 2 * 7919 % 100003) };
            yield return new Q { Name = "pk-in", Build = x => x.Where("_id IN [3,5,8,9,10,11,12,40,41,42,43,44,45,100,101,102]"), Match = d => new[] { 3, 5, 8, 9, 10, 11, 12, 40, 41, 42, 43, 44, 45, 100, 101, 102 }.Contains(d["_id"].AsInt32) };
            yield return new Q { Name = "uniq-asc", Build = x => x.OrderBy("uq"), Match = d => true, Order = d => I(d, "uq") };
            yield return new Q { Name = "uniq-desc", Build = x => x.Where("uq > 50").OrderByDescending("uq"), Match = d => d["uq"] > 50, Order = d => I(d, "uq"), Desc = true };
            yield return new Q { Name = "rank-asc", Build = x => x.OrderBy("rank"), Match = d => true, Order = d => I(d, "rank"), Index = new[] { "rank" } };
            yield return new Q { Name = "rank-desc", Build = x => x.Where("rank >= 10").OrderByDescending("rank"), Match = d => d["rank"] >= 10, Order = d => I(d, "rank"), Desc = true, Index = new[] { "rank" } };
            yield return new Q { Name = "rank-ne", Build = x => x.Where("rank != 7"), Match = d => d["rank"] != 7, Index = new[] { "rank" } };
            yield return new Q { Name = "same-eq", Build = x => x.Where("same = 2"), Match = d => d["same"] == 2, Index = new[] { "same" } };
            yield return new Q { Name = "same-in-desc", Build = x => x.Where("same IN [0,2,3]").OrderByDescending("same"), Match = d => new[] { 0, 2, 3 }.Contains(d["same"].AsInt32), Order = d => I(d, "same"), Desc = true, Index = new[] { "same" } };
            yield return new Q { Name = "same-or", Build = x => x.Where("same < 1 OR same > 2"), Match = d => d["same"] < 1 || d["same"] > 2, Index = new[] { "same" } };
            yield return new Q { Name = "name-like", Build = x => x.Where("name LIKE 'n1%'"), Match = d => d["name"].AsString.StartsWith("n1"), Index = new[] { "name" } };
            yield return new Q { Name = "name-like-desc", Build = x => x.Where("name LIKE 'n%'").OrderByDescending("name"), Match = d => true, Order = d => d["name"].AsString, Desc = true, Index = new[] { "name" } };
            yield return new Q { Name = "name-like-mid", Build = x => x.Where("name LIKE 'n%5%'"), Match = d => d["name"].AsString.Contains("5"), Index = new[] { "name" } };
            yield return new Q { Name = "tags-any", Build = x => x.Where("tags[*] ANY >= 5"), Match = d => d["tags"].AsArray.Any(t => t >= 5), Index = new[] { "tags" } };
            yield return new Q { Name = "tags-eq", Build = x => x.Where("tags[*] ANY = 9"), Match = d => d["tags"].AsArray.Any(t => t == 9), Index = new[] { "tags" } };
            yield return new Q { Name = "filter", Build = x => x.Where("plain % 3 != 0"), Match = d => d["plain"].AsInt32 % 3 != 0 };
            yield return new Q { Name = "sort", Build = x => x.OrderBy("plain"), Match = d => true, Order = d => I(d, "plain") };
            yield return new Q { Name = "sort-filter-desc", Build = x => x.Where("rank > 5").OrderByDescending("plain"), Match = d => d["rank"] > 5, Order = d => I(d, "plain"), Desc = true, Index = new[] { "rank" } };
            yield return new Q { Name = "sort-two", Build = x => x.OrderBy("same + 1").ThenByDescending("plain"), Match = d => true, Order = d => d["same"].AsInt32 * 10000 - d["plain"].AsInt32, Index = new[] { "same" } };
            yield return new Q { Name = "sort-limit", Build = x => x.OrderBy("plain").Skip(5).Limit(60), Match = d => true, Order = d => I(d, "plain"), Limit = 60, Offset = 5 };
            yield return new Q { Name = "scan-limit", Build = x => x.Where("rank > 3").OrderBy("rank").Skip(3).Limit(50), Match = d => d["rank"] > 3, Kind = "loose", Limit = 50, Index = new[] { "rank" } };
            yield return new Q { Name = "include", Build = x => x.Include("other").OrderBy("rank"), Match = d => true, Order = d => I(d, "rank"), Inc = true, Index = new[] { "rank" } };
            yield return new Q { Name = "include-sort", Build = x => x.Include("other").OrderBy("other.v"), Match = d => true, Inc = true };
            yield return new Q { Name = "key-id", Build = x => x.Select("{ _id }"), Match = d => true, Kind = "key" };
            yield return new Q { Name = "key-uq-sort", Build = x => x.OrderBy("uq % 13").Select("{ uq }"), Match = d => true, Kind = "uq" };
            yield return new Q { Name = "proj", Build = x => x.Where("plain > 4").OrderBy("rank").Select("{ _id, v: plain }"), Match = d => d["plain"] > 4, Kind = "proj", Index = new[] { "rank" } };
            yield return new Q { Name = "group", Build = x => x.GroupBy("same").Select("{ k: @key, ids: ARRAY(*._id), n: COUNT(*) }"), Match = d => true, Kind = "group:same", Index = new[] { "same" } };
            yield return new Q { Name = "group-plain", Build = x => x.GroupBy("grp").Select("{ k: @key, ids: ARRAY(*._id), n: COUNT(*) }"), Match = d => true, Kind = "group:grp" };
            yield return new Q { Name = "group-having", Build = x => x.Where("rank >= 0").GroupBy("grp").Having("COUNT(*) > 0").Select("{ k: @key, ids: ARRAY(*._id), n: MAX(*.plain) }"), Match = d => d["rank"] >= 0, Kind = "group:grp", Index = new[] { "rank" } };
        }

        class Open
        {
            public Q Q; public IBsonDataReader R; public Dictionary<int, BsonDocument> Start; public HashSet<int> Touched = new HashSet<int>(); public HashSet<int> Got = new HashSet<int>();
            public List<int> Order = new List<int>(); public int Rows; public bool Pinned; public bool Dropped; public HashSet<int> Reborn = new HashSet<int>();
            public Dictionary<int, BsonDocument> First;
        }

        Random R; int nextId; int uq;
        BsonDocument Doc(int id)
        {
            var size = R.Next(20) == 0 ? R.Next(9000, 20000) : R.Next(3) == 0 ? R.Next(500, 3000) : R.Next(5, 200);
            var d = new BsonDocument { ["_id"] = id, ["rank"] = R.Next(0, 100), ["same"] = R.Next(0, 5), ["uq"] = ++uq * 7919 % 100003, ["plain"] = id * 31 % 1009, ["grp"] = R.Next(0, 25),
                ["name"] = "n" + R.Next(0, 300) + "_" + id, ["tags"] = new BsonArray(Enumerable.Range(0, R.Next(1, 6)).Select(_ => new BsonValue(R.Next(0, 20)))),
                ["other"] = new BsonDocument { ["$id"] = R.Next(1, 30), ["$ref"] = "others" }, ["text"] = new string((char)('a' + R.Next(26)), size) };
            if (R.Next(3) == 0) d["x" + R.Next(6)] = R.Next();
            return d;
        }

        static readonly string[] IndexNames = { "rank", "same", "name", "tags" };
        static void Ensure(ILiteCollection<BsonDocument> c, string n) { if (n == "tags") c.EnsureIndex("tags", "tags[*]"); else c.EnsureIndex(n, n); }

        static int Env(string n, int d) => int.TryParse(Environment.GetEnvironmentVariable(n), out var v) ? v : d;

        [Theory]
        [InlineData("direct", true)]
        [InlineData("direct", false)]
        [InlineData("shared", true)]
        [InlineData("shared", false)]
        public void Model(string mode, bool handle)
        {
            var seeds = Env("C3_SEEDS", 40); var from = Env("C3_FROM", 0);
            var errors = new List<string>(); int spills = 0, reads = 0;
            for (var seed = from; seed < from + seeds; seed++)
            {
                try { Run(mode, handle, seed, ref spills, ref reads); }
                catch (Exception e) { errors.Add($"seed {seed}: {e.GetType().Name} {e.Message}\n{string.Join("\n", (e.StackTrace ?? "").Split('\n').Take(14))}"); }
            }
            _out.WriteLine($"{mode} handle={handle} seeds={seeds} rows={reads} errors={errors.Count}");
            Assert.True(errors.Count == 0, errors.Count + " errors\n" + string.Join("\n\n", errors.Take(6)));
        }

        void Check(bool c, string m) { if (!c) throw new InvalidOperationException("CHECK " + m); }

        void Run(string mode, bool handle, int seed, ref int spills, ref int reads)
        {
            R = new Random(seed); nextId = 1; uq = 0;
            using var file = new TempFile();
            using var db = new LiteDatabase($"filename={file.Filename};connection={mode}");
            var baseline = new Dictionary<int, BsonDocument>();
            var n = R.Next(5, 260);
            {
                var c = db.GetCollection("rows");
                foreach (var i in IndexNames) Ensure(c, i);
                c.EnsureIndex("uq", "uq", true);
                var docs = Enumerable.Range(0, n).Select(_ => Doc(nextId++)).ToList();
                if (R.Next(2) == 0) c.Insert(docs); else c.Insert(docs.OrderBy(_ => R.Next()));
                foreach (var d in docs) baseline[d["_id"].AsInt32] = d;
                db.GetCollection("others").Insert(Enumerable.Range(1, 29).Select(i => new BsonDocument { ["_id"] = i, ["v"] = i * 7 % 29 }));
            }
            var model = baseline.ToDictionary(x => x.Key, x => x.Value);
            var others = new HashSet<int>(); // touched others
            var tx = handle ? db.BeginTransaction() : null;
            if (!handle) Check(db.BeginTrans(), "begin");
            var rows = tx?.GetCollection("rows") ?? db.GetCollection("rows");
            var oth = tx?.GetCollection("others") ?? db.GetCollection("others");
            var open = new List<Open>(); var wrote = false; var log = new StringBuilder();
            var indexes = new HashSet<string>(IndexNames);
            var small = R.Next(3) != 0;
            var allowDrop = !handle && R.Next(4) == 0;
            void Limit()
            {
                if (!small || mode != "direct") return;
                var eng = db.GetType().GetField("_engine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(db) as LiteEngine;
                foreach (var t in eng.GetMonitor().GetTransactionsSnapshot()) t.MaxTransactionSize = 1 + seed % 12;
            }
            Limit();
            void Touch(int id) { foreach (var o in open) o.Touched.Add(id); }
            void OpenOne()
            {
                var q = Qs[R.Next(Qs.Length)];
                log.Append($" open:{q.Name}");
                var o = new Open { Q = q, Start = model.ToDictionary(x => x.Key, x => x.Value), Pinned = !wrote, First = model.ToDictionary(x => x.Key, x => x.Value) };
                o.R = q.Build(rows.Query()).ExecuteReader();
                open.Add(o);
            }
            void VerifyDoc(Open o, BsonDocument got, bool first)
            {
                var id = got["_id"].AsInt32;
                var src = o.Pinned || (first) ? o.First : model;
                Check(o.Got.Add(id) || o.Reborn.Contains(id), $"{o.Q.Name}: {id} twice pinned={o.Pinned}{log}");
                o.Order.Add(id);
                Check(src.TryGetValue(id, out var want), $"{o.Q.Name}: {id} returned but deleted, row {o.Rows}{log}");
                if (o.Q.Kind == "proj") { Check(got["v"] == want["plain"], $"{o.Q.Name}: proj content"); return; }
                if (o.Q.Kind == "key") return;
                var g = new BsonDocument(got.Where(k => k.Key != "other").ToDictionary(k => k.Key, k => k.Value));
                var w = new BsonDocument(want.Where(k => k.Key != "other").ToDictionary(k => k.Key, k => k.Value));
                Check(g == w, $"{o.Q.Name}: {id} content differs row {o.Rows} pinned={o.Pinned}\n{Short(g)}\n{Short(w)}{log}");
                if (o.Q.Inc) { var r = got["other"].AsDocument; Check(r["$id"] == want["other"]["$id"], "include id"); if (!others.Contains(r["$id"].AsInt32)) Check(r["v"] == r["$id"].AsInt32 * 7 % 29, "include v"); }
            }
            string Short(BsonDocument d) { var s = JsonSerializer.Serialize(d); return s.Length > 300 ? s.Substring(0, 300) + "#" + s.Length : s; }
            bool ReadOne(Open o, ref int cnt)
            {
                bool ok;
                try { ok = o.R.Read(); }
                catch (LiteException e) when (o.Dropped && !e.Message.Contains("footer") && !e.Message.Contains("loop") && !e.Message.Contains("ASSERT")) { log.Append($" dropped:{o.Q.Name}"); o.R.Dispose(); open.Remove(o); return false; }
                if (!ok) { Finish(o); open.Remove(o); o.R.Dispose(); return false; }
                cnt++; o.Rows++;
                Check(o.Rows < 6000, "endless " + o.Q.Name);
                var cur = o.R.Current.AsDocument;
                if (o.Q.Kind == "uq")
                {
                    var src = o.Pinned || o.Rows == 1 ? o.First : model;
                    var hit = src.Values.Where(d => d["uq"] == cur["uq"]).ToArray();
                    Check(hit.Length == 1, $"uq {cur["uq"]} not in model{log}");
                    var id = hit[0]["_id"].AsInt32; Check(o.Got.Add(id) || o.Reborn.Contains(id), "uq twice"); 
                }
                else if (o.Q.Kind.StartsWith("group:"))
                {
                    var f = o.Q.Kind.Substring(6);
                    foreach (var v in cur["ids"].AsArray)
                    {
                        var id = v.AsInt32;
                        Check(o.Got.Add(id) || o.Reborn.Contains(id) , $"{o.Q.Name}: {id} twice in groups pinned={o.Pinned} touched={o.Touched.Contains(id)}{log}");
                        if (!o.Touched.Contains(id) || o.Pinned) Check(o.Start.TryGetValue(id, out var d) && d[f] == cur["k"], $"{o.Q.Name}: {id} wrong group{log}");
                        else if (o.Rows > 1) Check(model.ContainsKey(id), $"{o.Q.Name}: {id} grouped but deleted{log}");
                    }
                }
                else VerifyDoc(o, cur, o.Rows == 1);
                return true;
            }
            void Finish(Open o)
            {
                var must = o.Start.Values.Where(o.Q.Match).ToList();
                if (o.Q.Kind == "loose") { Check(o.Rows <= o.Q.Limit, "limit"); if (o.Touched.Count == 0 || o.Pinned) Check(o.Rows == Math.Min(o.Q.Limit, Math.Max(0, must.Count - 3)), "limit count"); return; }
                if (o.Q.Limit >= 0) must = must.OrderBy(o.Q.Order).Skip(o.Q.Offset).Take(o.Q.Limit).ToList();
                foreach (var d in must.Where(d => o.Pinned || !o.Touched.Contains(d["_id"].AsInt32)))
                    Check(o.Got.Contains(d["_id"].AsInt32), $"{o.Q.Name}: {d["_id"]} missing, got {o.Got.Count} of {must.Count}, pinned={o.Pinned}{log}");
                if (o.Pinned || o.Touched.Count == 0) Check(o.Got.Count == must.Count, $"{o.Q.Name}: count {o.Got.Count} vs {must.Count}");
                foreach (var id in o.Got.Where(id => o.Start.ContainsKey(id) && !o.Touched.Contains(id))) Check(o.Q.Match(o.Start[id]), $"{o.Q.Name}: {id} does not match");
                if (o.Q.Order != null && o.Q.Kind == "full")
                {
                    var keys = o.Order.Where(id => o.Pinned || (!o.Touched.Contains(id) && o.Start.ContainsKey(id))).Select(id => o.Q.Order(o.Start[id])).ToList();
                    for (var i = 1; i < keys.Count; i++)
                    {
                        var c = keys[i] is string s ? string.Compare((string)keys[i - 1], s, StringComparison.OrdinalIgnoreCase) : keys[i - 1].CompareTo(keys[i]);
                        if (keys[i] is string) continue;
                        Check(o.Q.Desc ? c >= 0 : c <= 0, $"{o.Q.Name}: order{log}");
                    }
                }
            }
            int Pick()
            {
                // near the last returned document of some reader, or anywhere
                if (model.Count == 0) return -1;
                var o = open.Where(x => x.Order.Count > 0).OrderBy(_ => R.Next()).FirstOrDefault();
                if (o != null && R.Next(3) != 0)
                {
                    var at = o.Order[o.Order.Count - 1];
                    if (R.Next(4) == 0 && model.ContainsKey(at)) return at;
                    if (o.Q.Order != null && o.Start.TryGetValue(at, out var ad))
                    {
                        var list = model.Values.OrderBy(o.Q.Order).Select(d => d["_id"].AsInt32).ToList(); var i = list.IndexOf(at);
                        if (i >= 0) return list[Math.Max(0, Math.Min(list.Count - 1, i + R.Next(-3, 4)))];
                    }
                    var near = at + R.Next(-3, 4); if (model.ContainsKey(near)) return near;
                }
                return model.Keys.ElementAt(R.Next(model.Count));
            }
            void Change()
            {
                var op = R.Next(100);
                log.Append(" op" + op);
                if (!(op >= 86 && op < 93) && !(op >= 94 && !allowDrop) && op < 97 && (model.Count > 0 || (op >= 60 && op < 75))) wrote = true;
                if (op < 28) { var id = Pick(); if (id < 0) return; Check(rows.Delete(id), "del"); model.Remove(id); Touch(id); }
                else if (op < 60) { var id = Pick(); if (id < 0) return; var d = Doc(id); if (R.Next(2) == 0) d["uq"] = model[id]["uq"]; if (R.Next(3) == 0) { d["rank"] = model[id]["rank"]; d["same"] = model[id]["same"]; } Check(rows.Update(d), "upd"); model[id] = d; Touch(id); }
                else if (op < 75) { var k = R.Next(1, 6); for (var i = 0; i < k; i++) { var d = Doc(nextId++); rows.Insert(d); model[d["_id"].AsInt32] = d; Touch(d["_id"].AsInt32); foreach (var o in open) o.Reborn.Add(d["_id"].AsInt32); } }
                else if (op < 80) { var id = Pick(); if (id < 0) return; rows.Delete(id); var d = Doc(id); rows.Insert(d); model[id] = d; Touch(id); foreach (var o in open) o.Reborn.Add(id); }
                else if (op < 86) { var a = R.Next(0, 100); var b = a + R.Next(0, 8); var hit = model.Values.Where(d => d["rank"] >= a && d["rank"] <= b).Select(d => d["_id"].AsInt32).ToList(); Check(rows.DeleteMany("rank BETWEEN @0 AND @1", a, b) == hit.Count, "delmany"); foreach (var id in hit) { model.Remove(id); Touch(id); } }
                else if (op < 91) { var s = R.Next(0, 5); var t = R.Next(-50, 200); var hit = model.Values.Where(d => d["same"] == s).ToList(); Check(rows.UpdateMany("{ rank: rank + " + t + ", same: " + R.Next(0, 5) + " }".Replace("same: ", "zz: "), "same = " + s) == hit.Count, "updmany"); if (hit.Count > 0) wrote = true;
                    foreach (var h in hit) { var id = h["_id"].AsInt32; var d = rows.FindById(id); Check(d["rank"] == h["rank"].AsInt32 + t, "updmany value"); model[id] = d; Touch(id); } }
                else if (op < 93) { var id = R.Next(1, 30); others.Add(id); if (R.Next(2) == 0) oth.Delete(id); else oth.Upsert(new BsonDocument { ["_id"] = id, ["v"] = R.Next(1000) }); }
                else if (op < 94) { var c = rows.DeleteAll(); Check(c == model.Count, "deleteall"); foreach (var id in model.Keys.ToList()) { model.Remove(id); Touch(id); } }
                else if (op < 97 && allowDrop) { var i = IndexNames[R.Next(4)]; if (indexes.Remove(i)) { Check(rows.DropIndex(i), "drop"); foreach (var o in open.Where(o => o.Q.Index.Contains(i) && !o.Pinned)) o.Dropped = true; } else { Ensure(rows, i); indexes.Add(i); } log.Append(" idx:" + i); }
            }
            var steps = R.Next(30, 400);
            for (var s = 0; s < steps; s++)
            {
                if (open.Count == 0 || (open.Count < 4 && R.Next(12) == 0)) OpenOne();
                var x = R.Next(10);
                if (x < 6 && open.Count > 0) { var o = open[R.Next(open.Count)]; for (var k = R.Next(1, 5); k > 0; k--) if (!ReadOne(o, ref reads)) break; }
                else if (x == 9 && R.Next(8) == 0 && open.Count > 0) { var o = open[R.Next(open.Count)]; o.R.Dispose(); open.Remove(o); }
                else { Change(); Limit(); }
            }
            foreach (var o in open.ToList()) while (R.Next(200) != 0 && ReadOne(o, ref reads)) { }
            var commit = R.Next(3) != 0; if (commit) foreach (var o in open.ToList()) { o.R.Dispose(); open.Remove(o); }
            if (commit) { if (handle) tx.Commit(); else Check(db.Commit(), "commit"); }
            else
            {
                if (handle) tx.Rollback(); else Check(db.Rollback(), "rollback"); model = baseline; indexes = new HashSet<string>(IndexNames);
                foreach (var o in open) { var ex = Record.Exception(() => { while (o.R.Read()) { } }); if (ex != null) Check(!ex.Message.Contains("ASSERT") && !(ex is NullReferenceException), "after rollback: " + ex); o.R.Dispose(); }
            }
            tx?.Dispose();
            void Verify(LiteDatabase v, string at)
            {
                var c = v.GetCollection("rows"); var all = c.FindAll().ToDictionary(d => d["_id"].AsInt32);
                Check(all.Count == model.Count, $"{at}: {all.Count} stored, {model.Count} in model{log}");
                foreach (var m in model) Check(all[m.Key] == m.Value, at + ": content " + m.Key);
                foreach (var q in Qs.Where(q => q.Kind == "full" && q.Limit < 0)) { var ids = q.Build(c.Query()).ToList().Select(d => d["_id"].AsInt32).OrderBy(z => z).ToList(); Check(ids.SequenceEqual(model.Values.Where(q.Match).Select(d => d["_id"].AsInt32).OrderBy(z => z)), at + ": query " + q.Name + log); }
            }
            Verify(db, "same");
            db.Dispose();
            using var again = new LiteDatabase($"filename={file.Filename}");
            Verify(again, "reopened");
        }
    }
}
