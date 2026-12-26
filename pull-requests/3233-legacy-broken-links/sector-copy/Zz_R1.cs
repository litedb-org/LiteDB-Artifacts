using System; using System.IO; using System.Collections.Generic; using System.Linq; using Xunit; using LiteDB; using LiteDB.Tests;
namespace LiteDB.Tests.Issues { public class Zz_R1 {
 static BsonDocument[] D(string from, int n, Func<int,int> size, int first = 1) => Enumerable.Range(first, n).Select(i => new BsonDocument { ["_id"] = i, ["from"] = from, ["text"] = new string(from[0], size(i)) }).ToArray();
 static string Safe(Func<string> f) { try { return f(); } catch (Exception e) { return "EX " + e.GetType().Name + " " + e.Message.Split('\n')[0]; } }
 // one overwritten sector in a data page, copied from the same place of a page of another collection
 [Fact] public void Sector() {
  var lines = new System.Collections.Concurrent.ConcurrentBag<string>();
  System.Threading.Tasks.Parallel.For(0, 1200, new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=2}, n => { var r = new Random(n); var kind = n % 6;
   int sa = r.Next(5, 90), sb = kind < 3 ? sa + r.Next(0, 4) : r.Next(5, 90), va = r.Next(1, 20), vb = r.Next(1,20);
   var a = D("a", 60, i => sa + i * 7 % va); var b = D("b", 60, i => sb + i * 5 % vb);
   var bu = new V7Builder(); var ra = bu.Add("a", a); var rb = bu.Add("b", b); bu.Build();
   var pa = ra.Select(x => x.Page).Distinct().ToList(); var pb = rb.Select(x => x.Page).Distinct().ToList(); var k = r.Next(Math.Min(pa.Count, pb.Count));
   var sector = 512; var at = sector * r.Next(kind % 3 == 0 ? 1 : 0, 8); var len = kind % 3 == 1 ? 1024 : 512; if (at + len > 4096) len = 512;
   Buffer.BlockCopy(bu[pb[k]], at, bu[pa[k]], at, len);
   lines.Add($"{n:d4} at{at} len{len} " + Safe(() => { var res = Issue2826_Fixture.UpgradeAny(bu.ToArray());
     var wa = res["a"].Where(x => x["from"] != "a").Select(x => x["_id"].AsInt32).ToList(); var wb = res["b"].Count(x => x["from"] != "b");
     return $"a={res["a"].Count} wrongA={wa.Count} wrongB={wb} dup={res["a"].GroupBy(x=>x["_id"]).Count(x=>x.Count()>1)} rows={res["_rebuild_errors"].Count}" + (wa.Count > 0 ? " ## " + string.Join(" | ", res.Messages()) : ""); })); });
  File.WriteAllLines(Environment.GetEnvironmentVariable("ZZ") + "/sector.txt", lines.OrderBy(x => x)); }
 // random damages of any kind
 [Fact] public void Random() {
  var lines = new System.Collections.Concurrent.ConcurrentBag<string>(); var from = int.Parse(Environment.GetEnvironmentVariable("ZF") ?? "0");
  System.Threading.Tasks.Parallel.For(from, from + 4000, new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=2}, n => { var r = new Random(n);
   var bu = new V7Builder { IsOrdered = r.Next(2) == 0 }; var all = new List<List<V7Builder.Entry>>(); var names = new[] {"a","b","c"};
   foreach (var c in names) { int s = r.Next(1, 120), v = r.Next(1, 60), e = r.Next(3) == 0 ? r.Next(3, 9) : 1000; all.Add(bu.Add(c, D(c, r.Next(3, 70), i => i % e == 0 ? r.Next(4000, 13000) : s + i * 7 % v))); } bu.Build();
   var total = bu.ToArray().Length / 4096; var desc = ""; var first = (uint)r.Next(2, total);
   for (var q = r.Next(1, 4); q > 0; q--) { var p = r.Next(3) > 0 ? first : (uint)r.Next(2, total); var page = bu[p]; var t = page[4]; int at, len;
    switch (r.Next(9)) {
     case 0: page[4] = (byte)r.Next(256); desc += $" type{p}({t})={page[4]}"; break;
     case 1: at = 16 * r.Next(0, 256); Array.Clear(page, at, 16); desc += $" zero16 {p}({t})@{at}"; break;
     case 2: at = r.Next(4096); page[at] ^= (byte)(1 << r.Next(8)); desc += $" bit {p}({t})@{at}"; break;
     case 3: at = 16 * r.Next(0, 256); Issue2826_Fixture.Garble(page, at / 16); desc += $" garble {p}({t})@{at}"; break;
     case 4: at = 512 * r.Next(8); Array.Clear(page, at, 512); desc += $" zero512 {p}({t})@{at}"; break;
     case 5: bu.Set(p, 13, (ushort)r.Next(120)); desc += $" count {p}({t})"; break;
     case 6: bu.Set(p, r.Next(2) == 0 ? 5 : 9, (uint)r.Next(total)); desc += $" link {p}({t})"; break;
     case 7: var es = all.SelectMany(x => x).ToList(); var x1 = es[r.Next(es.Count)]; bu.Set(x1.Page, x1.BlockOffset + new[]{0,2,6,8}[r.Next(4)], (ushort)r.Next(200)); desc += $" block {x1.Address}"; break;
     default: at = 512 * r.Next(8); var o = (uint)r.Next(2, total); Buffer.BlockCopy(bu[o], at, page, at, 512); desc += $" copy {o}->{p}({t})@{at}"; break; } }
   var watch = System.Diagnostics.Stopwatch.StartNew();
   lines.Add($"{n:d6}{desc} : " + Safe(() => { var res = Issue2826_Fixture.UpgradeAny(bu.ToArray()); return string.Join(" ", names.Select((c, i) => { if (!res.ContainsKey(c)) return c + "=none";
     var l = res[c]; return $"{c}={l.Count(x => x["from"] == c)}/{all[i].Count} wrong={l.Count(x => x["from"] != c)} dup={l.GroupBy(x => x["_id"]).Count(x => x.Count() > 1)}"; })) + $" rows={(res["_rebuild_errors"].Count > 0 ? 1 : 0)}" + (watch.ElapsedMilliseconds > 4000 ? " SLOW" : ""); })); });
  File.WriteAllLines(Environment.GetEnvironmentVariable("ZZ") + "/random" + from + ".txt", lines.OrderBy(x => x)); }
} }
