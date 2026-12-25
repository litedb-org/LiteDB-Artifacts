using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using LiteDB.Client.Shared;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Engine
{
    // Review evidence, PR #3187 round 1, area B (opus). Each test asserts the EXPECTED behaviour and fails at bb3e305e0.
    [Collection("DirectProcessHost")]
    public class ZzReviewB_Tests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "litedb-review-b-" + Guid.NewGuid().ToString("N"));
        private string Filename => Path.Combine(_directory, "test.db");
        private string Canonical => DatabaseFileIdentity.CanonicalPath(Filename);
        public ZzReviewB_Tests(ITestOutputHelper output) { _out = output; Directory.CreateDirectory(_directory); }
        public void Dispose() { try { Directory.Delete(_directory, true); } catch (IOException) { } }
        private ConnectionString OptIn() => new ConnectionString { Filename = Filename, Admission = AdmissionMode.UnsafeSharedStorage };
        // The whole directory is NFS, as on a real mount (the PR's test forces only the database's own path).
        private IDisposable Nfs() => AdmissionTestHooks.VolumeUnder(DatabaseFileIdentity.CanonicalPath(_directory), StorageClass.Network, "nfs4");

        [Fact]
        public void Rebuild_direct_opt_in()
        {
            using (Nfs())
            {
                using var db = new LiteDatabase(OptIn());
                db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
                var error = Record.Exception(() => { db.Rebuild(); });
                _out.WriteLine("Rebuild: " + error);
                _out.WriteLine("Same connection afterwards: " + Record.Exception(() => { db.GetCollection("docs").Count(); }));
                using (var other = new LiteDatabase(new ConnectionString { Filename = Filename, Admission = AdmissionMode.UnsafeSharedStorage, Connection = ConnectionType.Direct })) { }
                Assert.Null(error);
            }
        }

        [Fact]
        public void Rebuild_shared_opt_in()
        {
            using (Nfs())
            {
                var c = OptIn(); c.Connection = ConnectionType.Shared;
                using var db = new LiteDatabase(c);
                db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
                var error = Record.Exception(() => { db.Rebuild(); });
                _out.WriteLine("Rebuild: " + error);
                Assert.Null(error);
            }
        }

        [Fact]
        public void Upgrade_v4_opt_in()
        {
            var source = Path.Combine(Environment.GetEnvironmentVariable("REVIEW_REPO"), "LiteDB.Tests/Resources/v4.db");
            File.Copy(source, Filename);
            using (Nfs())
            {
                var c = OptIn(); c.Upgrade = true;
                var error = Record.Exception(() => { using var db = new LiteDatabase(c); db.GetCollectionNames().ToList(); });
                _out.WriteLine("Upgrade: " + error);
                Assert.Null(error);
            }
        }

        [Fact]
        public void AutoRebuild_opt_in()
        {
            // A 5.x file (no page checksums) that an earlier version marked invalid.
            File.Copy(Path.Combine(Environment.GetEnvironmentVariable("REVIEW_REPO"), "LiteDB.Tests/Resources/Issue2417_MyData.db"), Filename);
            using (var stream = new FileStream(Filename, FileMode.Open)) { stream.Position = HeaderPage.P_INVALID_DATAFILE_STATE; stream.WriteByte(1); }
            using (Nfs())
            {
                var c = OptIn(); c.AutoRebuild = true;
                var error = Record.Exception(() => { using var db = new LiteDatabase(c); _out.WriteLine(string.Join(",", db.GetCollectionNames())); });
                _out.WriteLine("AutoRebuild: " + error);
                Assert.Null(error);
            }
        }

        [Fact]
        public void Refused_create_leaves_nothing_where_locks_are_not_enforced()
        {
            using (AdmissionTestHooks.IgnoredLocks(Canonical))
            {
                var error = Record.Exception(() => { using var db = new LiteDatabase(Filename); });
                _out.WriteLine("Create: " + error?.Message);
                _out.WriteLine("Left: " + string.Join(", ", Directory.EnumerateFileSystemEntries(_directory, "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f) + (File.Exists(f) ? "(" + new FileInfo(f).Length + ")" : "/"))));
                Assert.NotNull(error);
                Assert.Empty(Directory.EnumerateFileSystemEntries(_directory));
            }
        }

        // A trace listener that stores what it gets in a (local) LiteDB file, opened per message.
        private sealed class LiteDbListener : TraceListener
        {
            internal string Log; internal Action Entered;
            public override void Write(string message) { }
            public override void WriteLine(string message)
            {
                if (!message.Contains("app-message")) return;
                Entered?.Invoke();
                using var db = new LiteDatabase(Log);
                db.GetCollection("log").Insert(new BsonDocument { ["m"] = message });
            }
        }

        [Fact]
        public void Warning_under_the_admission_gate_does_not_deadlock_with_a_trace_listener()
        {
            using var inListener = new ManualResetEventSlim();
            using var gateHeld = new ManualResetEventSlim();
            var listener = new LiteDbListener { Log = Path.Combine(_directory, "applog.db"), Entered = () => { inListener.Set(); gateHeld.Wait(5000); } };
            var canonical = Canonical;
            // Reports runs right before Trace.TraceWarning: only fixes the interleaving, takes no lock of its own.
            AdmissionDiagnostics.Reports = (f, _, _, _) => { if (f == canonical) { inListener.Wait(5000); gateHeld.Set(); } };
            Trace.Listeners.Add(listener);
            var hook = AdmissionTestHooks.UnsupportedVolume(canonical);
            var app = new Thread(() => Trace.WriteLine("app-message")) { IsBackground = true };
            var open = new Thread(() => { using var db = new LiteDatabase(OptIn()); }) { IsBackground = true };
            var unrelated = new Thread(() => { using var db = new LiteDatabase(Path.Combine(_directory, "unrelated.db")); }) { IsBackground = true };
            app.Start(); Assert.True(inListener.Wait(5000));
            open.Start(); Assert.True(gateHeld.Wait(5000));
            unrelated.Start();
            var a = app.Join(15000); var o = open.Join(1000); var u = unrelated.Join(1000);
            _out.WriteLine($"after 15 s: trace call done={a}, opted-in open done={o}, open of an unrelated local database done={u}");
            Assert.True(a && o && u);
        }
    
        // A share whose server stops answering: open()/fstatfs() of that file block. Simulated in Classify, which runs
        // where they do (NativeAdmission.Open, under NativeAdmission.Gate).
        [Fact]
        public void A_hung_share_does_not_stop_opens_and_closes_of_local_databases()
        {
            using var hung = new ManualResetEventSlim();
            using var server = new ManualResetEventSlim();
            using (var seed = new LiteDatabase(Filename)) { }
            var canonical = Canonical;
            var previous = DatabaseFileIdentity.ForcedVolume;
            var local = new LiteDatabase(Path.Combine(_directory, "local-open.db"));
            DatabaseFileIdentity.ForcedVolume = path =>
            {
                if (path != canonical) return previous?.Invoke(path);
                hung.Set(); server.Wait();
                return new StorageVolume(StorageClass.Network, "nfs4");
            };
            try
            {
                var share = new Thread(() => { using var db = new LiteDatabase(OptIn()); }) { IsBackground = true };
                share.Start(); Assert.True(hung.Wait(5000));
                var open = new Thread(() => { using var db = new LiteDatabase(Path.Combine(_directory, "local-new.db")); }) { IsBackground = true };
                var close = new Thread(() => local.Dispose()) { IsBackground = true };
                open.Start(); close.Start();
                var o = open.Join(5000); var c = close.Join(5000);
                server.Set(); share.Join(5000);
                _out.WriteLine($"while the share hangs: open of a local database done={o}, dispose of an open local database done={c}; after it answers: open={open.Join(5000)}, dispose={close.Join(5000)}");
                Assert.True(o && c);
            }
            finally { server.Set(); DatabaseFileIdentity.ForcedVolume = previous; }
        }
    }
}
