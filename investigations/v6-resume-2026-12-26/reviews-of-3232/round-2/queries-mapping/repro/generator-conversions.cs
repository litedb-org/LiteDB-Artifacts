using LiteDB;
BsonMapper Mp(){var m=new BsonMapper();LiteDB.Generated.LiteDbGeneratedMappings.Register(m);return m;}
string R(Func<object> f){try{return Convert.ToString(f());}catch(LiteException e){return "L"+e.ErrorCode+" "+e.Message;}catch(Exception e){return e.GetType().Name+" "+e.Message.Split('\n')[0];}}
void Cmp<T>(string n,Func<T> mk) where T:class{foreach(var g in new[]{false,true}){using var db=new LiteDatabase(new MemoryStream(),Mp());Console.WriteLine($"{n} {(g?"gen ":"refl")} "+R(()=>{var c=g?db.GetGeneratedCollection<T>("c"):db.GetCollection<T>("c");var o=mk();var id=c.Insert(o);return id.Type+" "+System.Text.RegularExpressions.Regex.Replace(db.GetCollection("c").FindAll().First().ToString(),"[0-9a-f]{24}","OID");}));}}
Cmp("Employee",()=>new Employee{PersonId=0,Name="x"});
Cmp("Emp2 (own EmployeeId in base)",()=>new Emp2{PersonId=3,Emp2Id=0});
Cmp("IgnoredId",()=>new IgnoredId{Id=4,Name="x"});
Cmp("FieldId",()=>new FieldId{Key=0,Name="x"});
Cmp("Derived ignore",()=>new DerIgn{Id=1,Secret="s"});
Cmp("Id+BsonId",()=>new Both{Id=1,Real=9});
Cmp("dict case",()=>new Dc{Id=1,M=new(){["a"]=1,["A"]=2}});
foreach(var (n,d) in new (string,BsonDocument)[]{("byte 300",new(){["By"]=300}),("short 40000",new(){["Sh"]=40000}),("uint -1",new(){["U"]=-1}),("uint 3e9L",new(){["U"]=3000000000L}),("enum 1.5",new(){["E"]=1.5}),("enum name",new(){["E"]="B"}),("enum bad",new(){["E"]="Q"}),("int 1.5",new(){["I"]=1.5}),("int 2.0",new(){["I"]=2.0}),("int 5L",new(){["I"]=5L}),("int text",new(){["I"]="5"}),("long 5",new(){["L"]=5}),("dbl 5",new(){["D"]=5}),("dec 1.5",new(){["M"]=1.5}),("dbl dec",new(){["D"]=1.1m}),("int null",new(){["I"]=BsonValue.Null}),("bool 1",new(){["Bo"]=1}),("str 5",new(){["S"]=5}),("guid text",new(){["G"]="x"}),("byte 2.5",new(){["By"]=2.5}),("ulong -1",new(){["Ul"]=-1L}),("float 1e300",new(){["F"]=1e300}),("char 'ab'",new(){["C"]="ab"})})
foreach(var g in new[]{false,true}){using var db=new LiteDatabase(new MemoryStream(),Mp());d["_id"]=1;db.GetCollection("c").Insert(d);Console.WriteLine($"read {n} {(g?"gen ":"refl")} "+R(()=>{var c=g?db.GetGeneratedCollection<Sc>("c"):db.GetCollection<Sc>("c");var o=c.FindById(1);return $"By{o.By} Sh{o.Sh} U{o.U} E{o.E} I{o.I} L{o.L} D{o.D} M{o.M} B{o.Bo} S{o.S} F{o.F} C{(int)o.C} Ul{o.Ul}";}));}
public enum E{A,B}
[BsonSourceGenerated] public sealed partial class Sc{public int Id{get;set;}public byte By{get;set;}public short Sh{get;set;}public uint U{get;set;}public E E{get;set;}public int I{get;set;}public long L{get;set;}public double D{get;set;}public decimal M{get;set;}public bool Bo{get;set;}public string S{get;set;}public Guid G{get;set;}public ulong Ul{get;set;}public float F{get;set;}public char C{get;set;}}
public class Person{public int PersonId{get;set;}public string Name{get;set;}}
[BsonSourceGenerated] public sealed partial class Employee:Person{}
public class PBase{public int PersonId{get;set;}public int Emp2Id{get;set;}}
[BsonSourceGenerated] public sealed partial class Emp2:PBase{}
[BsonSourceGenerated] public sealed partial class IgnoredId{[BsonIgnore]public int Id{get;set;}public string Name{get;set;}}
[BsonSourceGenerated] public sealed partial class FieldId{[BsonField("_id")]public int Key{get;set;}public string Name{get;set;}}
public class MyIgn:BsonIgnoreAttribute{}
[BsonSourceGenerated] public sealed partial class DerIgn{public int Id{get;set;}[MyIgn]public string Secret{get;set;}}
[BsonSourceGenerated] public sealed partial class Both{public int Id{get;set;}[BsonId]public int Real{get;set;}}
[BsonSourceGenerated] public sealed partial class Dc{public int Id{get;set;}public Dictionary<string,object> M{get;set;}}
#if DIAG
public class HB{public int Id{get;set;}public string X{get;set;}}
[BsonSourceGenerated] public sealed partial class Hid1:HB{[BsonIgnore]public new string X{get;set;}}
[BsonSourceGenerated] public sealed partial class Hid2:HB{public new string X{get;set;}}
public class MyId:BsonIdAttribute{}
[BsonSourceGenerated] public sealed partial class Der2{[MyId]public int K{get;set;}}
[BsonSourceGenerated] public sealed partial class Two{[BsonId]public int K{get;set;}[BsonId]public int J{get;set;}}
#endif
