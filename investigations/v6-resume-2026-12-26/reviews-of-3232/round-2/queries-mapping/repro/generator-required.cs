using LiteDB; using var db=new LiteDatabase(":memory:",Mp());
var c=db.GetGeneratedCollection<M>("m"); c.Insert(new M{Id=1,Name="x"}); Console.WriteLine(c.FindById(1).Name);
BsonMapper Mp(){var m=new BsonMapper();LiteDB.Generated.LiteDbGeneratedMappings.Register(m);return m;}
[BsonSourceGenerated] public sealed class M{public int Id{get;set;} public required string Name{get;set;}}
