using System; using System.IO; using System.Linq; using LiteDB;
static class P {
  static string Err(Exception x) => x.GetType().Name + ": " + x.Message.Split('\n')[0];
  static void Put(LiteDatabase db, int from, int n) => db.GetCollection("docs").Upsert(Enumerable.Range(from, n).Select(i => new BsonDocument { ["_id"] = i }));
  static int Has(LiteDatabase db, int from, int n) => db.GetCollection("docs").FindAll().Count(d => d["_id"].AsInt32 >= from && d["_id"].AsInt32 < from + n);
  static void Try(string name, Func<string> a) { try { Console.WriteLine("  " + name + ": " + a()); } catch (Exception x) { Console.WriteLine("  " + name + ": " + Err(x)); } }
  static int Main(string[] a) {
    Console.WriteLine($"[{typeof(LiteDatabase).Assembly.GetName().Version}] {string.Join(" ", a)}");
    var f = a[1]; var extra = a.Length > 2 ? a[2] : "";
    switch (a[0]) {
      case "create": using (var db = new LiteDatabase(f)) Put(db, 1, 10); Console.WriteLine("  created"); break;
      case "read": Try("open", () => { using var db = new LiteDatabase($"Filename={f};{extra}"); return "ok, " + Has(db, 1, 1000) + " documents"; }); break;
      case "write": Try("open+write", () => { using var db = new LiteDatabase($"Filename={f};{extra}"); Put(db, 100, 5); return "ok, " + Has(db, 1, 1000) + " documents"; }); break;
      case "restore": {
        var b = f + ".backup"; using (var s = new LiteDatabase(b)) Put(s, 1, 100);
        var db = new LiteDatabase($"Filename={f};{extra}"); Put(db, 5000, 20);
        Try("replace while open", () => { File.Move(b, f, true); return "allowed"; });
        Try("write 30", () => { Put(db, 9000, 30); return "acknowledged"; });
        Try("dispose", () => { db.Dispose(); return "ok"; });
        Try("reopened", () => { using var z = new LiteDatabase(f); return Has(z, 9000, 30) + " of 30, old " + Has(z, 5000, 20); });
        break; }
      case "mixed": {
        var d = new LiteDatabase($"Filename={f};{extra}"); Put(d, 1, 20);
        Try("shared open+write in the same process", () => { using var s = new LiteDatabase($"Filename={f};Connection=Shared;{extra}"); Put(s, 1000, 50); return "ok"; });
        Try("direct writes", () => { Put(d, 2000, 50); return "ok"; });
        Try("dispose", () => { d.Dispose(); return "ok"; });
        Try("reopened", () => { using var z = new LiteDatabase($"Filename={f};{extra}"); return $"direct {Has(z, 2000, 50)} of 50, shared {Has(z, 1000, 50)} of 50"; });
        break; }
      case "rebuild": Try("rebuild", () => { using var db = new LiteDatabase($"Filename={f};{extra}"); Put(db, 1, 10); db.Rebuild(); return "ok " + Has(db, 1, 10); }); break;
      case "rebuildhold": {
        using (var db = new LiteDatabase($"Filename={f};{extra}")) {
          Put(db, 1, 10);
          for (var i = 0; i < 3; i++) Try("rebuild " + i, () => { db.Rebuild(); Put(db, 20 + i, 1); return "ok"; });
          Try("second connection of this process", () => { using var z = new LiteDatabase($"Filename={f};{extra}"); return "ok, " + Has(z, 1, 1000); });
          var psi = new System.Diagnostics.ProcessStartInfo("dotnet") { RedirectStandardOutput = true };
          foreach (var x in new[] { typeof(P).Assembly.Location, "write", f, extra }) psi.ArgumentList.Add(x);
          using var child = System.Diagnostics.Process.Start(psi); Console.WriteLine("  child writer (must be refused): " + child.StandardOutput.ReadToEnd()); child.WaitForExit();
        }
        Try("reopened", () => { using var z = new LiteDatabase($"Filename={f};{extra}"); return "ok, " + Has(z, 1, 1000); });
        break; }
    }
    return 0;
  }
}
