using System;
using System.IO;
using LiteDB.Client.Shared;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;
#pragma warning disable LITEDB_EXPERIMENTAL_COORDINATOR
namespace LiteDB.Tests.Engine
{
    [Collection("DirectProcessHost")]
    public class LeadMore_Tests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _d = Path.Combine(Path.GetTempPath(), "lead3187-" + Guid.NewGuid().ToString("N"));
        public LeadMore_Tests(ITestOutputHelper o) { _out = o; Directory.CreateDirectory(_d); }
        public void Dispose() { try { Directory.Delete(_d, true); } catch { } }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Mode2_is_refused_under_the_optin(bool coordinated)
        {
            using (AdmissionTestHooks.VolumeUnder(DatabaseFileIdentity.CanonicalPath(_d), StorageClass.Network, "nfs4"))
            {
                var s = new EngineSettings { Filename = Path.Combine(_d, "x.db"), Admission = AdmissionMode.UnsafeSharedStorage, CheckpointSyncs = 2, CheckpointSyncsExperimental = true };
                var e = Record.Exception(() =>
                {
                    using ILiteEngine engine = coordinated ? new CoordinatedEngine(s) : new LiteEngine(s);
                    engine.Insert("docs", new[] { new BsonDocument { ["_id"] = 1 } }, BsonAutoId.Int32);
                });
                _out.WriteLine(e?.GetType().Name ?? "accepted");
                Assert.IsType<NotSupportedException>(e);
            }
        }

        [Fact]
        public void Stacked_mount()
        {
            const string f = "/proc/sys/fs/binfmt_misc/status";
            var m = DatabaseVolumePolicy.Mount(f);
            _out.WriteLine(string.Join(" ", m));
            Assert.Contains("binfmt_misc", m[Array.IndexOf(m, "-") + 1]);
        }
    }
}
