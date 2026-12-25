using System.IO;
using System.Linq;
using FluentAssertions;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Engine
{
    // PrimaryKeyDeleteRange_Tests.Read_transform_retains_query_callback_semantics with the one setting it
    // lacks: DeleteMany takes the range path only when DurableCommits is false.
    public class DOpusReadTransformDelete_Tests
    {
        [Theory]
        [InlineData(true)]  // as the shipped test (default): passes with and without the ReadTransform guard
        [InlineData(false)] // fails when the guard is removed from LiteEngine.DeleteMany
        public void Read_transform_is_called_by_a_range_delete(bool durable)
        {
            var calls = 0;
            using var engine = new LiteEngine(new EngineSettings
            {
                DataStream = new MemoryStream(), DurableCommits = durable,
                ReadTransform = (collection, value) => { calls++; return value; }
            });
            using var db = new LiteDatabase(engine, disposeOnClose: false);
            db.GetCollection("docs").Insert(Enumerable.Range(1, 10).Select(n => new BsonDocument { ["_id"] = n }));
            db.GetCollection("docs").DeleteMany("_id <= 5").Should().Be(5);
            calls.Should().BeGreaterThan(0);
        }
    }
}
