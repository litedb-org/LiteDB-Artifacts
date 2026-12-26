using System; using System.Collections.Generic; using System.IO; using System.Linq; using LiteDB.Engine; using Xunit;
namespace LiteDB.Tests.Engine
{
    [Collection("DirectProcessHost")]
    public class ZzPw_Tests
    {
        sealed class Log : FileStream
        {
            public int Count, From = -1, To = -1, Hr; public bool Writes;
            public Log(string p) : base(p, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite) { }
            void Hit(string w) { Count++; if (Count >= From && Count <= To) throw new IOException("inj " + w, Hr); }
            public override void Flush(bool d) { if (d && From >= 0) Hit("flush"); base.Flush(d); }
            public override void Write(byte[] b, int o, int c) { if (Writes && From >= 0) Hit("write"); base.Write(b, o, c); }
            public override void SetLength(long v) { if (Writes && From >= 0) Hit("setlength"); base.SetLength(v); }
        }
        static BsonDocument Row(int id) => new BsonDocument { ["_id"] = id, ["value"] = "row-" + id, ["payload"] = new string('x', 9000) };
        static string Sh(Exception e) => e.GetType().Name + ":" + e.Message.Split('\n')[0];
        [Fact]
        public void Password()
        {
            var o = new Dictionary<string, List<string>>();
            foreach (var pw in new[] { null, "s" }) foreach (var np in pw == null ? new[] { "n" } : new[] { "n", null }) foreach (var ck in new[] { 0, 1000 }) foreach (var scen in new[] { "ok", "undo" }) foreach (var writes in new[] { false, true }) foreach (var hr in new[] { 5, 28 }) foreach (var w in new[] { 0, 1, 1000 })
                for (var k = 1; k < 60; k++)
                {
                    var root = "/dev/shm/zl" + Guid.NewGuid().ToString("N"); Directory.CreateDirectory(root); var file = root + "/data.db"; string r; int count = 0; var live = pw;
                    var acked = new List<int>();
                    string Miss(LiteDatabase d) { var ids = d.GetCollection("rows").FindAll().Select(x => x["_id"].AsInt32).ToHashSet(); var m = acked.Where(i => !ids.Contains(i)); return m.Any() ? "LOST " + string.Join(",", m) : ""; }
                    try
                    {
                        Exception error = null; r = "";
                        using (var log = new Log(root + "/own.log"))
                        using (var engine = new LiteEngine(new EngineSettings { Filename = file, LogStream = log, Password = pw }))
                        using (var db = new LiteDatabase(engine, disposeOnClose: false))
                        {
                            db.CheckpointSize = ck; void Ins(int i) { db.GetCollection("rows").Insert(Row(i)); acked.Add(i); }
                            Ins(1); db.Checkpoint(); Ins(2);
                            if (scen == "undo") RebuildService.SimulateInstallFailure = p => { if (p == "after-temp-install") throw new IOException("forced"); };
                            log.Hr = hr; log.Writes = writes; log.Count = 0; log.To = k + w - 1; log.From = k;
                            try { db.Rebuild(new RebuildOptions { Password = np, RemovePassword = np == null }); live = np; } catch (Exception e) { error = e; if ((e.Data["LiteDB.Rebuild.LiveState"] as string) == "replacement-published") live = np; }
                            count = log.Count; log.From = -1; RebuildService.SimulateInstallFailure = null;
                            r = error == null ? "OK" : "ERR " + Sh(error) + " live=" + error.Data["LiteDB.Rebuild.LiveState"] + " reopen=" + ((error.Data["LiteDB.Rebuild.ReopenError"] as Exception)?.InnerException is Exception x ? Sh(x) : "-");
                            try { r += " | conn " + Miss(db); Ins(3); r += Miss(db) + "usable"; db.Rebuild(); r += " second " + Miss(db); Ins(4); r += Miss(db); } catch (Exception e) { r += " closed " + Sh(e); }
                        }
                        try
                        {
                            using var log = new Log(root + "/own.log"); using var engine = new LiteEngine(new EngineSettings { Filename = file, LogStream = log, Password = live }); using var db = new LiteDatabase(engine, disposeOnClose: false);
                            r += " | cold " + Miss(db);
                        }
                        catch (Exception e) { r += " | cold FAIL " + Sh(e); }
                    }
                    catch (Exception e) { r = "OUTER " + e; }
                    r = r.Replace(root, "");
                    if (!o.TryGetValue(r, out var l)) o[r] = l = new List<string>(); l.Add($"{pw}-{np}/{ck}/{scen}/w{writes}/{hr}/{k}w{w}");
                    Directory.Delete(root, true);
                    if (w == 0 || count < k) break;
                }
            File.WriteAllLines(Environment.GetEnvironmentVariable("ZZ_OUT2"), o.Select(x => $"{x.Value.Count}x {x.Key}\n    @ {string.Join(" ", x.Value.Take(5))}"));
        }
    }
}
