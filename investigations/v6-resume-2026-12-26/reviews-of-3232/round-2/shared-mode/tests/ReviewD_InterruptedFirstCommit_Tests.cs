using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Issues
{
    [Collection("DirectProcessHost")]
    public class ReviewD_InterruptedFirstCommit_Tests
    {
        // Two threads commit for the first time after the open. One opens the WAL writer (a Lazy), the
        // other waits for it in DiskService.CommitGroup. interrupt=false is the control.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void An_interrupted_first_commit_does_not_stop_other_databases(bool interrupt)
        {
            using var file = new TempFile();
            using (var seed = new LiteDatabase(file.Filename)) { seed.GetCollection("a").Insert(new BsonDocument()); seed.GetCollection("b").Insert(new BsonDocument()); }
            using var one = new LiteDatabase(file.Filename);
            using var two = new LiteDatabase(file.Filename);
            using var bystander = new LiteDatabase(file.Filename);
            var host = F(F(one, "_engine"), "_host");
            var pool = (StreamPool)F(F(F(host, "Engine"), "_disk"), "_logPool");
            var opening = new ManualResetEventSlim();
            var go = new ManualResetEventSlim();
            pool.BeforeOpen = () => { pool.BeforeOpen = null; opening.Set(); go.Wait(10000); };
            Exception first = null, second = null;
            var a = new Thread(() => first = Record.Exception(() => one.GetCollection("a").Insert(new BsonDocument())));
            var b = new Thread(() => second = Record.Exception(() => two.GetCollection("b").Insert(new BsonDocument())));
            a.Start(); opening.Wait(10000).Should().BeTrue();
            b.Start(); Thread.Sleep(300);
            if (interrupt) b.Interrupt();
            Thread.Sleep(200); go.Set();
            a.Join(20000).Should().BeTrue(); b.Join(20000).Should().BeTrue();

            var other = Record.Exception(() => bystander.GetCollection("a").Count());
            $"first={first?.Message}\nsecond={second?.GetType().Name}\nbystander={other?.Message}".Should().Be("first=\nsecond=" + (interrupt ? second?.GetType().Name : "") + "\nbystander=");
        }

        private static object F(object o, string n)
        {
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(n, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null) return f.GetValue(o);
            }
            throw new MissingFieldException(o.GetType().Name, n);
        }
    }
}
