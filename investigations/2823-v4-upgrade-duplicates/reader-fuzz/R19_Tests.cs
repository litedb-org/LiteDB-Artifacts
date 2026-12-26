using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Text.RegularExpressions;
using LiteDB.Engine; using Xunit;
namespace LiteDB.Tests.R19 {
public class R19_Tests {
  static readonly string Out = Environment.GetEnvironmentVariable("R18OUT");
  static void Log(string s) => File.AppendAllText(Out, s + "\n");
  static BsonDocument D(BsonValue id, string from, int size = 20) => new BsonDocument { ["_id"] = id, ["from"] = from, ["data"] = new byte[size] };
  static (List<(string col, string id, string from)> docs, List<string> errors) Read(V7Builder b) {
    var errors = new List<FileReaderError>(); var docs = new List<(string, string, string)>();
    using (var s = new MemoryStream(b.ToArray())) using (var r = new FileReaderV7(new EngineSettings { DataStream = s }, errors)) {
      r.Open(); foreach (var n in r.GetCollections()) foreach (var d in r.GetDocuments(n)) docs.Add((n, d["_id"].ToString(), d["from"].AsString)); }
    return (docs, errors.Select(x => x.Message).ToList()); }
  static void Dump(string t, V7Builder b) { var (d, e) = Read(b); Log("== " + t); Log(string.Join(", ", d.Select(x => $"{x.col}/{x.id}/{x.from}"))); foreach (var x in e.Take(15)) Log("   " + x); }

  [Fact] public void Cases() {
    foreach (var cross in new[] { false, true }) foreach (var entry in new[] { false, true }) foreach (var none in new[] { false, true }) {
      var b = new V7Builder(); var rows = b.Add("rows", D(5, "a", 5000), D(6, "b", 5000), D(7, "c", 5000), D(8, "d", 20)); var o = b.Add("other", D(1, "o", 5000), D(2, "p", 5000), D(3, "q", 5000)); b.Build();
      var t = cross ? o[1] : rows[2];
      b.Set(rows[1].Page, rows[1].BlockOffset + 2, none ? 0xFFFFFFFFu : t.Extend); if (entry) b.Relink(rows[1], t);
      Dump($"cross={cross} entry={entry} none={none}; b at {rows[1].Address} ext {rows[1].Extend}, target {t.Address} ext {t.Extend}", b); }
  }
  [Fact] public void Gap() { var b = new V7Builder(); var rows = b.Add("rows", D(5, "a", 5000), D(6, "b", 5000), D(7, "c", 5000)); b.Add("single", D(1, "s")); b.Build();
    b.Set(rows[1].Page, rows[1].BlockOffset + 2, rows[2].Extend); Dump("gap", b); }
  [Fact] public void Slow() {
    // n entries of rows lead to one large document of other; their own blocks lost their links
    foreach (var n in new[] { 50, 200, 800 }) {
      var b = new V7Builder(); var rows = b.Add("rows", Enumerable.Range(0, n).Select(i => D(i, "r" + i, 4100)).ToArray());
      var o = b.Add("other", new[] { D(100000, "big", 15000000) }.Concat(Enumerable.Range(1, n + 5).Select(i => D(100000 + i, "x" + i, 1))).ToArray());
      b.Build(); foreach (var x in o.Skip(1)) b.Relink(x, o[0]);
      foreach (var r in rows) { b.Set(r.Page, r.BlockOffset + 2, 0xFFFFFFu); b.Relink(r, o[0]); }
      var w = Stopwatch.StartNew(); var (d, e) = Read(b); Log($"slow n={n}: {w.ElapsedMilliseconds} ms, {d.Count} docs, {e.Count} rows, {b.ToArray().Length / 1024} KB"); foreach (var x in e.Take(2)) Log("   " + x); }
  }
  static readonly int From = int.Parse(Environment.GetEnvironmentVariable("R19FROM") ?? "0");
  [Fact] public void Fuzz() {
    var seeds = int.Parse(Environment.GetEnvironmentVariable("R18N") ?? "3000"); var bad = new Dictionary<string, int>(); var lossy = 0; var found = 0;
    for (var s = From; s < From + seeds; s++) {
      var r = new Random(s); var size = new[] { 20, 900, 5000, 5000, 9000 }[r.Next(5)]; var k = r.Next(2, 6); var b = new V7Builder { IsOrdered = r.Next(2) == 0 };
      var wide = r.Next(2) == 0 ? 6 : 30; var names = new List<string>(); var all = new List<V7Builder.Entry>(); var ids = new List<string>(); var chunks = r.Next(6) == 0;
      for (var c = 0; c < k; c++) { var id = Enumerable.Range(0, r.Next(1, 7)).Select(x => r.Next(1, wide)).OrderBy(x => x).ToArray();
        ids.Add(string.Join(" ", id)); var z = r.Next(4) == 0 ? 20 : size;
        all.AddRange(b.Add(c == 1 && chunks ? "_chunks" : "c" + c, id.Select((x, i) => { names.Add($"c{c}_{i}"); return D(c == 1 && chunks && r.Next(5) > 0 ? (BsonValue)("f\\0000" + x % 10) : x, $"c{c}_{i}", r.Next(5) == 0 ? 20 : z); }).OrderBy(x => x["_id"]).ToArray())); }
      names = all.Select(x => BsonSerializer.Deserialize(x.Document)["from"].AsString).ToList();
      b.Build(); var pages = b.ToArray().Length / 4096;
      var log = new List<string>(); int I(V7Builder.Entry e) => all.IndexOf(e);
      if (r.Next(6) == 0) { var p = b.CollectionPage(r.Next(k)); Array.Clear(b[p], 0, 4096); log.Add("lostcol " + p); }
      if (r.Next(3) == 0) { var e = all[r.Next(all.Count)]; b.Set(e.NodePage, e.LinkOffset + 16, (ushort)77); log.Add("next " + I(e)); }
      var hot = all[r.Next(all.Count)];
      for (var q = r.Next(1, 7); q > 0; q--) { var e = all[r.Next(all.Count)]; var t = r.Next(2) == 0 ? hot : all[r.Next(all.Count)];
        switch (r.Next(9)) {
          case 0: case 1: case 2: b.Relink(e, t); log.Add($"link {I(e)}>{I(t)}"); break;
          case 3: b.Set(e.NodePage, e.LinkOffset, 0xFFFFFFu); log.Add($"link {I(e)}>x"); break;
          case 4: if (e.Extend == V7Image.None) goto case 0; { var v = r.Next(4); b.Set(e.Page, e.BlockOffset + 2, v == 0 ? V7Image.None : v == 1 ? 0xFFFFFFu : t.Extend); log.Add($"ext {I(e)}>{(v < 2 ? "x" + v : I(t) + "")}"); } break;
          case 5: goto case 4;
          case 6: if (r.Next(2) == 0) goto case 0; { var p = (uint)r.Next(2 + k, pages); Array.Clear(b[p], 0, 4096); if (r.Next(2) == 0) b.Set(p, 0, p); log.Add("wipe " + p); } break;
          case 7: { var x = r.Next(1, wide); if (e.Key.IsInt32) { if (e.Extend == V7Image.None) b.Set(e.Page, e.BlockOffset + 8 + 9, (uint)x); else b.Set(e.Extend, 25 + 9, (uint)x); log.Add($"id {I(e)}={x}"); } } break;
          case 8: if (e.Key.IsInt32) { var x = r.Next(1, wide); b.Set(e.NodePage, e.LinkOffset - 4, (uint)x); log.Add($"key {I(e)}={x}"); } break; } }
      string problem = null; List<(string col, string id, string from)> d = null; List<string> er = null;
      try { (d, er) = Read(b); } catch (Exception ex) { problem = "throws " + ex.GetType().Name + " " + ex.Message; }
      if (problem == null) { if (er.Any(x => x.Contains("was read from extend page"))) found++;
        for (var i = 0; i < all.Count && problem == null; i++) { var e = all[i]; var c = d.Count(x => x.from == names[i]); if (c == 0) lossy++;
          var addr = $@"(?<!\d){e.Address}(?!\d)";
          bool Names(string x) => Regex.IsMatch(x, addr) || (e.Extend != V7Image.None && Regex.IsMatch(x, $@"(page |each: .*(?<!\d)){e.Extend}(?!\d)"));
          var good = er.Where(x => !x.Contains("was read from extend page") && !x.Contains("was read at") && !x.Contains("were read, but nothing but"));
          if (c == 0 && !er.Any(Names)) problem = good.Any(x => x.Contains($"_id {e.Key})") && x.Contains("not found")) ? "only key named" : er.Any(x => Regex.IsMatch(x, $@"age {e.Page}(?!\d)")) ? "only page named" : "silent loss";
          else if (c == 0 && !good.Any(Names)) problem = "weak: only a found row";
          else if (d.Where(x => x.from == names[i]).GroupBy(x => x.col).Any(x => x.Count() > 1)) problem = "twice in one collection";
          else if (c > 2) problem = "more than two copies";
          else if (c > 0 && er.Any(x => x.Contains("were not copied") && Regex.IsMatch(x, addr))) problem = e.Extend == V7Image.None ? "copied and not copied (inline)" : "copied and not copied (extend)";
          if (problem != null) log.Add($"doc {i} {names[i]} _id {e.Key} at {e.Address} ext {e.Extend}"); } }
      if (problem == null) continue;
      if (log.Any(x => x.StartsWith("wipe") || x.StartsWith("lost"))) problem += " +wipe"; bad.TryGetValue(problem, out var cnt); bad[problem] = cnt + 1;
      if (cnt < (problem.EndsWith("wipe") ? 1 : 6) && !problem.StartsWith("only page")) { Log($"#{s} {problem}: size {size} ids {string.Join(" | ", ids)}; {string.Join("; ", log)}"); if (d != null) { Log("  " + string.Join(", ", d)); foreach (var x in er) Log("     " + x); } }
    }
    Log($"FUZZ {seeds}: missing docs {lossy}, files with extend-found {found}: " + string.Join(", ", bad.Select(x => x.Key + "=" + x.Value)));
  }
}}
