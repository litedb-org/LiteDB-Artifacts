#if NET8_0_OR_GREATER
using System;
using System.IO;
using FluentAssertions;
using LiteDB.Client.Shared;
using Xunit;
namespace LiteDB.Tests.Engine
{
    [Collection("DirectProcessHost")]
    public class ReviewD_Tests
    {
        [Fact]
        public void Existing_network_rebuild_guard_still_passes()
        {
            using var original = new DirectHostSafety_Tests();
            original.Network_storage_opens_creates_and_rebuilds_with_the_unsafe_shared_storage_opt_in();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Opted_in_rebuild_keeps_admission_for_its_candidate(bool globalOptIn)
        {
            var dir = Path.Combine(Path.GetTempPath(), "litedb-review-d-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "real.db");
            var previous = LiteDB.Engine.EngineSettings.TestDefaultAdmission;
            LiteDB.Engine.EngineSettings.TestDefaultAdmission = globalOptIn ? AdmissionMode.UnsafeSharedStorage : (AdmissionMode?)null;
            try
            {
                using var hook = AdmissionTestHooks.VolumeUnder(DatabaseFileIdentity.CanonicalPath(dir), StorageClass.Network, "nfs4");
                using var db = new LiteDatabase(new ConnectionString { Filename = file, Admission = AdmissionMode.UnsafeSharedStorage });
                db.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
                db.Rebuild();
                db.GetCollection("docs").Count().Should().Be(1);
            }
            finally { LiteDB.Engine.EngineSettings.TestDefaultAdmission = previous; Directory.Delete(dir, true); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Abi_less_symlink_facades_share_commits(bool abiLess)
        {
            var dir = Path.Combine(Path.GetTempPath(), "litedb-review-d-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "real.db");
            var alias = Path.Combine(dir, "alias.db");
            try
            {
                using var hook = abiLess ? AdmissionTestHooks.UnsupportedPlatform(file) : null;
                using var first = new LiteDatabase(file);
                first.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 1 });
                first.Checkpoint();
                File.CreateSymbolicLink(alias, file);
                using var second = new LiteDatabase(alias);
                first.GetCollection("docs").Insert(new BsonDocument { ["_id"] = 2 });
                second.GetCollection("docs").Count().Should().Be(2, "both paths name one physical database in one process");
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
#endif
