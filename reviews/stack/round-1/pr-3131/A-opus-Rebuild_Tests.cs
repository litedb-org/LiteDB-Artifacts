using System;
using System.IO;
using FluentAssertions;
using LiteDB.Client.Shared;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Engine
{
    [Trait("Suite", "AOpus")]
    public class AOpusRebuildOptIn_Tests : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "aopus-" + Guid.NewGuid().ToString("N"));
        public AOpusRebuildOptIn_Tests() => Directory.CreateDirectory(_directory);
        public void Dispose() { try { Directory.Delete(_directory, true); } catch { } }

        [Theory]
        [InlineData(ConnectionType.Direct)]
        [InlineData(ConnectionType.Shared)]
        public void Rebuild_on_network_storage_with_the_opt_in_when_the_whole_directory_is_network_storage(ConnectionType type)
        {
            var filename = Path.Combine(_directory, "test.db");
            var canonical = Path.GetDirectoryName(DatabaseFileIdentity.CanonicalPath(filename));
            using (AdmissionTestHooks.VolumeUnder(canonical, StorageClass.Network, "nfs4"))
            {
                var c = new ConnectionString { Filename = filename, Connection = type, Admission = AdmissionMode.UnsafeSharedStorage };
                using var db = new LiteDatabase(c);
                db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
                db.Rebuild();
                db.GetCollection("docs").Count().Should().Be(1);
            }
        }

        // Auto-Rebuild of a data file marked invalid (as 5.x marks it) on the same storage.
        [Fact]
        public void Auto_rebuild_on_network_storage_with_the_opt_in()
        {
            var filename = Path.Combine(_directory, "auto.db");
            using (var db = new LiteDatabase(filename)) db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
            using (var db = new LiteEngine(filename)) db.Checkpoint();
            var probe = new AOpusMark(filename);
            var canonical = Path.GetDirectoryName(DatabaseFileIdentity.CanonicalPath(filename));
            using (AdmissionTestHooks.VolumeUnder(canonical, StorageClass.Network, "nfs4"))
            {
                var c = new ConnectionString { Filename = filename, AutoRebuild = true, Admission = AdmissionMode.UnsafeSharedStorage };
                for (var i = 0; i < 2; i++)
                {
                    using var db = new LiteDatabase(c);
                    db.GetCollection("docs").Count().Should().Be(1);
                }
            }
        }

        // Upgrade=true of a LiteDB 4 file on the same storage.
        [Fact]
        public void V4_upgrade_on_network_storage_with_the_opt_in()
        {
            var filename = Path.Combine(_directory, "v4.db");
            File.Copy(TestResource.GetPath("v4.db"), filename);
            var canonical = Path.GetDirectoryName(DatabaseFileIdentity.CanonicalPath(filename));
            using (AdmissionTestHooks.VolumeUnder(canonical, StorageClass.Network, "nfs4"))
            {
                var c = new ConnectionString { Filename = filename, Upgrade = true, Admission = AdmissionMode.UnsafeSharedStorage };
                using var db = new LiteDatabase(c);
                db.GetCollectionNames().Should().NotBeEmpty();
            }
        }

        private sealed class AOpusMark
        {
            public AOpusMark(string filename)
            {
                var bytes = File.ReadAllBytes(filename);
                bytes[HeaderPage.P_INVALID_DATAFILE_STATE] = 1;
                PageChecksum.Write(new BufferSlice(bytes, 0, Constants.PAGE_SIZE));
                File.WriteAllBytes(filename, bytes);
            }
        }
    }
}
