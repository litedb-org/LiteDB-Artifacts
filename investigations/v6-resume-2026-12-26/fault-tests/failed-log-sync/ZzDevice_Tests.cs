using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Engine
{
    [Collection("DirectProcessHost")]
    public class ZzDevice_Tests
    {
        [DllImport("/tmp/r4-a-w/libshim.so")] static extern void shim_begin(string p);
        [DllImport("/tmp/r4-a-w/libshim.so")] static extern int shim_sync(string p, int mode);
        [DllImport("/tmp/r4-a-w/libshim.so")] static extern int shim_image(string p, string o);
        private readonly ITestOutputHelper _out;
        public ZzDevice_Tests(ITestOutputHelper o) => _out = o;

        [Theory]
        [InlineData("fresh", null, 4, "none")]
        [InlineData("fresh", "s", 4, "none")]
        [InlineData("fresh", null, 2, "none")]
        [InlineData("legacy", null, 4, "none")]
        [InlineData("fresh", null, 4, "fail")]
        [InlineData("fresh", "s", 4, "fail")]
        [InlineData("fresh", null, 4, "ok")]
        public void Sweep(string start, string password, int syncs, string rebuild)
        {
            var bad = new Dictionary<string, List<string>>(); var runs = 0;
            foreach (var mode in new[] { 1, 2, 3 })
                for (var k = 1; k < 200; k++)
                {
                    var hit = Run(start, password, syncs, rebuild, k, mode, out var problem, out var where);
                    runs++;
                    if (problem != null) { var key = where + ": " + problem; if (!bad.TryGetValue(key, out var l)) bad[key] = l = new List<string>(); l.Add(k + "/" + mode); }
                    if (!hit) break;
                }
            _out.WriteLine($"runs {runs}");
            foreach (var b in bad) _out.WriteLine($"BAD {b.Key} @ {string.Join(",", b.Value)}");
            Assert.Empty(bad);
        }

        private bool Run(string start, string password, int syncs, string rebuild, int k, int mode, out string problem, out string where)
        {
            var root = Path.Combine("/dev/shm", "zz" + Guid.NewGuid().ToString("N"));
            var live = Path.Combine(root, "live"); var img = Path.Combine(root, "img");
            Directory.CreateDirectory(live); Directory.CreateDirectory(img);
            var file = Path.Combine(live, "data.db"); var log = Path.Combine(live, "data-log.db");
            var count = 0; var hit = false; var hitWhere = "-"; problem = null;
            var acked = new HashSet<int>(); var step = "";
            shim_begin(live);
            if (start == "legacy")
            {
                File.Copy("/tmp/r4-a-w/leg/plain.db", file);
                using (var f = new FileStream(file, FileMode.Open)) { var b = new byte[f.Length]; f.Read(b, 0, b.Length); f.Position = 0; f.Write(b, 0, b.Length); f.Flush(); }
                shim_sync(file, 0);
            }
            NativeFileSync.SimulateErrno = p =>
            {
                if (!p.StartsWith(live)) return 0;
                if (++count == k) { hit = true; hitWhere = step + " " + Path.GetFileName(p); shim_sync(p, mode); return 5; }
                shim_sync(p, 0); return 0;
            };
            LiteDatabase db = null;
            string pb = null;
            LiteDatabase Open() => new LiteDatabase(new ConnectionString { Filename = file, Password = password, CheckpointSyncs = syncs, CheckpointSyncsExperimental = syncs != 4 });
            void Check()
            {
                if (pb != null || !File.Exists(file)) return;
                foreach (var f in Directory.GetFiles(img)) File.Delete(f);
                var t = Path.Combine(img, "data.db");
                shim_image(file, t); if (File.Exists(log)) shim_image(log, Path.Combine(img, "data-log.db"));
                try
                {
                    using var d = new LiteDatabase(new ConnectionString { Filename = t, Password = password });
                    var ids = d.GetCollection("zrows").FindAll().Select(x => x["_id"].AsInt32).ToHashSet();
                    var missing = acked.Where(x => !ids.Contains(x)).ToArray();
                    if (missing.Length > 0) pb = "lost acked (" + step + ")";
                }
                catch (Exception e) { if (acked.Count > 0) pb = "image refused (" + step + "): " + e.GetType().Name + " " + e.Message.Split('\n')[0]; }
            }
            void Do(string name, Action a)
            {
                step = name;
                try { db ??= Open(); a(); }
                catch (Exception)
                {
                    if (db != null) { try { db.Dispose(); } catch { } db = null; }
                    if (Directory.GetFiles(live, "*-rebuild*").Length > 0) { }
                }
                if (hit) Check();
            }
            void Ins(int id) => Do("ins" + id, () => { db.GetCollection("zrows").Insert(new BsonDocument { ["_id"] = id, ["p"] = new string((char)('a' + id % 26), 9000) }); acked.Add(id); });
            try
            {
                for (var i = 1; i <= 3; i++) Ins(i);
                Do("checkpoint", () => db.Checkpoint());
                for (var i = 4; i <= 6; i++) Ins(i);
                if (rebuild != "none")
                {
                    if (rebuild == "fail") RebuildService.SimulateInstallFailure = p => { if (p == "after-temp-install") throw new IOException("inj"); };
                    step = "rebuild";
                    try { db ??= Open(); db.Rebuild(); } catch { }
                    RebuildService.SimulateInstallFailure = null;
                    if (hit) Check();
                }
                for (var i = 7; i <= 9; i++) Ins(i);
                Do("close", () => { db.Dispose(); db = null; });
                for (var i = 10; i <= 12; i++) Ins(i);
                Do("close2", () => { db.Dispose(); db = null; });
                Do("reopen", () => { var ids = db.GetCollection("zrows").FindAll().Select(x => x["_id"].AsInt32).ToHashSet(); if (!acked.All(ids.Contains)) pb ??= "lost live"; });
                try { db?.Dispose(); } catch { }
                step = "end"; Check();
                if (acked.Count < 11 && pb == null) pb = "only acked " + acked.Count;
            }
            finally
            {
                NativeFileSync.SimulateErrno = null; RebuildService.SimulateInstallFailure = null;
                try { db?.Dispose(); } catch { }
                Directory.Delete(root, true);
            }
            problem = pb; where = hitWhere;
            return hit;
        }
    }
}
