using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using LiteDB.Engine;
using LiteDB.Tests;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Internals
{
    [Collection("FailedSyncFiles")]
    public class FailedSyncFiles_Tests
    {
        private static readonly DateTime Mark = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private readonly ITestOutputHelper _output;
        public FailedSyncFiles_Tests(ITestOutputHelper output) => _output = output;

        /// <summary>
        /// An engine opens a database with commits in its log, and the sync that this open makes of one file fails.
        /// The bytes may be dropped from the device now, so that engine must write them again.
        /// The time stamp of the file, set at the failing sync, tells whether anything was written after it.
        /// </summary>
        [Theory]
        [InlineData(null, true)]
        [InlineData("secret", true)]
        [InlineData("secret", false)]
        public void A_failed_sync_of_an_open_is_followed_by_a_write(string password, bool log)
        {
            using var file = new TempFile();
            var name = log ? FileHelper.GetLogFile(file.Filename) : file.Filename;
            LiteEngine Open() => new LiteEngine(new EngineSettings { Filename = file.Filename, Password = password, BypassDirectHost = true });
            var fail = false;
            var failed = false;
            NativeFileSync.SimulateErrno = path =>
            {
                if (!fail || failed || !path.EndsWith(Path.GetFileName(name))) return 0;
                failed = true;
                File.SetLastWriteTimeUtc(name, Mark);
                return 5;
            };
            try
            {
                var setup = Open();
                using (var db = new LiteDatabase(setup))
                {
                    db.Pragma("CHECKPOINT", 0);
                    for (var i = 0; i < 5; i++) db.GetCollection("c").Insert(new BsonDocument { ["_id"] = i });
                }
                Assert.True(new FileInfo(FileHelper.GetLogFile(file.Filename)).Length > 0);
                fail = true;
                string where = "open";
                var error = Assert.ThrowsAny<Exception>(() =>
                {
                    using var db = new LiteDatabase(Open());
                    where = "commit";
                    db.GetCollection("c").Insert(new BsonDocument { ["_id"] = 100 });
                });
                _output.WriteLine($"{where}: {error.GetType().Name} {error.Message}\n{error.StackTrace}");
                Assert.True(failed);
                Assert.True(File.GetLastWriteTimeUtc(name) != Mark, $"{Path.GetFileName(name)} was not written again after the failed sync (at {where})");
            }
            finally { NativeFileSync.SimulateErrno = null; }
        }
    }
}
