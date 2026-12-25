using System;
using System.Linq;
using Xunit;

namespace LiteDB.Tests.Engine
{
    public class TransactionHandleMetadataReview_Tests
    {
        [Theory]
        [InlineData(false, "$cols")]
        [InlineData(false, "$indexes")]
        [InlineData(true, "$cols")]
        [InlineData(true, "$indexes")]
        public void Handle_system_metadata_sees_its_new_collection(bool shared, string system)
        {
            using var file = new TempFile();
            using var db = new LiteDatabase(new ConnectionString { Filename = file,
                Connection = shared ? ConnectionType.Shared : ConnectionType.Direct });
            using var tx = db.BeginTransaction();
            tx.GetCollection("new_rows").Insert(new BsonDocument { ["_id"] = 1 });
            tx.GetCollection("new_rows").EnsureIndex("value");
            Assert.Contains("new_rows", tx.GetCollectionNames());
            var metadata = tx.GetCollection(system).FindAll().ToArray();
            Assert.Contains(metadata, row => row[system == "$cols" ? "name" : "collection"].AsString == "new_rows");
        }
    }
}
