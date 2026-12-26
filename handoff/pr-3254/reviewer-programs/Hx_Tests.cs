#pragma warning disable LITEDB_EXPERIMENTAL_COORDINATOR
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Threading.Tasks;
using LiteDB.Engine; using Xunit; using Xunit.Abstractions;
namespace LiteDB.Tests.Database {
public class Hx_Tests {
 const int Chunk = LiteFileStream<string>.MAX_CHUNK_SIZE;
 readonly ITestOutputHelper _out; public Hx_Tests(ITestOutputHelper o) => _out = o;
 static byte[] B(int n, int s) => Enumerable.Range(0, n).Select(i => (byte)(i * 31 + i / 251 + s)).ToArray();
 class Boom : IOException { public Boom(string m) : base(m) { } }
 class Conv : BsonMapper {
  public override BsonDocument ToDocument<T>(T e) { var d = base.ToDocument(e); if (typeof(T) == typeof(BsonDocument)) return d; var r = new BsonDocument(); foreach (var f in d) r[f.Key == "_id" ? "_id" : "x_" + f.Key] = f.Value; return r; }
  internal static BsonDocument Back(BsonDocument d) { var r = new BsonDocument(); foreach (var f in d) r[f.Key.StartsWith("x_") ? f.Key.Substring(2) : f.Key] = f.Value; return r; } }
 class Faulty : ILiteEngine {
  readonly ILiteEngine _e; public bool OnlyCommit; public int At = -1, N; public bool After; public string Hit; public Faulty(ILiteEngine e) => _e = e;
  T Do<T>(string name, Func<T> f) {
   if (At < 0 || OnlyCommit && name != "Commit" || N++ != At) return f();
   Hit = name + (After ? "+" : "-");
   if (After) { var r = f(); (r as IDisposable)?.Dispose(); if (name == "Commit") throw new Boom(Hit); }
   if (name != "Begin" || After) try { _e.Rollback(); } catch { }
   throw new Boom(Hit);
  }
  public int Checkpoint() => _e.Checkpoint(); public long Rebuild(RebuildOptions o) => _e.Rebuild(o);
  public bool BeginTrans() => Do("Begin", _e.BeginTrans); public bool Commit() => Do("Commit", _e.Commit); public bool Rollback() => _e.Rollback();
  public IBsonDataReader Query(string c, Query q) => Do("Query " + c, () => _e.Query(c, q));
  public int Insert(string c, IEnumerable<BsonDocument> d, BsonAutoId a) => Do("Insert " + c, () => _e.Insert(c, d, a));
  public int Update(string c, IEnumerable<BsonDocument> d) => Do("Update " + c, () => _e.Update(c, d));
  public int UpdateMany(string c, BsonExpression t, BsonExpression p) => _e.UpdateMany(c, t, p);
  public int Upsert(string c, IEnumerable<BsonDocument> d, BsonAutoId a) => Do("Upsert " + c, () => _e.Upsert(c, d, a));
  public int Delete(string c, IEnumerable<BsonValue> i) => Do("Delete " + c, () => _e.Delete(c, i));
  public int DeleteMany(string c, BsonExpression p) => Do("DeleteMany " + c, () => _e.DeleteMany(c, p));
  public bool DropCollection(string n) => _e.DropCollection(n); public bool RenameCollection(string n, string m) => _e.RenameCollection(n, m);
  public bool EnsureIndex(string c, string n, BsonExpression e, bool u) => _e.EnsureIndex(c, n, e, u); public bool DropIndex(string c, string n) => _e.DropIndex(c, n);
  public BsonValue Pragma(string n) => _e.Pragma(n); public bool Pragma(string n, BsonValue v) => _e.Pragma(n, v);
  public bool EnsureVectorIndex(string c, string n, BsonExpression e, LiteDB.Vector.VectorIndexOptions o) => _e.EnsureVectorIndex(c, n, e, o);
  public void Dispose() => _e.Dispose();
 }
 class Disk : MemoryStream {
  public static int At = -1, N; public static bool Hit;
  void C() { if (At >= 0 && N++ == At) { Hit = true; throw new Boom("disk"); } }
  public override void Write(byte[] b, int o, int c) { C(); base.Write(b, o, c); }
  public override void Write(ReadOnlySpan<byte> b) { C(); base.Write(b); }
  public override void Flush() { C(); base.Flush(); }
 }
 static ILiteEngine Eng(string mode, EngineSettings s, List<IDisposable> extra) {
  if (mode == "direct") return new LiteEngine(s);
  if (mode == "shared") return new SharedEngine(s);
  if (mode == "client") { var h = new CoordinatedEngine(new EngineSettings { Filename = s.Filename, Collation = s.Collation }); extra.Add(h); using (var d = new LiteDatabase(h, new BsonMapper(), false)) d.GetCollection("x").Insert(new BsonDocument()); }
  return new CoordinatedEngine(s);
 }
 // Runs the scenario. "pub" lists contents with their durable level.
 static string Run(ILiteDatabase db, Action arm, Action disarm, string sc, bool existing, string tx, int size, out string err) {
  var fs = db.FileStorage; var old = B(Chunk + 9, 1);
  if (existing) fs.Upload("file", "o", new MemoryStream(old));
  var all = B(3 * size, 5); byte[] Pre(int k) => all.Take(k * size).ToArray();
  var durable = existing ? old : null; byte[] pending = durable; var ok = new List<byte[]> { durable }; var steps = "";
  Exception first = null;
  bool Step(string n, byte[] publishes, Action a) {
   try { a(); steps += n + " "; if (publishes != null && first == null) { pending = publishes; if (tx == "none") { durable = publishes; ok = new List<byte[]> { durable }; } } else if (publishes != null) ok.Add(publishes); return true; }
   catch (Exception e) { first = first ?? e; steps += n + "! "; if (publishes != null) ok.Add(publishes); return false; } }
  if (tx != "none") db.BeginTrans();
  arm();
  Stream w = null;
  if (sc == "upload") Step("up", Pre(2), () => fs.Upload("file", "n", new MemoryStream(Pre(2))));
  else if (Step("open", null, () => w = fs.OpenWrite("file", "n"))) {
   Step("w1", null, () => w.Write(all, 0, size));
   if (sc != "dispose") Step("f1", Pre(1), () => w.Flush());
   Step("w2", null, () => w.Write(all, size, size));
   if (sc == "flush2") { Step("f2", Pre(2), () => w.Flush()); Step("w3", null, () => w.Write(all, 2 * size, size)); }
   Step("d", sc == "flush2" ? Pre(3) : Pre(2), () => w.Dispose());
  }
  disarm();
  err = steps;
  if (tx != "none") {
   ok = new List<byte[]> { existing ? old : null };
   if (tx == "commit") { db.Commit(); if (first == null) ok = new List<byte[]> { pending }; else ok.AddRange(new[] { Pre(1), Pre(2), Pre(3) }); }
   else db.Rollback();
  }
  return Check(db, ok);
 }
 static string Check(ILiteDatabase db, List<byte[]> ok) {
  byte[] now = null; string bad = null;
  try { if (db.FileStorage.Exists("file")) { var m = new MemoryStream(); db.FileStorage.Download("file", m); now = m.ToArray(); } } catch (Exception e) { bad = "BROKEN " + e.Message; }
  if (bad == null && !ok.Any(x => x == null ? now == null : now != null && x.SequenceEqual(now))) bad = "WRONG len=" + (now?.Length ?? -1) + " expected " + string.Join("|", ok.Select(x => x?.Length ?? -1));
  return bad == null ? null : bad + " chunks=" + string.Join(",", db.GetCollection("_chunks").FindAll().Select(x => x["_id"]["n"].AsInt32));
 }
 [Theory] [InlineData("direct")] [InlineData("shared")] [InlineData("host")] [InlineData("client")] [InlineData("commit-shared")]
 public void Faults(string mode) {
  var only = mode.StartsWith("commit-"); if (only) mode = mode.Substring(7);
  var t = System.Diagnostics.Stopwatch.StartNew(); int n = 0, bad = 0, hits = 0, late = 0, after2 = 0;
  foreach (var size in new[] { 9, Chunk + 3 }) foreach (var conv in new[] { false, true }) foreach (var sc in new[] { "dispose", "flush1", "flush2", "upload" }) foreach (var existing in new[] { false, true }) foreach (var tx in new[] { "none", "commit", "rollback" }) foreach (var after in new[] { false, true })
  for (var at = only ? 0 : n % 2; ; at += only ? 1 : mode == "direct" ? (size == 9 ? 2 : 1 + (at * 7 + n) % 9) : 1 + (at * 7 + n) % 19) {
   if (t.Elapsed.TotalSeconds > 55) break;
   using var file = new TempFile(); var extra = new List<IDisposable>(); n++;
   var s = new EngineSettings { Filename = file.Filename, ReadTransform = !conv ? null : (c, v) => c == "_files" && v is BsonDocument d ? Conv.Back(d) : v };
   if (mode == "direct") { s.Filename = null; s.DataStream = new MemoryStream(); }
   var f = new Faulty(Eng(mode, s, extra)) { After = after, OnlyCommit = only };
   try { using var db = new LiteDatabase(f, conv ? new Conv() : new BsonMapper());
    string steps = null, r;
    try { r = Run(db, () => f.At = at, () => f.At = -1, sc, existing, tx, size, out steps); } catch (Exception e) { r = "THROWS " + e.Message; f.At = -1; }
    if (f.Hit != null) hits++; if (f.Hit == "Commit+") late++;
    if (r != null && bad++ < 12) _out.WriteLine($"RES BAD {mode} size={size} conv={conv} {sc} existing={existing} tx={tx} at={at} {f.Hit} steps={steps} {r}");
    if (r == null) { var b = B(Chunk + 1, 7); db.FileStorage.Upload("file", "z", new MemoryStream(b)); r = Check(db, new List<byte[]> { b }); if (r != null || db.GetCollection("_chunks").Count() != 2) if (after2++ < 5) _out.WriteLine($"RES LATER {mode} {sc} {f.Hit} {r}"); }
   } finally { extra.ForEach(x => x.Dispose()); }
   if (f.Hit == null) break;
  }
  _out.WriteLine($"RES faults {mode} n={n} complete={t.Elapsed.TotalSeconds < 55} hits={hits} lateCommits={late} bad={bad} later={after2} sec={t.Elapsed.TotalSeconds:0}"); Assert.Equal(0, bad + after2);
 }
 [Theory] [InlineData("direct")] [InlineData("shared")]
 public void DiskFaults(string mode) {
  var t = System.Diagnostics.Stopwatch.StartNew(); int n = 0, bad = 0;
  foreach (var cp in new[] { 1, 1000 }) foreach (var size in new[] { 9, Chunk + 3 }) foreach (var sc in new[] { "dispose", "flush1", "flush2", "upload" }) foreach (var existing in new[] { false, true }) foreach (var tx in new[] { "none", "commit", "rollback" })
  for (var at = 0; ; at += size > 9 ? 1 + n % 9 : 1) {
   if (t.Elapsed.TotalSeconds > 50) break; n++;
   using var file = new TempFile(); Disk.At = -1; Disk.Hit = false; Disk.N = 0; var data = new Disk(); var log = new Disk();
   var s = new EngineSettings { Filename = mode == "shared" ? file.Filename : null, DataStream = data, LogStream = log };
   string r, steps = null; var db = new LiteDatabase(Eng(mode, s, null)); db.CheckpointSize = cp;
   try { r = Run(db, () => { Disk.N = 0; Disk.At = at; }, () => Disk.At = -1, sc, existing, tx, size, out steps); } catch (Exception e) { r = "THROWS " + e.Message; }
   Disk.At = -1; try { db.Dispose(); } catch { }
   if (r != null && r.Contains("ngine closed")) { // reopen: whole, and an allowed content
    try { using var again = new LiteDatabase(new LiteEngine(new EngineSettings { DataStream = new MemoryStream(data.ToArray()), LogStream = new MemoryStream(log.ToArray()) }));
     var all = B(3 * size, 5); r = Check(again, new List<byte[]> { existing ? B(Chunk + 9, 1) : null, all.Take(size).ToArray(), all.Take(2 * size).ToArray(), all }); } catch (Exception e) { r = "REOPEN " + e.Message; } }
   if (r != null && bad++ < 12) _out.WriteLine($"RES BAD {mode} cp={cp} size={size} {sc} existing={existing} tx={tx} at={at} steps={steps} {r}");
   if (!Disk.Hit) break;
  }
  _out.WriteLine($"RES disk {mode} n={n} bad={bad} sec={t.Elapsed.TotalSeconds:0}"); Assert.Equal(0, bad);
 }
 [Theory] [InlineData("direct")] [InlineData("shared")] [InlineData("host")] [InlineData("client")]
 public void Meta(string mode) {
  var bad = 0; var n = 0;
  BsonDocument Rich() { var deep = new BsonDocument { ["z"] = 1 }; for (var i = 0; i < 20; i++) deep = new BsonDocument { ["d"] = deep };
   return new BsonDocument { ["nan"] = double.NaN, ["inf"] = double.NegativeInfinity, ["dec"] = 1.10m, ["min"] = DateTime.MinValue, ["max"] = DateTime.MaxValue, ["now"] = DateTime.Now, ["utc"] = DateTime.UtcNow, ["null"] = BsonValue.Null, ["lo"] = BsonValue.MinValue, ["hi"] = BsonValue.MaxValue, ["g"] = Guid.NewGuid(), ["o"] = ObjectId.NewObjectId(), ["bin"] = new byte[] { 1, 2 }, ["vec"] = new BsonVector(new[] { 1f, float.NaN, 2f }), ["arr"] = new BsonArray(1, "a", 2L), ["KEY"] = "x", ["deep"] = deep, ["big"] = new string('q', 300000) }; }
  foreach (var xf in new[] { "none", "mutate", "conv" }) foreach (var ctx in new[] { "plain", "tx", "source", "reader" }) foreach (var utc in new[] { false, true }) {
   using var file = new TempFile(); var extra = new List<IDisposable>(); var c0 = 0;
   var s = new EngineSettings { Filename = file.Filename, Collation = new Collation("en-US/IgnoreCase"), ReadTransform = xf == "none" ? null : (c, v) => { if (c != "_files" || !(v is BsonDocument d)) return v; if (xf == "conv") return Conv.Back(d); d["mimeType"] = "m" + c0++; d["filename"] = "f"; d["metadata"] = d["metadata"].IsDocument ? d["metadata"] : new BsonDocument(); return d; } };
   try { using var db = new LiteDatabase(mode == "client" ? Eng(mode, s, extra) : Eng(mode, s, extra), xf == "conv" ? new Conv() : new BsonMapper());
    db.UtcDate = utc; var fs = db.FileStorage; var step = "";
    void T(string name, bool expect, Func<bool> f) { n++; try { var r = f(); if (r != expect) { bad++; _out.WriteLine($"RES BAD {mode} {xf} {ctx} utc={utc} {name} returned {r}"); } } catch (Exception e) { bad++; _out.WriteLine($"RES BAD {mode} {xf} {ctx} utc={utc} {name}: {e.Message.Split('\n')[0]}"); } }
    void Body() {
     T("missing", false, () => fs.SetMetadata("nofile", new BsonDocument()));
     fs.Upload("File", "a", new MemoryStream(B(Chunk + 5, 1)), Rich());
     T("rich", true, () => fs.SetMetadata("File", Rich())); T("again", true, () => fs.SetMetadata("File", Rich()));
     T("collation", true, () => fs.SetMetadata("FILE", new BsonDocument { ["k"] = 2 }));
     T("null", true, () => fs.SetMetadata("file", null)); T("after null", true, () => fs.SetMetadata("file", new BsonDocument { ["k"] = 3 }));
     T("value", true, () => fs.FindById("file").Metadata["k"] == 3);
     using (var w = fs.OpenWrite("file", "b")) { w.Write(B(9, 2), 0, 9); w.Flush(); T("open writer", true, () => fs.SetMetadata("file", new BsonDocument { ["k"] = 4 })); w.Write(B(9, 3), 0, 9); }
     T("missing2", false, () => fs.SetMetadata("nofile", new BsonDocument()));
     T("read", true, () => { var m = new MemoryStream(); fs.Download("file", m); return m.Length == 18; });
    }
    try {
     if (ctx == "plain") Body();
     else if (ctx == "tx") { db.BeginTrans(); Body(); db.Commit(); }
     else if (ctx == "source") { IEnumerable<BsonDocument> Src() { Body(); yield return new BsonDocument { ["_id"] = 1 }; } db.GetCollection("other").Insert(Src()); }
     else { db.GetCollection("other").Insert(new[] { new BsonDocument(), new BsonDocument() }); fs.Upload("File", "a", new MemoryStream(B(5, 1))); foreach (var o in db.GetCollection("other").FindAll()) T("in reader", true, () => fs.SetMetadata("file", Rich())); }
     db.Commit(); T("final", true, () => fs.SetMetadata("file", new BsonDocument { ["k"] = 5 }));
     // refused metadata leaves the file
     var deep = new BsonDocument(); for (var i = 0; i < 400; i++) deep = new BsonDocument { ["d"] = deep };
     foreach (var m in new[] { deep, new BsonDocument { ["b"] = new byte[17 * 1024 * 1024] } }) { var e = Record.Exception(() => fs.SetMetadata("file", m)); T("refusal", true, () => e != null && e.Message.IndexOf("was replaced") < 0 && fs.FindById("file").Metadata["k"] == 5); }
    } catch (Exception e) { bad++; _out.WriteLine($"RES BAD {mode} {xf} {ctx} utc={utc} body {step}: {e.GetType().Name} {e.Message.Split('\n')[0]}"); }
   } finally { extra.ForEach(x => x.Dispose()); }
  }
  // parallel use on one database and, where shared, two
  using (var file = new TempFile()) { var x1 = new List<IDisposable>(); var s = new EngineSettings { Filename = file.Filename };
   using var a = new LiteDatabase(Eng(mode == "client" ? "host" : mode, s, x1)); using var b = mode == "direct" ? null : new LiteDatabase(Eng(mode == "client" ? "host" : mode, new EngineSettings { Filename = file.Filename }, x1));
   a.FileStorage.Upload("file", "a", new MemoryStream(B(5, 1))); var errs = new System.Collections.Concurrent.ConcurrentBag<string>(); var end = System.Diagnostics.Stopwatch.StartNew(); var ops = 0;
   Task.WaitAll(Enumerable.Range(0, 4).Select(k => Task.Factory.StartNew(() => { var d = k % 2 == 0 || b == null ? a : b; for (var i = 0; end.ElapsedMilliseconds < 2500; i++) try { System.Threading.Interlocked.Increment(ref ops); if (k < 2) { if (!d.FileStorage.SetMetadata("file", new BsonDocument { ["k"] = i })) errs.Add("false"); } else d.FileStorage.Upload("file", "a", new MemoryStream(B(5 + i % 3, 1))); } catch (Exception e) { errs.Add(k + e.Message); } }, TaskCreationOptions.LongRunning)).ToArray());
   _out.WriteLine($"RES parallel {mode} ops={ops} errors={errs.Count} {string.Join(" ; ", errs.Distinct().Take(3))}"); bad += errs.Count; }
  _out.WriteLine($"RES meta {mode} n={n} bad={bad}"); Assert.Equal(0, bad);
 }
}}
