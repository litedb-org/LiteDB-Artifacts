using System;
using System.IO;
using FluentAssertions;
using LiteDB.Client.Shared;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.Engine
{
    [Collection("DirectProcessHost")]
    public class LeadVerify_Tests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "lead3187-" + Guid.NewGuid().ToString("N"));
        private string Filename => Path.Combine(_directory, "test.db");
        public LeadVerify_Tests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_directory); }
        public void Dispose() { try { Directory.Delete(_directory, true); } catch { } }

        [Theory]
        [InlineData(ConnectionType.Direct)]
        [InlineData(ConnectionType.Shared)]
        public void Rebuild_with_optin_on_network_storage(ConnectionType type)
        {
            using (AdmissionTestHooks.VolumeUnder(DatabaseFileIdentity.CanonicalPath(_directory), StorageClass.Network, "nfs4"))
            using (var db = new LiteDatabase(new ConnectionString { Filename = Filename, Connection = type, Admission = AdmissionMode.UnsafeSharedStorage }))
            {
                db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
                var e = Record.Exception(() => db.Rebuild());
                _out.WriteLine(e?.ToString() ?? "rebuild ok");
                db.GetCollection("docs").Count().Should().Be(1);
                e.Should().BeNull();
            }
        }

        [Fact]
        public void Upgrade_v4_with_optin_on_network_storage()
        {
            var source = "/tmp/scratchpad/top/LiteDB.Tests/Resources/v4.db";
            if (!File.Exists(source)) { _out.WriteLine("no v4 at " + source); throw new FileNotFoundException(source); }
            File.Copy(source, Filename);
            using (AdmissionTestHooks.VolumeUnder(DatabaseFileIdentity.CanonicalPath(_directory), StorageClass.Network, "nfs4"))
            {
                using var db = new LiteDatabase(new ConnectionString { Filename = Filename, Upgrade = true, Password = null, Admission = AdmissionMode.UnsafeSharedStorage });
                foreach (var n in db.GetCollectionNames()) _out.WriteLine(n);
            }
        }

        [Theory]
        [InlineData(ConnectionType.Direct)]
        [InlineData(ConnectionType.Shared)]
        public void Abiless_rebuild_through_symlink(ConnectionType type)
        {
            var target = Path.Combine(_directory, "real"); Directory.CreateDirectory(target);
            var real = Path.Combine(target, "test.db");
            using (var db = new LiteDatabase(real)) db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
            var alias = Path.Combine(_directory, "alias.db");
            File.CreateSymbolicLink(alias, real);
            using (AdmissionTestHooks.UnsupportedPlatform(alias))
            using (AdmissionTestHooks.UnsupportedPlatform(real))
            {
                using (var db = new LiteDatabase(new ConnectionString { Filename = alias, Connection = type }))
                {
                    db.Rebuild();
                    db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 2 });
                }
                _out.WriteLine("alias is link: " + (new FileInfo(alias).LinkTarget ?? "NO, a regular file"));
                foreach (var f in Directory.GetFiles(_directory, "*", SearchOption.AllDirectories)) _out.WriteLine(f);
                using var again = new LiteDatabase(new ConnectionString { Filename = real, Connection = type });
                again.GetCollection("docs").Count().Should().Be(2);
            }
        }

        [Fact]
        public void Abiless_wal_of_alias_is_separate()
        {
            var target = Path.Combine(_directory, "real"); Directory.CreateDirectory(target);
            var real = Path.Combine(target, "test.db");
            using (var db = new LiteDatabase(real)) db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
            var alias = Path.Combine(_directory, "alias.db");
            File.CreateSymbolicLink(alias, real);
            using (AdmissionTestHooks.UnsupportedPlatform(alias))
            using (AdmissionTestHooks.UnsupportedPlatform(real))
            {
                using var a = new LiteDatabase(alias);
                a.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 2 });
                using var b = new LiteDatabase(real);
                _out.WriteLine("second engine opened next to first; sees " + b.GetCollection("docs").Count());
                foreach (var f in Directory.GetFiles(_directory, "*", SearchOption.AllDirectories)) _out.WriteLine(f);
                b.GetCollection("docs").Count().Should().Be(2);
            }
        }
    }
}
