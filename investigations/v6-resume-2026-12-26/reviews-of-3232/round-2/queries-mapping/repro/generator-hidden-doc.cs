using LiteDB;
public class B1{ public int Id{get;set;} public string Secret{get;set;} public string Other{get;set;} }
public sealed class Same : B1 { [BsonIgnore] public new string Secret{get;set;} }
public sealed class Diff : B1 { [BsonIgnore] public new int Secret{get;set;} }
public sealed class SameMapped : B1 { public new string Secret{get;set;} }
class P{ static void Main(){ foreach(var o in new object[]{new Same{Id=1,Other="o",Secret="s3cret"},new Diff{Id=1,Other="o",Secret=5},new SameMapped{Id=1,Other="o",Secret="d"}}){ ((B1)o).Secret="base"; Console.WriteLine(o.GetType().Name+" "+new BsonMapper().ToDocument(o.GetType(),o).ToString()+"   GetProperties: "+string.Join(",",o.GetType().GetProperties().Select(p=>p.DeclaringType.Name+"."+p.Name))); } }}
