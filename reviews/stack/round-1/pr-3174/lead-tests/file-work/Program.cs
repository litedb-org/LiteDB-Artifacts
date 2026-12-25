// Ordinary file work right after the last Dispose of a Shared connection, one process. args: <empty root dir>
using System.Diagnostics; using LiteDB;
var root = args[0]; var n = 0;
Console.WriteLine($"LiteDB {typeof(LiteDatabase).Assembly.GetName().Version}, {Environment.OSVersion}");
void Write(string f, string id, string cs) { using var d = new LiteDatabase($"Filename={f};{cs}"); d.GetCollection("t").Upsert(new BsonDocument { ["_id"] = id }); }
string Read(string f, string cs) { using var d = new LiteDatabase($"Filename={f};{cs}"); return string.Join(",", d.GetCollection("t").FindAll().Select(x => x["_id"].AsString)); }
void Release(string f) {
#if V6
    LiteDatabase.ReleaseIdle(f);
#endif
}
// Runs the step until it succeeds (3 s at most) and prints the first failure and how long it lasted.
void Step(string name, Action step) {
    var clock = Stopwatch.StartNew(); Exception first = null;
    while (true) {
        try { step(); break; } catch (Exception e) when (clock.Elapsed < TimeSpan.FromSeconds(3)) { first ??= e; Thread.Sleep(10); }
    }
    Console.WriteLine(first == null ? $"  ok      {name}" : $"  FAILED  {name}: works only after {clock.ElapsedMilliseconds} ms\n          {first.GetType().Name}: {first.Message}\n{string.Join("\n", first.StackTrace.Split('\n').Take(7).Select(x => "       " + x))}");
}
foreach (var (title, cs, release) in new[] {
    ("default", "Connection=shared", false),
#if V6
    ("shared linger=0", "Connection=shared;Shared Linger=0", false),
    ("ReleaseIdle first", "Connection=shared", true),
#endif
}) {
    Console.WriteLine($"== {title}");
    string Dir() { var d = Path.Combine(root, "" + n++); Directory.CreateDirectory(d); return d; }
    var dir = Dir(); var a = dir + "/a.db"; var template = dir + "/template.db";
    Write(template, "template", "Connection=direct");
    Write(a, "old", cs); if (release) Release(a);
    Step("File.Copy(template, a.db, overwrite: true)", () => File.Copy(template, a, true));
    Console.WriteLine($"          a.db now reads [{Read(a, cs)}]");
    dir = Dir(); a = dir + "/a.db"; Write(a, "old", cs); Read(a, cs); if (release) Release(a);
    Step("last connection read; File.Copy(template, a.db, overwrite: true)", () => File.Copy(template, a, true));
    Console.WriteLine($"          a.db now reads [{Read(a, cs)}]");
    dir = Dir(); a = dir + "/a.db"; Write(a, "old", cs); Read(a, cs); if (release) Release(a);
    if (title=="default") { var ino=new FileInfo(a); Console.WriteLine("LOCKS pid "+Environment.ProcessId); foreach (var l in File.ReadAllLines("/proc/locks").Where(x=>x.Contains(" "+Environment.ProcessId+" "))) Console.WriteLine("   "+l); foreach (var fd in Directory.GetFiles("/proc/self/fd")) { var t=File.ResolveLinkTarget(fd,false)?.FullName; if (t!=null && t.Contains("a.db")) Console.WriteLine("   fd "+fd+" "+t);} }
    Step("last connection read; File.Create(a.db)", () => File.Create(a).Dispose());
    dir = Dir(); a = dir + "/a.db"; Write(a, "old", cs); Read(a, cs); if (release) Release(a);
    Step("last connection read; File.WriteAllBytes(a.db, template)", () => File.WriteAllBytes(a, File.ReadAllBytes(template)));
    Console.WriteLine($"          a.db now reads [{Read(a, cs)}]");
    dir = Dir(); a = dir + "/a.db"; Write(a, "old", cs); if (release) Release(a);
    Step("File.Open(a.db, FileMode.Open) (exclusive, the .NET default)", () => { using var x = File.Open(a, FileMode.Open); });
    dir = Dir(); a = dir + "/a.db"; var tmp = dir + "/a.db.tmp"; Write(tmp, "new", cs); if (release) Release(tmp);
    File.Move(tmp, a);
    Step("File.Move(a.db.tmp, a.db); open a.db", () => { if (Read(a, cs) != "new") throw new Exception("wrong data"); });
}
