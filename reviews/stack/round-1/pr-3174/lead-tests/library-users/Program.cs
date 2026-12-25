using System; using System.Collections.Generic; using System.Globalization; using System.IO; using System.Linq; using LiteDB; using LiteDB.Engine;
public class E { public int Id { get; set; } public Dictionary<DateTimeOffset, string> D { get; set; } }
static class P {
  static void T(string n, Func<object> a) { try { Console.WriteLine($"{n}: {a()}"); } catch (Exception e) { Console.WriteLine($"{n}: {e.GetType().Name} {(e as LiteException)?.ErrorCode} {e.Message.Split('\n')[0]}"); } }
  static void Main() {
    var dir = Path.Combine(Path.GetTempPath(), "lead-c-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); string f(string x) => Path.Combine(dir, x);
    Console.WriteLine("LiteDB " + typeof(LiteDatabase).Assembly.GetName().Version);
    foreach (var c in new[] { "en-US", "de-DE", "en-GB" }) foreach (var day in new[] { 3, 13 }) {
      CultureInfo.CurrentCulture = new CultureInfo(c);
      T($"C2 {c} key 2024-04-{day:00}", () => { using var db = new LiteDatabase(f("k.db")); var col = db.GetCollection<E>("e"); col.Upsert(new E { Id = 1, D = new() { [new DateTimeOffset(2024, 4, day, 0, 0, 0, TimeSpan.Zero)] = "x" } }); return "reads " + col.FindById(1).D.Keys.Single().ToString("yyyy-MM-dd"); });
    }
    CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    foreach (var m in new[] { "direct", "shared" }) T($"C3 missing file, read-only, {m}", () => { using var db = new LiteDatabase($"filename={f("none.db")};readonly=true;connection={m}"); return db.GetCollection("x").Count(); });
    T("C4 rebuild Password=null", () => { using var db = new LiteDatabase($"filename={f("p.db")};password=a"); db.GetCollection("x").Insert(new BsonDocument()); return db.Rebuild(new RebuildOptions { Password = null }); });
    T("C4 then open without a password", () => { using var db = new LiteDatabase($"filename={f("p.db")}"); return db.GetCollection("x").Count(); });
    foreach (var second in new[] { "readonly=true", "initial size=1MB", "upgrade=true" }) T($"C5 second Direct connection with {second}", () => { using var a = new LiteDatabase(f("s.db")); a.GetCollection("x").Upsert(new BsonDocument { ["_id"] = 1 }); a.Checkpoint(); using var b = new LiteDatabase($"filename={f("s.db")};{second}"); return b.GetCollection("x").Count(); });
#if V6
    T("C7 ReleaseIdle, file missing", () => { LiteDatabase.ReleaseIdle(f("none.db")); return "ok"; });
    T("C7 ReleaseIdle, folder missing", () => { LiteDatabase.ReleaseIdle(f("nofolder/none.db")); return "ok"; });
    T("C7 dispose, delete the folder, ReleaseIdle", () => { var d = f("gone"); Directory.CreateDirectory(d); var g = Path.Combine(d, "a.db"); using (var db = new LiteDatabase($"filename={g};connection=shared")) db.GetCollection("x").Insert(new BsonDocument()); Directory.Delete(d, true); LiteDatabase.ReleaseIdle(g); return "ok"; });
    T("C8 bare admission=native", () => "filename [" + new ConnectionString("admission=native").Filename + "]");
#endif
    // C9: writable file in a directory without write access. "old.db" was written by 5.0.21.
    foreach (var src in new[] { "old", "new" }) foreach (var cs in new[] { "connection=direct", "connection=shared", "connection=direct;readonly=true" }) {
      var d = f("ro-" + src + cs.GetHashCode()); Directory.CreateDirectory(d); var g = Path.Combine(d, "a.db");
      if (src == "old") { if (!File.Exists("/tmp/lead-old.db")) { using var o = new LiteDatabase("/tmp/lead-old.db"); o.GetCollection("x").Insert(new BsonDocument()); } File.Copy("/tmp/lead-old.db", g); }
      else using (var o = new LiteDatabase(g)) o.GetCollection("x").Insert(new BsonDocument());
      foreach (var x in Directory.GetFileSystemEntries(d).Where(x => x != g)) { if (Directory.Exists(x)) Directory.Delete(x, true); else File.Delete(x); }
      File.SetUnixFileMode(d, UnixFileMode.UserRead | UnixFileMode.UserExecute);
      T($"C9 {(src == "old" ? "5.0.21 file" : "own file")}, {cs}", () => { using var db = new LiteDatabase($"filename={g};{cs}"); return "count " + db.GetCollection("x").Count(); });
      File.SetUnixFileMode(d, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
    Directory.Delete(dir, true);
  }
}
