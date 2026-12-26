using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Text.RegularExpressions;
using LiteDB.Engine; using Xunit;
namespace LiteDB.Tests.R18 {
public class R18_Tests {
  static readonly string Out = Environment.GetEnvironmentVariable("R18OUT");
  static void Log(string s) => File.AppendAllText(Out, s + "\n");
  static BsonDocument D(BsonValue id, string from, int size = 20) => new BsonDocument { ["_id"] = id, ["from"] = from, ["data"] = new byte[size] };
  static (List<(string col, string id, string from)> docs, List<string> errors) Read(V7Builder b) {
    var errors = new List<FileReaderError>(); var docs = new List<(string, string, string)>();
    using (var s = new MemoryStream(b.ToArray())) using (var r = new FileReaderV7(new EngineSettings { DataStream = s }, errors)) {
      r.Open(); foreach (var n in r.GetCollections()) foreach (var d in r.GetDocuments(n)) docs.Add((n, d["_id"].ToString(), d["from"].AsString)); }
    return (docs, errors.Select(x => x.Message).ToList()); }
  static void Dump(string t, V7Builder b) { var (d, e) = Read(b); Log("== " + t); Log(string.Join(", ", d.Select(x => $"{x.col}/{x.id}/{x.from}"))); foreach (var x in e.Take(15)) Log("   " + x); }

  [Fact] public void Chain() {
    foreach (var intact in new[] { true, false }) foreach (var n in new[] { 1, 20, 40, 80 }) {
      var b = new V7Builder();
      var rows = b.Add("rows", new[] { D(1, "first") }.Concat(Enumerable.Range(0, n).Select(i => D(1, "r" + i, i == 0 ? 8000000 : 4100))).ToArray());
      b.Add("other", D(1, "o")); b.Build();
      for (var i = 2; i <= n; i++) b.Set(rows[i].Page, rows[i].BlockOffset + 2, rows[1].Extend);
      if (!intact) Array.Clear(b[b.CollectionPage(1)], 0, 4096);
      var w = Stopwatch.StartNew(); var (d, e) = Read(b); Log($"chain intact={intact} n={n}: {w.ElapsedMilliseconds} ms, {d.Count} docs, {e.Count} rows, file {b.ToArray().Length/1024} KB"); }
  }
  [Fact] public void Copies() {
    foreach (var twice in new[] { 1, 2 }) foreach (var k in new[] { 2, 4, 16, 64 }) {
      var b = new V7Builder(); var all = new List<List<V7Builder.Entry>>(); var n = 60;
      for (var c = 0; c < k; c++) all.Add(b.Add("c" + c, Enumerable.Range(0, n * twice).Select(i => D(i / twice, "c" + c + "_" + i, c == 0 && i % twice == 0 ? 3000 : 1)).ToArray()));
      if (twice == 2) { }
      b.Build();
      for (var c = 0; c < k; c++) for (var i = 0; i < all[c].Count; i++) b.Relink(all[c][i], all[0][i / twice * twice]);
      var w = Stopwatch.StartNew(); var (d, e) = Read(b); Log($"copies entries={twice} collections={k}: {w.ElapsedMilliseconds} ms, {d.Count} docs, max copies {d.GroupBy(x => x.from).Max(x => x.Count())}, {e.Count} rows, file {b.ToArray().Length/1024} KB");
      if (k == 4) foreach (var x in e.Take(6)) Log("   " + x); }
  }
  [Fact] public void LateLost() {
    foreach (var damage in new[] { 0, 1, 2 }) {
      var b = new V7Builder(); var rows = b.Add("rows", D(5, "a", 5000), D(5, "b", 5000), D(7, "c", 5000), D(8, "d", 20)); var o = b.Add("other", D(1, "o"), D(2, "p")); b.Build();
      b.Set(o[0].NodePage, o[0].LinkOffset + 16, (ushort)77);
      if (damage > 0) b.Set(rows[2].Page, rows[2].BlockOffset + 2, 0xFFFFFFu);
      if (damage > 1) b.Relink(rows[2], rows[1]);
      Dump("latelost " + damage + " b at " + rows[1].Address, b); }
  }
  [Fact] public void Fuzz() {
    var seeds = int.Parse(Environment.GetEnvironmentVariable("R18N") ?? "3000"); var bad = new Dictionary<string, int>(); var shown = 0;
    for (var s = 0; s < seeds; s++) {
      var r = new Random(s); var size = new[] { 20, 900, 5000 }[r.Next(3)]; var n = r.Next(3, 8); var b = new V7Builder { IsOrdered = r.Next(2) == 0 };
      var ids = Enumerable.Range(0, n).Select(x => r.Next(1, 6)).OrderBy(x => x).ToArray();
      var rows = b.Add("rows", ids.Select((x, i) => D(x, "r" + i, size)).ToArray());
      var oids = Enumerable.Range(0, r.Next(1, 4)).Select(x => r.Next(1, 6)).OrderBy(x => x).ToArray();
      var other = b.Add("other", oids.Select((x, i) => D(x, "o" + i, size)).ToArray()); var third = b.Add("lost", D(9, "l0", size)); b.Build();
      var log = new List<string>(); var all = rows.Concat(other).ToList(); var changed = new HashSet<string>();
      var lost = r.Next(3) == 0; if (lost) { Array.Clear(b[b.CollectionPage(2)], 0, 4096); log.Add("lostcol"); } else if (r.Next(2) == 0) { var e = all[r.Next(all.Count)]; b.Set(e.NodePage, e.LinkOffset + 16, (ushort)77); log.Add("next " + all.IndexOf(e)); }
      for (var k = r.Next(1, 4); k > 0; k--) { var e = all[r.Next(all.Count)]; var t = all[r.Next(all.Count)]; 
        switch (r.Next(size > 3000 ? 4 : 3)) {
          case 0: b.Relink(e, t); log.Add($"link {all.IndexOf(e)}>{all.IndexOf(t)}"); break;
          case 1: b.Set(e.NodePage, e.LinkOffset, 0xFFFFFFu); log.Add($"link {all.IndexOf(e)}>x"); break;
          case 2: if (size > 3000) b.Set(e.Extend, 25 + 9, (uint)r.Next(1, 6)); else b.Set(e.Page, e.BlockOffset + 17, (uint)r.Next(1, 6)); log.Add($"id {all.IndexOf(e)}"); break;
          case 3: b.Set(e.Page, e.BlockOffset + 2, r.Next(2) == 0 ? t.Extend : 0xFFFFFFu); log.Add($"ext {all.IndexOf(e)}>{all.IndexOf(t)}?"); break; } }
      string problem = null; List<(string col, string id, string from)> d = null; List<string> er = null;
      try { (d, er) = Read(b); } catch (Exception ex) { problem = "throws " + ex.GetType().Name + " " + ex.Message; }
      if (problem == null) for (var i = 0; i < all.Count; i++) { var e = all[i]; var f = i < n ? "r" + i : "o" + (i - n); var c = d.Count(x => x.from == f);
          var strong = er.Any(x => (x.Contains("were not copied") || x.Contains("cannot be read") || x.Contains("No data block") || x.Contains("not found on page") || x.Contains("same extend page") || x.Contains("have the same") || (x.Contains("was not found at") && x.Contains($"_id {e.Key})"))) && (Regex.IsMatch(x, $@"\b{e.Address}\b") || (x.Contains("was not found at") && x.Contains($"_id {e.Key})")) || (e.Extend != V7Image.None && Regex.IsMatch(x, $@"(page |each: .*\b){e.Extend}\b"))));
          if (c == 0 && !strong) problem = "weak";
          var named = er.Where(x => !x.Contains("was read")).Any(x => Regex.IsMatch(x, $@"\b{e.Address}\b") || (e.Extend != V7Image.None && Regex.IsMatch(x, $@"(page |each: .*\b){e.Extend}\b")));
          if (c == 0 && !named) problem = "silent loss"; else if (c > 1 && d.Where(x => x.from == f).GroupBy(x => x.col).Any(x => x.Count() > 1)) problem = "twice in one collection";
          else if (c > 0 && er.Any(x => x.Contains("were not copied") && Regex.IsMatch(x, $@"\b{e.Address}\b")) && size < 3000) problem = "copied and reported as not copied";
          if (problem != null) { problem += ""; log.Add("doc " + f + " at " + e.Address + " ext " + e.Extend); break; } }
      if (problem == null) continue;
      bad.TryGetValue(problem, out var cnt); bad[problem] = cnt + 1;
      if (cnt < 6) { Log($"#{s} {problem}: size {size} rows {string.Join(" ", ids)} | {string.Join(" ", oids)}; {string.Join("; ", log)}"); if (d != null) { Log("  " + string.Join(", ", d)); foreach (var x in er) Log("     " + x); } }
    }
    Log("FUZZ " + seeds + ": " + string.Join(", ", bad.Select(x => x.Key + "=" + x.Value)));
  }

  [Fact] public void Fuzz2() {
    var seeds = int.Parse(Environment.GetEnvironmentVariable("R18N") ?? "3000"); var bad = new Dictionary<string, int>(); var t0 = new DateTime(2015, 5, 5, 1, 2, 3, DateTimeKind.Utc);
    for (var s = 0; s < seeds; s++) {
      var r = new Random(s); var size = new[] { 20, 900, 5000 }[r.Next(3)]; var n = r.Next(3, 7); var b = new V7Builder { SecondIndex = "name=$.from" }; var dates = r.Next(2) == 0;
      var ids = Enumerable.Range(0, n).Select(x => r.Next(1, 6)).OrderBy(x => x).ToArray(); var cut = ids.Select(x => dates && r.Next(3) == 0).ToArray();
      BsonValue Id(int i) => dates ? (BsonValue)t0.AddMilliseconds(ids[i]) : ids[i];
      // the key of a cut entry is one lower
      var es = Enumerable.Range(0, n).Select(i => new V7Builder.Entry { Key = cut[i] ? t0.AddMilliseconds(ids[i] - 1) : Id(i), Document = BsonSerializer.Serialize(D(Id(i), "r" + i, size)) }).ToArray();
      if (dates) es = es.OrderBy(x => x.Key.AsDateTime).ToArray();
      var rows = b.Add("rows", es); var temp = b.Add("temp", Enumerable.Range(0, n).Select(i => D("k" + i, "x")).ToArray()); b.Build(1); var tp = temp.Select(x => x.Page).Distinct().ToList();
      var from = rows.Select(x => BsonSerializer.Deserialize(x.Document)["from"].AsString).ToList();
      for (var i = 0; i < n; i++) b.Relink(temp[i], rows[i]);
      var source = 25 + 4 + 4 + 8 + 4 + 4 + 3 + 1; var target = 25 + 4 + 4 + 8 + 4 + 24 + 4 + b.SecondIndex.Length + 1;
      Buffer.BlockCopy(b[b.CollectionPage(1)], source, b[b.CollectionPage(0)], target, 12); Array.Clear(b[b.CollectionPage(1)], 0, 4096);
      foreach (var pg in tp) { Array.Clear(b[pg], 0, 4096); b.Set(pg, 0, pg); } b.Set(b.CollectionPage(1), 0, b.CollectionPage(1));
      var log = new List<string>();
      for (var k = r.Next(0, 4); k > 0; k--) { var e = rows[r.Next(n)]; var t = rows[r.Next(n)]; var x2 = temp[r.Next(n)];
        switch (r.Next(size > 3000 ? 6 : 5)) {
          case 0: b.Relink(e, t); log.Add($"link {rows.IndexOf(e)}>{rows.IndexOf(t)}"); break;
          case 1: b.Set(e.NodePage, e.LinkOffset, 0xFFFFFFu); log.Add($"link {rows.IndexOf(e)}>x"); break;
          case 2: b.Relink(x2, t); log.Add($"second {temp.IndexOf(x2)}>{rows.IndexOf(t)}"); break;
          case 3: b.Set(e.NodePage, e.LinkOffset + 16, (ushort)77); log.Add("next " + rows.IndexOf(e)); break;
          case 4: b.Set(e.Page, e.BlockOffset, (ushort)r.Next(n)); log.Add("index " + rows.IndexOf(e)); break;
          case 5: b.Set(e.Page, e.BlockOffset + 2, r.Next(2) == 0 ? t.Extend : 0xFFFFFFu); log.Add($"ext {rows.IndexOf(e)}>{rows.IndexOf(t)}?"); break; } }
      string problem = null; List<(string col, string id, string from)> d = null; List<string> er = null;
      try { (d, er) = Read(b); } catch (Exception ex) { problem = "throws " + ex.GetType().Name + " " + ex.Message; }
      if (problem == null && log.Count == 0) { if (!d.Select(x => x.from).SequenceEqual(from)) problem = "order without damage"; else if (er.Count > 0) problem = "rows without damage"; }
      if (problem == null) for (var i = 0; i < n; i++) { var e = rows[i]; var c = d.Count(x => x.from == from[i]);
          var a = Regex.Escape(e.Address);
          var named = er.Any(x => (!x.Contains("was read") && Regex.IsMatch(x, $@"\b{a}\b")) || (e.Extend != V7Image.None && Regex.IsMatch(x, $@"each: .*\b{e.Extend}\b")));
          if (c == 0 && !named) problem = "silent loss"; else if (c > 1) problem = "twice";
          if (problem != null) { log.Add("doc " + from[i] + " at " + e.Address + " ext " + e.Extend); break; } }
      if (problem == null) continue;
      bad.TryGetValue(problem, out var cnt); bad[problem] = cnt + 1;
      if (cnt < 5) { Log($"#{s} {problem}: size {size} rows {string.Join(" ", rows.Select((x, i) => (x.Key.IsDateTime ? x.Key.AsDateTime.Millisecond + "" : x.Key.ToString()) + "/" + BsonSerializer.Deserialize(x.Document)["_id"] + "=" + from[i]))}; {string.Join("; ", log)}"); if (d != null) { Log("  " + string.Join(", ", d)); foreach (var x in er) Log("     " + x); } }
    }
    Log("FUZZ2 " + seeds + ": " + string.Join(", ", bad.Select(x => x.Key + "=" + x.Value)));
  }

  [Fact] public void Perf() {
    var b = new V7Builder { IsOrdered = false }; b.Add("rows", Enumerable.Range(0, 60000).Select(i => D(i, "r", 200)).ToArray()); b.Build();
    for (var k = 0; k < 3; k++) { var w = Stopwatch.StartNew(); var (d, e) = Read(b); Log($"perf random order {d.Count} docs: {w.ElapsedMilliseconds} ms"); } }
  [Fact] public void Big() {
    var n = 600; var b = new V7Builder(); var rows = b.Add("rows", new[] { D(1, "first") }.Concat(Enumerable.Range(0, n).Select(i => D(1, "r" + i, i == 0 ? 15000000 : 4100))).ToArray());
    var o = b.Add("other", D(1, "o"), D(2, "p")); b.Build(); for (var i = 2; i <= n; i++) b.Set(rows[i].Page, rows[i].BlockOffset + 2, rows[1].Extend); b.Set(o[0].NodePage, o[0].LinkOffset + 16, (ushort)77);
    var w = Stopwatch.StartNew(); var (d, e) = Read(b); Log($"big {n}: {w.ElapsedMilliseconds} ms, {d.Count} docs"); }
}}
