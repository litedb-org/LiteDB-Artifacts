using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using FluentAssertions;
using LiteDB.Client.Shared;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Internals
{
    public class RevD2_Tests
    {
        private readonly ITestOutputHelper _out;
        public RevD2_Tests(ITestOutputHelper output) => _out = output;

        /// Another account made the directory; it opens it for writing and makes its own lock file while we ask. Not as root.
        [Fact]
        public void A_lock_file_beside_the_creator_of_the_directory()
        {
            var root = Path.Combine(Path.GetTempPath(), "revd-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var refused = 0; var early = 0;
            var random = new Random(1);
            for (var i = 0; i < 3000; i++)
            {
                var directory = Path.Combine(root, i.ToString());
                Directory.CreateDirectory(directory);
                File.SetUnixFileMode(directory, (UnixFileMode)Convert.ToInt32("555", 8));
                using var go = new ManualResetEventSlim();
                var spin = random.Next(0, 3000);
                var creator = new Thread(() =>
                {
                    go.Wait();
                    Thread.SpinWait(spin);
                    File.SetUnixFileMode(directory, (UnixFileMode)Convert.ToInt32("777", 8));
                    AdmissionDirectory.CreateLockFile(Path.Combine(directory, "path-creator.lock"));
                });
                creator.Start();
                Thread.Sleep(0);
                go.Set();
                try { AdmissionDirectory.CreateLockFile(Path.Combine(directory, "path-other.lock")); }
                catch (UnauthorizedAccessException) { refused++; }
                creator.Join();
            }
            Directory.Delete(root, true);
            _out.WriteLine("refused " + refused);
            refused.Should().Be(0);
        }
    }
}
