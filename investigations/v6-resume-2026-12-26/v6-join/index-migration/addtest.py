p='LiteDB.Tests/Engine/RepeatedLocalHour_StaleKeys_Tests.cs'
raw=open(p,'rb').read().decode('utf-8-sig'); crlf='\r\n' in raw; s=raw.replace('\r\n','\n')
t='''        /// <summary>
        /// The first open of a 6.0 prerelease file computes the keys of expressions again, also from compact documents.
        /// Read as local time, this date would come back one hour earlier.
        /// </summary>
        [Theory]
        [InlineData("Legacy")]
        [InlineData("Auto")]
        public void Opening_a_prerelease_file_repairs_date_keys_of_an_expression(string storage)
        {
            using var local = new LocalZone("Europe/Moscow");
            var right = new DateTime(2014, 10, 25, 22, 30, 0, DateTimeKind.Utc);
            var wrong = right.AddHours(-1);
            BsonDocument Document(int id, DateTime date) => new BsonDocument
            {
                ["_id"] = id, ["a long field name that a compact document does not repeat"] = id, ["another long field name"] = "x", ["t"] = date
            };

            using var file = new TempFile();
            using (var engine = new LiteEngine(new EngineSettings
                { Filename = file.Filename, CompactStorage = (CompactStorageMode)Enum.Parse(typeof(CompactStorageMode), storage) }))
            {
                engine.EnsureIndex("rows", "date", BsonExpression.Create("COALESCE($.t, $.u)"), true);
                engine.Insert("rows", Enumerable.Range(1, 20).Select(x => Document(x, wrong.AddDays(x - 1))), BsonAutoId.Int32);
                OrderedIndexFixtures.ReplaceDocument(engine, "rows", Document(1, right));
                engine.Checkpoint();
            }
            OrderedIndexFixtures.ContainsCompactDocument(File.ReadAllBytes(file.Filename)).Should().Be(storage == "Auto");
            OrderedIndexFixtures.SetRevision(file.Filename, null, EnginePragmas.INDEX_ORDERED_VERSION);

            using var db = new LiteDatabase(file.Filename);
            var rows = db.GetCollection("rows");
            CountByIndex(rows, "date", "COALESCE($.t, $.u) = @0", right).Should().Be(1);
            CountByIndex(rows, "date", "COALESCE($.t, $.u) = @0", wrong).Should().Be(0);
            rows.Insert(Document(21, wrong));
            rows.Count().Should().Be(21);
        }

'''
a='        private static int CountByIndex('
assert s.count(a)==1
s=s.replace(a,t+a)
if crlf: s=s.replace('\n','\r\n')
open(p,'wb').write((b'\xef\xbb\xbf' if open(p,'rb').read(3)==b'\xef\xbb\xbf' else b'')+s.encode())
p='LiteDB.Tests/Engine/OrderedIndexFixtures.cs'
b=open(p,'rb').read(); b=b.replace(b'private static bool ContainsCompactDocument',b'internal static bool ContainsCompactDocument'); open(p,'wb').write(b)
