using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text;
using LiteDB.Engine; using Xunit;
namespace LiteDB.Tests.R20 {
public class R20_Tests {
  static readonly string Out = Environment.GetEnvironmentVariable("R20OUT");
  static readonly StringBuilder SB = new StringBuilder();
  static void Log(string s) => File.AppendAllText(Out, s + "\n");
  static BsonDocument D(BsonValue id, string from, int size = 20) => new BsonDocument { ["_id"] = id, ["from"] = from, ["data"] = new byte[size] };
  static (List<string> docs, List<string> errors) Read(byte[] b) {
    var errors = new List<FileReaderError>(); var docs = new List<string>();
    using (var s = new MemoryStream(b)) using (var r = new FileReaderV7(new EngineSettings { DataStream = s }, errors)) {
      r.Open(); foreach (var n in r.GetCollections()) foreach (var d in r.GetDocuments(n)) docs.Add($"{n}/{d["_id"]}/{d["from"].AsString}"); }
    return (docs, errors.Select(x => x.Message).ToList()); }
  static void Dump(string t, byte[] b) { Log("== " + t); try { var (d, e) = Read(b); Log(string.Join(", ", d)); foreach (var x in e) Log("   " + x); } catch (Exception ex) { Log("THROWS " + ex.ToString().Substring(0, Math.Min(900, ex.ToString().Length))); } }

  // the last extend page of a document has the type of a data page, and its bytes hold a block
  static V7Builder Tail(bool isLarge) {
    var b = new V7Builder();
    var inner = BsonSerializer.Serialize(D(1, "inner", 60));
    var fake = new byte[8 + inner.Length]; BitConverter.GetBytes((ushort)0).CopyTo(fake, 0); BitConverter.GetBytes(0xFFFFFFFFu).CopyTo(fake, 2); BitConverter.GetBytes((ushort)inner.Length).CopyTo(fake, 6); inner.CopyTo(fake, 8);
    var rows = b.Add("rows", D(1, "first"), D(1, "second"), D(9, "big"));
    // [_id][from][data] and the last bytes of a binary field are followed by one zero
    var data = new byte[5000];
    BsonDocument Big(int n) => new BsonDocument { ["_id"] = 9, ["from"] = "big", ["data"] = new byte[n].Concat(fake).ToArray() };
    var pad = 4071; while (BsonSerializer.Serialize(Big(pad)).Length - 1 - fake.Length != 4071) pad--;
    rows[2].Document = BsonSerializer.Serialize(Big(pad));
    var o = b.Add("other", D(1, "o"), D(2, "p")); b.Build();
    var last = rows[2].Extend + 1;
    b.Set(o[0].NodePage, o[0].LinkOffset + 16, (ushort)77);
    if (isLarge) { b[last][4] = 4; b.Set(rows[1].NodePage, rows[1].LinkOffset, last); b.Set(rows[1].NodePage, rows[1].LinkOffset + 4, (ushort)0); }
    return b; }
  [Fact] public void Retyped() { Dump("intact tail", Tail(false).ToArray()); Dump("tail as data page", Tail(true).ToArray());
    var f = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db"); File.WriteAllBytes(f, Tail(true).ToArray());
    try { using var db = new LiteDatabase($"filename={f};upgrade=true"); Log("upgrade: " + db.GetCollection("rows").Count() + " rows"); } catch (Exception ex) { Log("UPGRADE THROWS " + ex.GetType() + " " + ex.Message); } }

  // rows: entry 2 leads to 1, entry 3 to 2; other lost the link of its block 2
  [Fact] public void Steal() { foreach (var two in new[] { false, true }) foreach (var late in new[] { false, true }) {
    var b = new V7Builder(); var rows = b.Add("rows", D(1, "a", 5000), D(2, "b", 5000), D(3, "c", 5000)); var o = b.Add("other", D(2, "o", 5000), D(7, "p", 5000)); b.Build();
    if (late) b.Relink(rows[1], rows[2]); else b.Relink(rows[1], rows[0]); if (two) b.Relink(rows[2], rows[1]); b.Set(o[0].Page, o[0].BlockOffset + 2, 0xFFFFFFu); Dump($"steal exchanged={two} late={late}", b.ToArray()); } }

  [Fact] public void Diff() {
    var from = int.Parse(Environment.GetEnvironmentVariable("R20FROM") ?? "0"); var n = int.Parse(Environment.GetEnvironmentVariable("R20N") ?? "3000");
    using var w = new StreamWriter(Out + ".diff");
    for (var s = from; s < from + n; s++) {
      var r = new Random(s); var size = new[] { 20, 900, 5000, 5000, 9000 }[r.Next(5)]; var k = r.Next(2, 5); var b = new V7Builder { IsOrdered = r.Next(2) == 0 };
      var wide = r.Next(2) == 0 ? 6 : 30; var all = new List<V7Builder.Entry>(); var ids = new List<string>(); var chunks = r.Next(8) == 0;
      for (var c = 0; c < k; c++) { var id = Enumerable.Range(0, r.Next(1, 7)).Select(x => r.Next(1, wide)).OrderBy(x => x).ToArray(); ids.Add(string.Join(" ", id));
        all.AddRange(b.Add(c == 1 && chunks ? "_chunks" : "c" + c, id.Select((x, i) => D(c == 1 && chunks && r.Next(5) > 0 ? (BsonValue)("f\\0000" + x % 10) : x, $"c{c}_{i}", r.Next(5) == 0 ? 20 : size)).OrderBy(x => x["_id"]).ToArray())); }
      var names = all.Select(x => BsonSerializer.Deserialize(x.Document)["from"].AsString).ToList();
      b.Build(); var pages = b.ToArray().Length / 4096; var log = new List<string>(); int I(V7Builder.Entry e) => all.IndexOf(e);
      if (r.Next(8) == 0) { var p = b.CollectionPage(r.Next(k)); Array.Clear(b[p], 0, 4096); log.Add("lostcol " + p); }
      if (r.Next(3) == 0) { var e = all[r.Next(all.Count)]; b.Set(e.NodePage, e.LinkOffset + 16, (ushort)77); log.Add("next " + I(e)); }
      var hot = all[r.Next(all.Count)]; uint swapA = 0, swapB = 0;
      for (var q = r.Next(1, 6); q > 0; q--) { var e = all[r.Next(all.Count)]; var t = r.Next(2) == 0 ? hot : all[r.Next(all.Count)];
        switch (r.Next(12)) {
          case 0: case 1: case 2: b.Relink(e, t); log.Add($"link {I(e)}>{I(t)}"); break;
          case 3: b.Set(e.NodePage, e.LinkOffset, 0xFFFFFFu); log.Add($"link {I(e)}>x"); break;
          case 4: case 5: if (e.Extend == V7Image.None) goto case 0; { var v = r.Next(4); b.Set(e.Page, e.BlockOffset + 2, v == 0 ? V7Image.None : v == 1 ? 0xFFFFFFu : t.Extend); log.Add($"ext {I(e)}>{(v < 2 ? "x" + v : I(t) + "")}"); } break;
          case 6: { var p = (uint)r.Next(2 + k, pages); Array.Clear(b[p], 0, 4096); if (r.Next(2) == 0) b.Set(p, 0, p); log.Add("wipe " + p); } break;
          case 7: if (e.Key.IsInt32) { var x = r.Next(1, wide); if (e.Extend == V7Image.None) b.Set(e.Page, e.BlockOffset + 8 + 9, (uint)x); else b.Set(e.Extend, 25 + 9, (uint)x); log.Add($"id {I(e)}={x}"); } break;
          case 8: if (e.Key.IsInt32) { var x = r.Next(1, wide); b.Set(e.NodePage, e.LinkOffset - 4, (uint)x); log.Add($"key {I(e)}={x}"); } break;
          case 9: { var z = r.Next(4); if (z == 0) { b.Set(e.Page, 0, (uint)r.Next(2, pages)); log.Add("misname " + e.Page); } else if (z == 1) { b[e.Page][4] = (byte)r.Next(0, 7); log.Add($"type {e.Page}={b[e.Page][4]}"); } else if (z == 2) { b.Set(e.Page, e.BlockOffset, (ushort)r.Next(0, 4)); log.Add($"index {I(e)}"); } else { b.Set(e.Page, 13, (ushort)r.Next(0, 9)); log.Add("count " + e.Page); } } break;
          case 10: { var z = r.Next(3); if (z == 0) { b.Set(e.Page, e.BlockOffset + 6, (ushort)r.Next(0, 5000)); log.Add($"len {I(e)}"); } else if (z == 1) { Array.Clear(b[e.Page], 0, r.Next(4, 80)); log.Add("start " + e.Page); } else { var o = r.Next(25, 3900); r.NextBytes(new Span<byte>(b[e.Page], o, r.Next(1, 60))); log.Add("noise " + e.Page); } } break;
          case 11: { swapA = (uint)r.Next(2 + k, pages); swapB = (uint)r.Next(2 + k, pages); log.Add($"swap {swapA} {swapB}"); } break; } }
      var bytes = b.ToArray(); if (swapA != swapB) { var t = bytes.Skip((int)swapA * 4096).Take(4096).ToArray(); Buffer.BlockCopy(bytes, (int)swapB * 4096, bytes, (int)swapA * 4096, 4096); t.CopyTo(bytes, (int)swapB * 4096); }
      if (r.Next(10) == 0 ) { bytes = bytes.Take((pages - r.Next(1, 3)) * 4096).ToArray(); log.Add("cut"); }
      w.WriteLine($"#{s}\tsize {size} ids {string.Join(" | ", ids)}; {string.Join("; ", log)}; " + string.Join(" ", all.Select((x, i) => $"{i}:{names[i]}=id{x.Key}@{x.Address}e{(x.Extend == V7Image.None ? "-" : x.Extend + "")}")));
      try { var (d, e) = Read(bytes); w.WriteLine("D\t" + string.Join("\t", d)); foreach (var x in e) w.WriteLine("E\t" + x); } catch (Exception ex) { w.WriteLine("T\t" + ex.GetType().Name + " " + ex.Message); }
    } }
}}
