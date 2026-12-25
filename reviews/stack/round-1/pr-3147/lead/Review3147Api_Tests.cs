using System;
using System.Linq;
using Xunit;

namespace LiteDB.Tests.Issues
{
    // Lead review of #3147, round 1, public API. Unless marked as control, each test FAILS on bce0a5431 and 67b60845d.
    public class Review3147Api_Tests
    {
        private static BsonDocument Row(int id) => new BsonDocument { ["_id"] = id };
        private static LiteDatabase Open(TempFile file, string mode) => new LiteDatabase($"Filename={file.Filename};Connection={mode}");

        [Theory]
        [InlineData("Direct")]
        [InlineData("Shared")]
        public void Rollback_in_a_catch_block_keeps_the_original_error(string mode)
        {
            using var file = new TempFile();
            using var db = Open(file, mode);
            db.GetCollection("o").Insert(Row(1));
            var error = Assert.Throws<LiteException>(() =>
            {
                using var tx = db.BeginTransaction();
                try { tx.GetCollection("o").Insert(Row(1)); tx.Commit(); }
                catch { tx.Rollback(); throw; }
            });
            Assert.Equal(LiteException.INDEX_DUPLICATE_KEY, error.ErrorCode);
        }

        [Fact] // control, passes
        public void Legacy_rollback_in_a_catch_block_keeps_the_original_error()
        {
            using var file = new TempFile();
            using var db = Open(file, "Direct");
            db.GetCollection("o").Insert(Row(1));
            var error = Assert.Throws<LiteException>(() =>
            {
                db.BeginTrans();
                try { db.GetCollection("o").Insert(Row(1)); db.Commit(); }
                catch { db.Rollback(); throw; }
            });
            Assert.Equal(LiteException.INDEX_DUPLICATE_KEY, error.ErrorCode);
        }

        [Theory]
        [InlineData("Direct")]
        [InlineData("Shared")]
        public void A_lazy_query_of_the_handle_is_a_valid_input_of_its_write(string mode)
        {
            using var file = new TempFile();
            using var db = Open(file, mode);
            db.GetCollection("a").Insert(Enumerable.Range(1, 5).Select(Row));
            using var tx = db.BeginTransaction();
            tx.GetCollection("b").Insert(Row(100));
            Assert.Equal(5, tx.GetCollection("b").Insert(tx.GetCollection("a").FindAll()));
            tx.Commit();
            Assert.Equal(6, db.GetCollection("b").Count());
        }

        [Fact] // control, passes
        public void Legacy_lazy_query_is_a_valid_input_of_a_write()
        {
            using var file = new TempFile();
            using var db = Open(file, "Direct");
            db.GetCollection("a").Insert(Enumerable.Range(1, 5).Select(Row));
            db.BeginTrans();
            Assert.Equal(5, db.GetCollection("b").Insert(db.GetCollection("a").FindAll()));
            db.Commit();
        }

        [Fact]
        public void An_empty_First_does_not_end_the_handle()
        {
            using var file = new TempFile();
            using var db = Open(file, "Direct");
            using var tx = db.BeginTransaction();
            var rows = tx.GetCollection("a");
            rows.Insert(Row(1));
            Assert.Throws<InvalidOperationException>(() => rows.Query().Where("_id = 999").First());
            Assert.Equal(LiteTransactionState.Active, tx.State);
        }

        [Fact] // control for the guide: "or enumerate it to its end before Commit"
        public void A_reader_read_to_its_end_does_not_block_commit()
        {
            using var file = new TempFile();
            using var db = Open(file, "Direct");
            using var tx = db.BeginTransaction();
            tx.GetCollection("a").Insert(Row(1));
            var reader = tx.GetCollection("a").Query().ExecuteReader();
            while (reader.Read()) { }
            tx.Commit();
        }

        [Fact]
        public void Begin_behind_the_own_legacy_transaction_does_not_blame_another_facade()
        {
            using var file = new TempFile();
            using var db = Open(file, "Direct");
            db.BeginTrans();
            var error = Assert.Throws<LiteException>(() => db.BeginTransaction());
            db.Rollback();
            Assert.DoesNotContain("Another LiteDB facade", error.Message);
        }
    }
}
