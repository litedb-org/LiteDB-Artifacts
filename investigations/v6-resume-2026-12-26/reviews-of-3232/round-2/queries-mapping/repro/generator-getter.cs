using LiteDB; using var db=new LiteDatabase(":memory:",Mp());

var c=db.GetGeneratedCollection<M>("m"); c.Insert(new M{Id=1,Name="gen"}); db.GetCollection<M>("r").Insert(new M{Id=1,Name="refl"});
Console.WriteLine("generated  "+db.GetCollection("m").FindById(1).ToString()); Console.WriteLine("reflection "+db.GetCollection("r").FindById(1).ToString());
BsonMapper Mp(){var m=new BsonMapper();LiteDB.Generated.LiteDbGeneratedMappings.Register(m);return m;}
public class B{public virtual string Name{get;set;}="";}
[BsonSourceGenerated] public sealed class M:B{public int Id{get;set;} public override string Name=>base.Name+"!";}
