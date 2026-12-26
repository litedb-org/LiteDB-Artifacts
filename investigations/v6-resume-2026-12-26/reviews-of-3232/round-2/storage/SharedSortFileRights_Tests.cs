using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Engine
{
    /// <summary>Review round 2, storage, S1: a large sort of a Shared read leaves the rights and the place of the database.</summary>
    public class SharedSortFileRights_Tests : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "sort-rights-" + Guid.NewGuid().ToString("N"));
        private readonly string _database;

        public SharedSortFileRights_Tests()
        {
            Directory.CreateDirectory(_directory);
            _database = Path.Combine(_directory, "x.db");
            using var db = new LiteDatabase(_database);
            db.GetCollection("d").InsertBulk(Enumerable.Range(1, 80000)
                .Select(i => new BsonDocument { ["_id"] = i, ["x"] = "SECRET-" + i * 7919L % 1000003 + new string('s', 200) }));
        }

        public void Dispose()
        {
            LiteDatabase.ReleaseAllIdle();
            Directory.Delete(_directory, true);
        }

        [Theory]
        [InlineData("Direct")]
        [InlineData("Shared")]
        [InlineData("Shared;Shared One File=false")]
        public void The_sort_file_has_the_rights_of_the_database(string connection)
        {
            if (OperatingSystem.IsWindows()) return;
            File.SetUnixFileMode(_database, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            using var db = new LiteDatabase("Filename=" + _database + ";Connection=" + connection);
            var before = Directory.GetFiles(Path.GetTempPath(), "litedb_*.db");
            using var reader = db.GetCollection("d").Query().OrderBy("x").Select("{x}").ExecuteReader();
            reader.Read().Should().BeTrue();
            var files = Directory.GetFiles(Path.GetTempPath(), "litedb_*.db").Except(before)
                .Concat(Directory.GetFiles(_directory, "*-tmp*")).ToArray();
            files.Should().NotBeEmpty("80,000 keys of 200 characters do not fit into the memory of the sort");
            foreach (var file in files)
                File.GetUnixFileMode(file).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite, file);
        }
    }
}
