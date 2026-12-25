#if NET8_0_OR_GREATER
using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using LiteDB.Client.Shared;
using Xunit;

namespace LiteDB.Tests.Engine
{
    // PR #3132 review, round 1. Every test fails at bce0a5431. Copy to LiteDB.Tests/Engine/ and run with
    // --filter FullyQualifiedName~Review3132. Finding numbers are those of RESULT.md.
    public class Review3132_Tests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "review-3132-" + Guid.NewGuid().ToString("N"));
        private string Folder => Path.Combine(_root, "a");
        private string Filename => Path.Combine(Folder, "x.db");
        public Review3132_Tests() => Directory.CreateDirectory(Folder);
        public void Dispose() { LiteDatabase.ReleaseAllIdle(); Directory.Delete(_root, true); }

        private static LiteDatabase Shared(string file, string more = "") => new LiteDatabase("filename=" + file + ";connection=shared" + more);
        private static void Insert(LiteDatabase db) => db.GetCollection("c").Insert(new BsonDocument { ["x"] = 1 });
        private static int Count(LiteDatabase db) => db.GetCollection("c").Count();
        private void Create() { using (var db = Shared(Filename)) Insert(db); LiteDatabase.ReleaseAllIdle(); }

        [OneFileTheory]
        [InlineData("move")]
        [InlineData("copy")]
        public void F1_Closed_database_opens_at_another_path(string how)
        {
            this.Create();
            var other = Path.Combine(_root, "b");
            if (how == "move") Directory.Move(Folder, other);
            else
            {
                Directory.CreateDirectory(other);
                foreach (var file in Directory.GetFiles(Folder)) File.Copy(file, Path.Combine(other, Path.GetFileName(file)));
            }
            using var db = Shared(Path.Combine(other, "x.db"));
            Count(db).Should().Be(1);
        }

        [OneFileFact]
        public void F2_Shared_files_take_the_access_of_the_data_file()
        {
            if (OperatingSystem.IsWindows()) return;
            this.Create();
            const UnixFileMode all = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite;
            File.SetUnixFileMode(Filename, all);
            foreach (var file in Directory.GetFiles(Folder).Where(f => f != Filename)) File.Delete(file);
            using var db = Shared(Filename);
            Insert(db);
            File.GetUnixFileMode(Filename + "-shm").Should().Be(all);
            File.GetUnixFileMode(Path.Combine(Folder, "x-log.db")).Should().Be(all);
        }

        [OneFileFact]
        public void F11_First_opener_resets_two_valid_but_different_envelopes()
        {
            this.Create();
            var older = File.ReadAllBytes(Filename + "-shm");
            File.Delete(Filename + "-shm");
            using (var db = Shared(Filename)) Insert(db);
            LiteDatabase.ReleaseAllIdle();
            var bytes = File.ReadAllBytes(Filename + "-shm");
            Buffer.BlockCopy(older, 0, bytes, 0, 256);
            File.WriteAllBytes(Filename + "-shm", bytes);
            using var again = Shared(Filename);
            Count(again).Should().Be(2);
        }

        [OneFileTheory]
        [InlineData(";upgrade=true")]
        [InlineData(";initial size=1MB")]
        public void F8_Options_of_creation_do_not_refuse_a_second_connection(string option)
        {
            using var first = Shared(Filename, option);
            Insert(first);
            using var second = Shared(Filename);
            Count(second).Should().Be(1);
        }

        [OneFileFact]
        public void F8_Wrong_password_is_reported_as_such_beside_an_open_connection()
        {
            using var first = Shared(Filename, ";password=x");
            Insert(first);
            Action open = () => { using var second = Shared(Filename, ";password=y"); Count(second); };
            open.Should().Throw<LiteException>().Which.ErrorCode.Should().Be(217);
        }

        [OneFileFact]
        public void F12_File_renamed_after_dispose_opens_under_its_new_name()
        {
            if (OperatingSystem.IsWindows()) return;
            using (var db = Shared(Filename)) Insert(db);
            var renamed = Path.Combine(Folder, "y.db");
            File.Move(Filename, renamed);
            using var again = Shared(renamed);
            Count(again).Should().Be(1);
        }

        [OneFileFact]
        public void F13_Missing_file_opened_read_only_throws_the_documented_error()
        {
            Action open = () => { using var db = Shared(Filename, ";readonly=true"); Count(db); };
            open.Should().Throw<LiteException>().Which.ErrorCode.Should().Be(101);
        }
    }
}
#endif
