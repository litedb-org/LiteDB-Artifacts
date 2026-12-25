using System; using System.Diagnostics; using System.IO; using System.Linq; using LiteDB;
// Usage: evi <scenario> <dir>; a child is started at most once per scenario: evi child-<what> <file>
static class P {
  static int Kids;
  static string Child(string what, string file) {
    if (++Kids > 3) throw new Exception("too many children");
    var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
    psi.ArgumentList.Add(typeof(P).Assembly.Location); psi.ArgumentList.Add("child-" + what); psi.ArgumentList.Add(file);
    using var p = Process.Start(psi); var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
    if (!p.WaitForExit(40000)) { p.Kill(true); return "TIMEOUT"; }
    return (o.Result + e.Result).Trim();
  }
  static LiteDatabase Open(string f, string mode = "direct") => new LiteDatabase(mode == "shared" ? $"Filename={f};Connection=Shared"
     : mode == "legacy" ? $"Filename={f};Connection=Shared;Shared One File=false" : mode == "ro" ? $"Filename={f};ReadOnly=true" : $"Filename={f}");
  static void Put(LiteDatabase db, int from, int n, string tag) => db.GetCollection("docs").Upsert(Enumerable.Range(from, n).Select(i => new BsonDocument { ["_id"] = i, ["t"] = tag, ["pad"] = new string('x', 200) }));
  static string Sum(LiteDatabase db) { try { return string.Join(", ", db.GetCollection("docs").FindAll().ToList().GroupBy(d => d["t"].AsString).Select(g => g.Key + ":" + g.Count())) + " (count " + db.GetCollection("docs").Count() + ")"; } catch (Exception x) { return Err(x); } }
  static string Err(Exception x) => x.GetType().Name + ": " + x.Message.Split('\n')[0];
  static void Try(string name, Action a) { try { a(); Console.WriteLine(name + ": ok"); } catch (Exception x) { Console.WriteLine(name + ": " + Err(x)); } }
  static string Sum(string f, string mode = "direct") { try { using var db = Open(f, mode); return Sum(db); } catch (Exception x) { return Err(x); } }
  static void Files(string d) => Console.WriteLine("files: " + string.Join(", ", new DirectoryInfo(d).GetFiles().OrderBy(f => f.Name).Select(f => f.Name + "=" + f.Length)));
  static int Main(string[] a) {
    if (a[0].StartsWith("child-")) {
      var f = a[1];
      try { switch (a[0]) {
        case "child-read": Console.WriteLine(Sum(f)); break;
        case "child-write": using (var db = Open(f)) { Put(db, 5000, 50, "child"); Console.WriteLine("admitted, wrote 50; sees " + Sum(db)); } break;
        case "child-commit-kill": { var db = Open(f); Put(db, 5000, 500, "child"); Console.WriteLine("committed 500"); Console.Out.Flush(); Process.GetCurrentProcess().Kill(); } break;
      } } catch (Exception ex) { Console.WriteLine(Err(ex)); }
      return 0;
    }
    var dir = Path.Combine(a[1], a[0] + "-" + Guid.NewGuid().ToString("N").Substring(0, 6)); Directory.CreateDirectory(dir);
    var x = Path.Combine(dir, "x.db"); var b = Path.Combine(dir, "backup.db");
    var mode = a.Length > 2 ? a[2] : "direct";
    Console.WriteLine($"== {a[0]} mode={mode} LiteDB {typeof(LiteDatabase).Assembly.GetName().Version}");
    switch (a[0]) {
      case "deleted": { // reset: the file is deleted while a forgotten connection is open, then created again
        var old = Open(x, mode); Put(old, 1, 20, "old");
        File.Delete(x); File.Delete(Path.Combine(dir, "x-log.db")); foreach (var s in new[]{"x.db-shm","x.db-lock"}) if (a.Length > 3) File.Delete(Path.Combine(dir, s));
        LiteDatabase now = null; Try("second open", () => now = Open(x)); if (now == null) return 0;
        Put(now, 1000, 300, "new"); Files(dir);
        Try("old.Dispose", () => old.Dispose()); Files(dir);
        Console.WriteLine("new sees " + Sum(now));
        Put(now, 2000, 300, "new2"); Files(dir);
        // the machine/process dies here: copy the files as they are on disk now
        var crash = Path.Combine(dir, "crash"); Directory.CreateDirectory(crash);
        foreach (var f in Directory.GetFiles(dir)) File.Copy(f, Path.Combine(crash, Path.GetFileName(f)));
        Console.WriteLine("after a crash: " + Sum(Path.Combine(crash, "x.db")));
        Try("now.Dispose", () => now.Dispose());
        Console.WriteLine("after a clean close: " + Sum(x)); break; }
      case "replaced": { // restore: a backup is renamed over the file while the old connection is open
        using (var s = Open(b)) Put(s, 1, 100, "backup");
        var old = Open(x, mode); Put(old, 1, 20, "old"); if (mode == "direct") { old.Checkpoint(); } Put(old, 21, 20, "old");
        File.Move(b, x, true); Files(dir);
        Console.WriteLine("old connection sees " + Sum(old));
        Console.WriteLine("child direct writer: " + Child("write", x)); Files(dir);
        Try("old writes", () => Put(old, 9000, 30, "old-after"));
        Console.WriteLine("old connection sees " + Sum(old));
        Try("old.Dispose", () => old.Dispose()); Files(dir);
        Console.WriteLine("at the end: " + Sum(x)); break; }
      case "replaced-held": { // as above, but the Direct writer is held open in this process while the first one writes
        using (var s = Open(b)) Put(s, 1, 100, "backup");
        var old = Open(x, mode); Put(old, 1, 20, "old");
        File.Move(b, x, true);
        LiteDatabase now = null; Try("second open (direct)", () => now = Open(x)); if (now == null) return 0;
        Put(now, 1000, 200, "new"); Try("old writes", () => Put(old, 9000, 30, "old-after"));
        Put(now, 2000, 200, "new2");
        Console.WriteLine("new sees " + Sum(now)); Console.WriteLine("old sees " + Sum(old));
        Try("old.Dispose", () => old.Dispose()); Try("now.Dispose", () => now.Dispose()); Files(dir);
        Console.WriteLine("at the end: " + Sum(x)); break; }
      case "restore": { // one process, no other opener: a[3]=how, a[4]=idle ms before and after, a[5]=read first
        using (var s = Open(b)) Put(s, 1, 100, "backup");
        var how = a[3]; var idle = int.Parse(a[4]); var old = Open(x, mode); Put(old, 1, 20, "old"); System.Threading.Thread.Sleep(idle);
        if (how == "move") File.Move(b, x, true); else if (how == "copy") File.Copy(b, x, true); else File.Delete(x);
        Console.WriteLine($"-- {how}, idle {idle} ms, read first {a[5]}"); System.Threading.Thread.Sleep(idle);
        if (a[5] == "yes") Console.WriteLine("connection sees " + Sum(old));
        Try("write 30", () => Put(old, 9000, 30, "after")); Console.WriteLine("connection sees " + Sum(old));
        if (a.Length > 6) Console.WriteLine("other process, meanwhile: " + Child("read", x));
        Try("Dispose", () => old.Dispose()); System.Threading.Thread.Sleep(300); Files(dir);
        Console.WriteLine("other process, at the end: " + Child("read", x)); break; }
      case "optin-mixed": { // LITEDB_TEST_STORAGE_CLASS=network (Debug build): Direct and Shared in ONE process
        const string U = "Admission=unsafe-shared-storage;";
        using (var d = new LiteDatabase(U + "Filename=" + x)) {
          Put(d, 1, 20, "direct");
          Try("shared open and write in the same process", () => { using var sh = new LiteDatabase(U + "Connection=Shared;Filename=" + x); Put(sh, 1000, 50, "shared"); Console.WriteLine("shared sees " + Sum(sh)); });
          Try("direct writes", () => Put(d, 2000, 50, "direct2")); Console.WriteLine("direct sees " + Sum(d)); }
        Files(dir); try { using var z = new LiteDatabase(U + "Filename=" + x); Console.WriteLine("at the end: " + Sum(z)); } catch (Exception z) { Console.WriteLine("at the end: " + Err(z)); } break; }
      case "renamed": {
        var old = Open(x, mode); Put(old, 1, 20, "old"); old.Checkpoint(); File.Move(x, Path.Combine(dir, "y.db"));
        Console.WriteLine("child y: " + Child("write", Path.Combine(dir, "y.db"))); Console.WriteLine("child x: " + Child("write", x)); Files(dir);
        Try("old writes", () => Put(old, 100, 20, "old2")); Console.WriteLine("old sees " + Sum(old)); Try("old.Dispose", () => old.Dispose()); Files(dir);
        Console.WriteLine("x: " + Sum(x)); Console.WriteLine("y: " + Sum(Path.Combine(dir, "y.db"))); break; }
    }
    return 0;
  }
}
