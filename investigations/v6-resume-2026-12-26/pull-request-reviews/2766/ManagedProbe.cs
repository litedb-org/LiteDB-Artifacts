using LiteDB; using LiteDB.Generated;
#pragma warning disable
var modes = args;
void Run(string n, Action a){ try{ a(); } catch(Exception e){ var x=e; while(x is System.Reflection.TargetInvocationException && x.InnerException!=null) x=x.InnerException; Console.WriteLine($"  {n}: THROWS {x.GetType().Name}: {x.Message.Split('\n')[0]}"); } }
string Try(Func<object?> f){ try{ var o=f(); return o switch{ null=>"null", byte[] b=>"bytes("+Convert.ToHexString(b)+")", string s=>"\""+s+"\"", IFormattable q=>q.ToString(null,System.Globalization.CultureInfo.InvariantCulture)+":"+o.GetType().Name, _=>o.ToString()! }; } catch(Exception e){ while(e.InnerException!=null)e=e.InnerException; return "THROWS "+e.GetType().Name; } }
LiteDatabase Db(BsonMapper m)=>new LiteDatabase(new MemoryStream(), m);
BsonMapper M(Action<BsonMapper>? c=null){ var m=new BsonMapper(); c?.Invoke(m); LiteDbGeneratedMappings.Register(m); return m; }

Console.WriteLine("1 long enum, EnumAsInteger");
foreach (var gen in new[]{false,true}) Run(gen?"generated":"ordinary",()=>{ using var db=Db(M(m=>m.EnumAsInteger=true)); var c= gen?db.GetGeneratedCollection<BigE>("c"):db.GetCollection<BigE>("c"); c.Insert(new BigE{Id=1,Flag=Big.High}); Console.WriteLine($"  {(gen?"generated":"ordinary")}: wrote High={(long)Big.High}, stored {db.GetCollection("c").FindById(1)}, read {Try(()=>(object)(long)c.FindById(1).Flag)}"); });

Console.WriteLine("2 inherited BaseId convention");
foreach (var gen in new[]{false,true}) Run(gen?"generated":"ordinary",()=>{ using var db=Db(M()); var c= gen?db.GetGeneratedCollection<Dog>("c"):db.GetCollection<Dog>("c"); c.Insert(new Dog{AnimalId=7,Name="Rex"}); Console.WriteLine($"  {(gen?"generated":"ordinary")}: stored {db.GetCollection("c").FindAll().First()}  FindById(7): {(c.FindById(7)==null?"null":"found")}"); });
Run("cross",()=>{ using var db=Db(M()); db.GetCollection<Dog>("c").Insert(new Dog{AnimalId=7,Name="Rex"}); var d=db.GetGeneratedCollection<Dog>("c").FindAll().First(); Console.WriteLine($"  written by ordinary, read by generated: AnimalId={d.AnimalId}"); Console.WriteLine("  generated Where(AnimalId==7) count: "+db.GetGeneratedCollection<Dog>("c").Count(x=>x.AnimalId==7)); });

Console.WriteLine("3 nullable int/Guid id null");
foreach (var gen in new[]{false,true}) Run(gen?"generated":"ordinary",()=>{ using var db=Db(M()); var c= gen?db.GetGeneratedCollection<NId>("c"):db.GetCollection<NId>("c"); var e=new NId{Name="a"}; c.Insert(e); Console.WriteLine($"  {(gen?"generated":"ordinary")}: id={e.Id}"); });

Console.WriteLine("4 case-only field names");
foreach (var gen in new[]{false,true}) Run(gen?"generated":"ordinary",()=>{ using var db=Db(M()); var c= gen?db.GetGeneratedCollection<Cased>("c"):db.GetCollection<Cased>("c"); c.Insert(new Cased{Id=1,Name="first",Other="second"}); var r=c.FindById(1); Console.WriteLine($"  {(gen?"generated":"ordinary")}: stored {db.GetCollection("c").FindById(1)} read Name={r.Name} Other={r.Other}"); });

Console.WriteLine("5 [BsonField(\"_id\")] auto id");
foreach (var gen in new[]{false,true}) Run(gen?"generated":"ordinary",()=>{ using var db=Db(M()); var c= gen?db.GetGeneratedCollection<FId>("c"):db.GetCollection<FId>("c"); c.Insert(new FId{Name="a"}); c.Insert(new FId{Name="b"}); Console.WriteLine($"  {(gen?"generated":"ordinary")}: {string.Join(" ",db.GetCollection("c").FindAll())}"); });

Console.WriteLine("6 override + BsonField on derived, query");
foreach (var gen in new[]{false,true}) Run(gen?"generated":"ordinary",()=>{ using var db=Db(M()); var c= gen?db.GetGeneratedCollection<Der>("c"):db.GetCollection<Der>("c"); c.Insert(new Der{Id=1,Name="a",Plain="p"}); Console.WriteLine($"  {(gen?"generated":"ordinary")}: stored {db.GetCollection("c").FindById(1)}  Where(Name==a)={c.Count(x=>x.Name=="a")}  Where(Plain==p)={c.Count(x=>x.Plain=="p")}"); });

Console.WriteLine("7 getter-only override");
foreach (var gen in new[]{false,true}) Run(gen?"generated":"ordinary",()=>{ using var db=Db(M()); var c= gen?db.GetGeneratedCollection<GetO>("c"):db.GetCollection<GetO>("c"); var e=new GetO{Id=1}; e.Name="a"; c.Insert(e); Console.WriteLine($"  {(gen?"generated":"ordinary")}: stored {db.GetCollection("c").FindById(1)} read Name={c.FindById(1).Name}"); });

Console.WriteLine("8 scalar projections");
Run("s",()=>{ foreach (var gen in new[]{false,true}) { using var db=Db(M()); var c= gen?db.GetGeneratedCollection<Sc>("c"):db.GetCollection<Sc>("c"); c.Insert(new Sc{Id=1,U=ulong.MaxValue,Ch='x',Dto=new DateTimeOffset(2026,1,2,3,4,5,TimeSpan.Zero),E=Small.B,S="s"});
 var g=gen?"generated":"ordinary";
 Console.WriteLine($"  {g}: Select ulong {Try(()=>c.Query().Select(x=>x.U).First())} | Max ulong {Try(()=>c.Max(x=>x.U))} | entity ulong {Try(()=>c.FindById(1).U)}");
 Console.WriteLine($"  {g}: GroupBy anonymous {Try(()=>c.Query().GroupBy(x=>new{x.S,x.E}).ToList().Count)} | Select anonymous {Try(()=>c.Query().Select(x=>new{x.S,x.E}).First())} | Select Tags {Try(()=>c.Query().Select(x=>x.Tags).First())}");
 Console.WriteLine($"  {g}: Where ulong {Try(()=>c.Count(x=>x.U==ulong.MaxValue))} Where enum {Try(()=>c.Count(x=>x.E==Small.B))} Where dto {Try(()=>c.Count(x=>x.Dto<DateTimeOffset.UtcNow.AddYears(5)))} Tags.Contains {Try(()=>c.Count(x=>x.Tags.Contains("q")))}");
 db.GetCollection("c").Upsert(new BsonDocument{["_id"]=1,["Dto"]=new BsonDocument{["DateTime"]=new DateTime(2026,1,1).Ticks,["Offset"]=0L}});
 Console.WriteLine($"  {g}: legacy DTO: entity {Try(()=>c.FindById(1).Dto)} | Select {Try(()=>c.Query().Select(x=>x.Dto).First())} | Max {Try(()=>c.Max(x=>x.Dto))}"); }});

Console.WriteLine("9 stored BSON x property type: ordinary vs generated (only differences)");
var vals=new (string,BsonValue)[]{("int 5",5),("int 70000",70000),("int -1",-1),("long 5",5L),("long 2^40",1L<<40),("double 2.5",2.5),("decimal 3",3m),("string \"5\"","5"),("string \"\"",""),("string B","B"),("bool true",true),("null",BsonValue.Null),("date",new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc)),("guid",Guid.Empty),("array [1]",new BsonArray{1}),("array [a]",new BsonArray{"a"}),("doc",new BsonDocument{["a"]=1})};
foreach (var p in typeof(All).GetProperties().Where(p=>p.Name!="Id")) foreach (var (n,v) in vals){ string R(bool gen){ using var db=Db(M()); db.GetCollection("c").Insert(new BsonDocument{["_id"]=1,[p.Name]=v}); return Try(()=>{ var o=p.GetValue((gen?db.GetGeneratedCollection<All>("c"):db.GetCollection<All>("c")).FindById(1)); return o is System.Collections.IEnumerable en && o is not string && o is not byte[] ? "["+string.Join(",",en.Cast<object>().Select(z=>z?.ToString()??"null"))+"]":o;}); }
 var a=R(false); var b=R(true); if(a!=b && !(a.StartsWith("THROWS")&&b.StartsWith("THROWS"))) Console.WriteLine($"  {p.Name,-8} <- {n,-12} ordinary {a,-34} generated {b}"); }

public enum Big:long{Low=1,High=0x1_0000_0001L}
public enum Small{A,B}
[BsonSourceGenerated] public sealed class BigE{public int Id{get;set;} public Big Flag{get;set;}}
public class Animal{public int AnimalId{get;set;} public string Name{get;set;}="";}
[BsonSourceGenerated] public sealed class Dog:Animal{public string Breed{get;set;}="b";}
[BsonSourceGenerated] public sealed class NId{public int? Id{get;set;} public string Name{get;set;}="";}
[BsonSourceGenerated] public sealed class Cased{public int Id{get;set;} public string Name{get;set;}=""; [BsonField("name")] public string Other{get;set;}="";}
[BsonSourceGenerated] public sealed class FId{[BsonField("_id")] public int Key{get;set;} public string Name{get;set;}="";}
public class BaseV{public int Id{get;set;} public virtual string Name{get;set;}=""; public string Plain{get;set;}="";}
[BsonSourceGenerated] public sealed class Der:BaseV{[BsonField("n")] public override string Name{get;set;}="";}
[BsonSourceGenerated] public sealed class GetO:BaseV{public override string Name{get=>base.Name;}}
[BsonSourceGenerated] public sealed class Sc{public int Id{get;set;} public ulong U{get;set;} public char Ch{get;set;} public DateTimeOffset Dto{get;set;} public Small E{get;set;} public string S{get;set;}=""; public List<string> Tags{get;set;}=new();}
[BsonSourceGenerated] public sealed class All{public int Id{get;set;} public byte Byte{get;set;} public sbyte SByte{get;set;} public short Short{get;set;} public ushort UShort{get;set;} public int Int{get;set;} public uint UInt{get;set;} public long Long{get;set;} public ulong ULong{get;set;} public float Float{get;set;} public double Double{get;set;} public decimal Dec{get;set;} public bool Bool{get;set;} public char Char{get;set;} public string Str{get;set;}="init"; public Small Enum{get;set;} public Big LEnum{get;set;} public DateTime Date{get;set;} public Guid Guid{get;set;} public byte[]? Bytes{get;set;} public ObjectId? Oid{get;set;} public int? NInt{get;set;} public List<string>? List{get;set;} public string[]? Arr{get;set;} public Dictionary<string,object?>? Dict{get;set;}}
