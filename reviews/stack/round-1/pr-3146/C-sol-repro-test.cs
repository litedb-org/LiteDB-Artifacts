#if NET8_0_OR_GREATER
using System;
using FluentAssertions;
using LiteDB.Client.Shared;
using LiteDB.Engine;
using LiteDB.Tests;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Internals
{
    public class SharedOneFileDefaultCReview_Tests
    {
        private readonly ITestOutputHelper _output;
        public SharedOneFileDefaultCReview_Tests(ITestOutputHelper output) => _output = output;
        [OneFileTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void Constructor_during_a_valid_remote_transaction(bool legacy)
        {
            using var files = new SharedOneFilePublicationFixture();
            var settings = new EngineSettings { Filename = files.Filename };
            if (legacy) settings.SharedOneFile = false;
            using var owner = new SharedEngine(settings);
            owner.BeginTrans().Should().BeTrue();
            try
            {
                using var child = new MvccProcess("review-c-default-open", files.Filename, null, legacy ? "legacy" : "default");
                child.Expect("starting").GetAwaiter().GetResult();
                var line = child.ReadLine(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                _output.WriteLine(line);
                if (legacy) line.Should().StartWith("opened ");
                else line.Should().StartWith("failed ").And.EndWith("IOException: " + SharedMemoryAuthority.ValidationTimedOut);
                owner.Rollback().Should().BeTrue();
                child.Send("close");
                child.Expect("done").GetAwaiter().GetResult();
                child.Finish().GetAwaiter().GetResult();
            }
            finally { owner.Rollback(); }
        }
    }
}
#endif
