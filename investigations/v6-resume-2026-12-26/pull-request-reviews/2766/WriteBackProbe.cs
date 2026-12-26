using LiteDB; using LiteDB.Generated;
var m=new BsonMapper(); LiteDbGeneratedMappings.Register(m); using var db=new LiteDatabase(new MemoryStream(),m);
db.GetCollection("c").Insert(new BsonDocument{["_id"]=1,["Port"]=70000,["K"]=5L});
var c=db.GetGeneratedCollection<R>("c"); 
try{ c.FindById(1);}catch(Exception e){Console.WriteLine("Int64-stored enum: "+e.GetType().Name);} 
db.GetCollection("c").Update(new BsonDocument{["_id"]=1,["Port"]=70000,["K"]=1});
var r=c.FindById(1); c.Update(r); Console.WriteLine("after generated read+Update: "+db.GetCollection("c").FindById(1).ToString());
db.GetCollection<Dog>("d").Insert(new Dog{AnimalId=7,Name="Rex"}); var g=db.GetGeneratedCollection<Dog>("d"); var x=g.FindAll().First(); x.Name="Max"; bool ins=g.Upsert(x); Console.WriteLine("Upsert inserted: "+ins+" -> "+string.Join(" ",db.GetCollection("d").FindAll()));
public enum K{A,B} [BsonSourceGenerated] public sealed class R{public int Id{get;set;} public short Port{get;set;} public K K{get;set;}}
public class Animal{public int AnimalId{get;set;} public string Name{get;set;}="";}
[BsonSourceGenerated] public sealed class Dog:Animal{public string Breed{get;set;}="b";}
