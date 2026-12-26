using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LiteDB.Engine;
using Xunit;
using Xunit.Abstractions;

namespace LiteDB.Tests.RevC
{
    // An ordinary reader opened before the handle began ends inside the handle's lazy input.
    public class ReaderEndInHandle_Tests
    {
        private readonly ITestOutputHelper _out;
        public ReaderEndInHandle_Tests(ITestOutputHelper o) { _out = o; }
        private static BsonDocument Row(int id) => new BsonDocument { ["_id"] = id, ["p"] = new string('p', 500) };
        private static int Open(string name) => Directory.GetFiles("/proc/self/fd").Count(x => { try { return new FileInfo(x).LinkTarget?.Contains(Path.GetFileNameWithoutExtension(name)) == true; } catch { return false; } });

        [Theory]
        [InlineData("Connection=Direct", false, true)]
        [InlineData("Connection=Direct", true, true)]
        [InlineData("Connection=Shared", false, true)]
        [InlineData("Connection=Shared", true, true)]
        [InlineData("Connection=Shared", true, false)] // control: the reader ends after the handle's call
        [InlineData("Connection=Shared;Shared One File=false", false, true)]
        [InlineData("Connection=Shared;Shared One File=false", false, false)] // control
        [InlineData("Connection=Shared;Shared One File=false", true, true)]
        [InlineData("Connection=Shared", false, false)] // control
        public void Reader_ends_inside_the_input(string cs, bool other, bool inside)
        {
            using var file = new TempFile();
            using var db = new LiteDatabase($"Filename={file.Filename};{cs}"); using var peer = new LiteDatabase($"Filename={file.Filename};{cs}");
            db.GetCollection("a").Insert(Enumerable.Range(1, 2000).Select(Row));
            peer.GetCollection("a").Count(); 
            var errors = new List<Exception>(); int before = 0;
            for (var i = 0; i < 5; i++)
            {
                var e = (other ? peer : db).GetCollection("a").FindAll().GetEnumerator(); e.MoveNext();
                IEnumerable<BsonDocument> S() { for (var n = 0; inside ? e.MoveNext() : n < 1990 && e.MoveNext(); n++) yield return e.Current; }
                var error = Record.Exception(() => { using var tx = db.BeginTransaction(); tx.GetCollection("b" + i).Insert(S()); tx.Commit(); });
                e.Dispose();
                if (error != null) errors.Add(error);
                if (i == 0) before = Open(file.Filename);
            }
            _out.WriteLine($"{cs} other={other} inside={inside}: errors {errors.Count}/5, open files after round 1: {before}, after round 5: {Open(file.Filename)}, rows b0={db.GetCollection("b0").Count()}");
            if (errors.Count > 0) _out.WriteLine(string.Join("|", errors.Select(x => x.Message).Distinct())); if (errors.Count > 0 && Environment.GetEnvironmentVariable("REVC_STACK") != null) _out.WriteLine(errors[0].ToString().Replace("\n   at ", "\n   @ "));
            Assert.Empty(errors);
        }
    }
}
