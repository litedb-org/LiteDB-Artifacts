using System; using System.IO; using LiteDB.Engine; using Xunit;
namespace LiteDB.Tests.Engine
{
    // A Rebuild that fails after it closed the core: the core must be drained, and the next call and a second connection must work.
    public class Rev6_ReopenFails_Tests
    {
        [Theory, InlineData("after-source-backup"), InlineData("none")]
        public void A_rebuild_that_fails_after_the_close(string stage)
        {
            using var file = new TempFile();
            using var e = new SharedEngine(new EngineSettings { Filename = file.Filename });
            e.Insert("a", new[] { new BsonDocument { ["_id"] = 1 } }, BsonAutoId.Int32);
            var hit = false; Exception error;
            var old = RebuildService.SimulateInstallFailure;
            RebuildService.SimulateInstallFailure = s => { if (s == stage) { hit = true; throw new IOException("stage"); } };
            try { error = Record.Exception(() => e.Rebuild(new RebuildOptions())); } finally { RebuildService.SimulateInstallFailure = old; }
            Assert.Equal(stage != "none", hit); Assert.Equal(hit, error != null);
            using (var peer = new LiteDatabase("connection=shared;filename=" + file.Filename)) { peer.Timeout = TimeSpan.FromSeconds(10); peer.GetCollection("a").Insert(new BsonDocument { ["_id"] = 2 }); }
            e.Insert("a", new[] { new BsonDocument { ["_id"] = 3 } }, BsonAutoId.Int32);
            using var r = e.Query("a", new Query()); var n = 0; while (r.Read()) n++; Assert.Equal(3, n);
        }
    }
}
