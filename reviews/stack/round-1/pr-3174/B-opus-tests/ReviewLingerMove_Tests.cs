#if NET8_0_OR_GREATER
using System;
using System.IO;
using FluentAssertions;
using LiteDB.Client.Shared;
using LiteDB.Tests;
using Xunit;

namespace LiteDB.Internals
{
    /// <summary>Review of #3174, focus B: a file (or its directory) renamed after the last Dispose, opened under the new name at once.</summary>
    [Collection("SharedOneFileRegistry")]
    public class ReviewLingerMove_Tests : SharedLingerDutyFixture
    {
        [OneFileTheory]
        [InlineData(0, false, ConnectionType.Shared)]
        [InlineData(0, false, ConnectionType.Direct)]
        [InlineData(Lingering, false, ConnectionType.Shared)]
        [InlineData(Lingering, false, ConnectionType.Direct)]
        [InlineData(Lingering, true, ConnectionType.Shared)]
        public void Renamed_after_dispose_opens_under_its_new_name(int linger, bool directory, ConnectionType next)
        {
            if (DatabaseFileIdentity.Windows) return; // Windows refuses the rename itself (documented).
            using (var db = new LiteDatabase(Connection(linger))) db.GetCollection("docs").Insert(Row(1));
            string moved;
            if (directory) { Directory.Move(_directory, _directory + "-moved"); moved = Path.Combine(_directory + "-moved", "test.db"); }
            else { moved = Filename + ".moved"; File.Move(Filename, moved); }
            try
            {
                using var db = new LiteDatabase(new ConnectionString { Filename = moved, Connection = next, SharedLinger = linger });
                Docs(db).Should().Equal("1=saved");
            }
            finally
            {
                LiteDatabase.ReleaseAllIdle();
                if (directory) Directory.Move(_directory + "-moved", _directory);
            }
        }
    }
}
#endif
