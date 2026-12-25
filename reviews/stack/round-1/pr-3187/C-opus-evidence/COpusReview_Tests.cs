using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using LiteDB.Client.Shared;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Engine
{
    [Collection("DirectProcessHost")]
    public class COpusReview_Tests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "litedb-copus-" + Guid.NewGuid().ToString("N"));
        private string Filename => Path.Combine(_directory, "test.db");
        public COpusReview_Tests(ITestOutputHelper output) { _out = output; Directory.CreateDirectory(_directory); }
        public void Dispose() { try { Directory.Delete(_directory, true); } catch (IOException) { } }

        private ConnectionString OptIn(ConnectionType type = ConnectionType.Direct) =>
            new ConnectionString { Filename = Filename, Connection = type, Admission = AdmissionMode.UnsafeSharedStorage };
        // The whole directory is on NFS, as on a real mount.
        private IDisposable Nfs() => AdmissionTestHooks.VolumeUnder(DatabaseFileIdentity.CanonicalPath(_directory), StorageClass.Network, "nfs4");

        [Theory]
        [InlineData(ConnectionType.Direct)]
        [InlineData(ConnectionType.Shared)]
        public void Rebuild_on_opted_in_storage(ConnectionType type)
        {
            using (Nfs())
            {
                using (var db = new LiteDatabase(OptIn(type)))
                {
                    db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
                    var error = Record.Exception(() => db.Rebuild());
                    _out.WriteLine(type + " rebuild: " + error);
                    var after = Record.Exception(() => _out.WriteLine("count after: " + db.GetCollection("docs").Count()));
                    _out.WriteLine("use after: " + after);
                    foreach (var f in Directory.GetFileSystemEntries(_directory)) _out.WriteLine(f);
                    Assert.Null(error);
                }
            }
        }

        [Fact]
        public void V4_upgrade_on_opted_in_storage()
        {
            File.Copy(V4(), Filename);
            using (Nfs())
            {
                var cs = OptIn(); cs.Upgrade = true;
                var error = Record.Exception(() => { using var db = new LiteDatabase(cs); _out.WriteLine(string.Join(",", db.GetCollectionNames())); });
                _out.WriteLine("" + error);
                Assert.Null(error);
            }
        }

        [Fact]
        public void V4_upgrade_on_local_storage_control()
        {
            File.Copy(V4(), Filename);
            using var db = new LiteDatabase(new ConnectionString { Filename = Filename, Upgrade = true });
            _out.WriteLine(string.Join(",", db.GetCollectionNames()));
        }

        [Fact]
        public void Auto_rebuild_on_opted_in_storage()
        {
            // A 5.0.21 file (no page checksums) that 5.0.21 marked invalid.
            File.Copy(Extract("IndexMigration_5_0_21.zip")[0], Filename);
            using (var s = new FileStream(Filename, FileMode.Open)) { s.Position = HeaderPage.P_INVALID_DATAFILE_STATE; s.WriteByte(1); }
            using (Nfs())
            {
                var cs = OptIn(); cs.AutoRebuild = true;
                var error = Record.Exception(() => { using var db = new LiteDatabase(cs); _out.WriteLine("collections " + db.GetCollectionNames().Count()); });
                _out.WriteLine("" + error);
                Assert.Null(error);
            }
        }

        [Fact]
        public void Auto_rebuild_on_local_storage_control()
        {
            File.Copy(Extract("IndexMigration_5_0_21.zip")[0], Filename);
            using (var s = new FileStream(Filename, FileMode.Open)) { s.Position = HeaderPage.P_INVALID_DATAFILE_STATE; s.WriteByte(1); }
            using var db = new LiteDatabase(new ConnectionString { Filename = Filename, AutoRebuild = true });
            _out.WriteLine("collections " + db.GetCollectionNames().Count() + " " + string.Join(",", Directory.GetFiles(_directory).Select(Path.GetFileName)));
        }

        [Theory]
        [InlineData(ConnectionType.Direct)]
        [InlineData(ConnectionType.Shared)]
        public void Real_5_0_21_file_writable_and_read_only_on_opted_in_storage(ConnectionType type)
        {
            foreach (var file in Extract("IndexMigration_5_0_21.zip"))
            {
                File.Copy(file, Filename, true);
                using (Nfs())
                {
                    var ro = OptIn(type); ro.ReadOnly = true; ro.LegacyIndexScan = true;
                    var error = Record.Exception(() => { using var db = new LiteDatabase(ro); foreach (var c in db.GetCollectionNames()) _out.WriteLine(c + " " + db.GetCollection(c).Count()); });
                    _out.WriteLine(type + " ro " + error);
                    Assert.Null(error);
                    error = Record.Exception(() => { using var db = new LiteDatabase(OptIn(type)); foreach (var c in db.GetCollectionNames()) _out.WriteLine(c + " " + db.GetCollection(c).Count());
                        db.GetCollection("zz").Insert(new BsonDocument()); db.Checkpoint(); _out.WriteLine(db.GetCollection("$database").FindAll().Single()["nativeAdmissionOff"].ToString()); });
                    _out.WriteLine(type + " rw " + error);
                    Assert.Null(error);
                }
                break;
            }
        }

        [Fact]
        public void Stacked_mounts_use_the_top_one()
        {
            if (!Directory.Exists("/proc/sys/fs/binfmt_misc")) return;
            foreach (var l in File.ReadLines("/proc/self/mountinfo").Where(x => x.Contains(" /proc/sys/fs/binfmt_misc "))) _out.WriteLine(l);
            var mount = DatabaseVolumePolicy.Mount("/proc/sys/fs/binfmt_misc/status");
            var format = mount[Array.IndexOf(mount, "-") + 1];
            _out.WriteLine("statfs format of the file: " + new DriveInfo("/proc/sys/fs/binfmt_misc").DriveFormat + ", Mount(): " + format);
            Assert.Equal("binfmt_misc", format);
        }

        private static string V4()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            { var f = Path.Combine(d.FullName, "LiteDB.Tests", "Resources", "v4.db"); if (File.Exists(f)) return f; }
            throw new FileNotFoundException("v4.db");
        }
        private string[] Extract(string name)
        {
            var target = Path.Combine(_directory, "zip"); Directory.CreateDirectory(target);
            var zip = Path.Combine(Path.GetDirectoryName(V4()), name);
            ZipFile.ExtractToDirectory(zip, target);
            return Directory.GetFiles(target, "*.db", SearchOption.AllDirectories);
        }
    }
}
