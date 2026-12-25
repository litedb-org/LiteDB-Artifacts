#if NET8_0_OR_GREATER
using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using LiteDB.Tests;
using Xunit;

namespace LiteDB.Internals
{
    // Both fail at bce0a5431; they state the expected behaviour.
    public class Review3146Lead_Tests
    {
        [OneFileTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void Closed_database_opens_in_shared_mode_after_its_folder_was_moved_or_copied(bool copy)
        {
            var root = Path.Combine(SharedMappedDirectory.Root, "litedb-moved-" + Guid.NewGuid().ToString("N"));
            var before = Directory.CreateDirectory(Path.Combine(root, "before")).FullName;
            var after = Path.Combine(root, "after");
            try
            {
                using (var db = Open(Path.Combine(before, "t.db"))) db.GetCollection("a").Insert(new BsonDocument { ["_id"] = 1 });
                File.Exists(Path.Combine(before, "t.db-shm")).Should().BeTrue("the one-file protocol leaves it after closing");
                if (copy)
                {
                    Directory.CreateDirectory(after);
                    foreach (var name in new[] { "t.db", "t.db-shm" }) File.Copy(Path.Combine(before, name), Path.Combine(after, name));
                }
                else Directory.Move(before, after);
                using var moved = Open(Path.Combine(after, "t.db"));
                moved.GetCollection("a").Count().Should().Be(1);
            }
            finally { Directory.Delete(root, true); }
        }

        [OneFileFact]
        public void Result_disposed_after_its_connection_does_not_throw()
        {
            var root = Directory.CreateDirectory(Path.Combine(SharedMappedDirectory.Root, "litedb-late-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var db = Open(Path.Combine(root, "t.db"));
                db.GetCollection("a").Insert(Enumerable.Range(0, 3000).Select(i => new BsonDocument { ["_id"] = i, ["s"] = new string('x', 500) }));
                var reader = db.GetCollection("a").Query().ForUpdate().ExecuteReader();
                reader.Read().Should().BeTrue();
                db.Dispose();
                Action dispose = () => reader.Dispose();
                dispose.Should().NotThrow();
            }
            finally { Directory.Delete(root, true); }
        }

        private static LiteDatabase Open(string file) => new LiteDatabase("filename=" + file + ";connection=shared;shared linger=0");
    }
}
#endif
