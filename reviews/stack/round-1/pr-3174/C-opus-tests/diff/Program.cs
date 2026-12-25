using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Threading; using System.Threading.Tasks; using System.Linq.Expressions;
using LiteDB; using LiteDB.Engine;
#pragma warning disable
public enum Level{Low,Mid,High}
public class P{public int Id{get;set;} public string Name{get;set;} public int? N{get;set;} public Level Level{get;set;} public decimal Price{get;set;} public double D{get;set;} public DateTime When{get;set;} public List<string> Tags{get;set;}=new(); public ulong U{get;set;} public object Any{get;set;} public Guid G{get;set;}}
public class InvoiceBase{public int InvoiceId{get;set;}} public class Invoice:InvoiceBase{public string T{get;set;}}
public class Cust{public int Id{get;set;} public string Name{get;set;} [BsonRef("orders")] public List<Ord> Orders{get;set;}=new();} public class Ord{public int Id{get;set;} public string S{get;set;}}
public class Bad{public int Id{get;set;} public int V{get;set;}}
public class DictE{public int Id{get;set;} public Dictionary<double,int> Map{get;set;}=new();}
static class X{
 static string root; static int n; public static string F(){return Path.Combine(root,"f"+(n++)+".db");}
 static string only;
 static void C(string name, Func<object> f){ if(only!=null&&!name.Contains(only))return; string r; var t=Task.Run(()=>{ try{ return Show(f()); }catch(Exception e){ return "EX "+D(e);} }); r=t.Wait(15000)?t.Result:"HANG>15s"; Console.WriteLine(name+" => "+r.Replace("\n"," ").Replace(root,"<R>")); }
 static string D(Exception e){ var s=e.GetType().Name+(e is LiteException l?"("+l.ErrorCode+")":"")+": "+e.Message; if(e.InnerException!=null)s+=" <- "+e.InnerException.GetType().Name; return s;}
 static string Show(object o){ if(o==null)return "null"; if(o is string s)return s; if(o is System.Collections.IEnumerable en && !(o is BsonValue))return "["+string.Join(",",en.Cast<object>().Select(Show))+"]"; if(o is P p)return p.Id+":"+p.Name; return o.ToString();}
 static object Try(Func<object> f){try{return Show(f());}catch(Exception e){return "EX "+D(e);}}
 static void Seed(ILiteDatabase db){var c=db.GetCollection<P>("p"); c.Insert(new[]{new P{Id=1,Name="bob",N=1,Level=Level.Low,Price=31.6m,D=1.5,U=5},new P{Id=2,Name="Bobby",N=null,Level=Level.Mid,Price=10m,D=2},new P{Id=3,Name="alice",N=9,Level=Level.High,Price=99.99m,D=3}});}
 static object Mem(Func<LiteDatabase,ILiteCollection<P>,object> f){using var db=new LiteDatabase(":memory:");Seed(db);return Show(f(db,db.GetCollection<P>("p")));}
 static object File_(string cs,Func<LiteDatabase,string,object> f){var file=F();using var db=new LiteDatabase("filename="+file+";"+cs);return Show(f(db,file));}
 static string TN(Type t){ if(t.IsGenericParameter)return t.Name; if(t.IsArray)return TN(t.GetElementType())+"[]"; if(t.IsByRef)return "ref "+TN(t.GetElementType()); if(t.IsGenericType)return t.Name.Split('`')[0]+"<"+string.Join(",",t.GetGenericArguments().Select(TN))+">"; return t.Name;}
 static void Api(){ var L=new List<string>(); foreach(var t in typeof(LiteDatabase).Assembly.GetExportedTypes()){ var tn=TN(t); L.Add("T "+tn+" : "+(t.BaseType==null?"":TN(t.BaseType))+(t.IsSealed?" sealed":"")+(t.IsAbstract?" abstract":""));
  var bf=System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.DeclaredOnly;
  foreach(var m in t.GetMethods(bf).Where(m=>m.IsPublic||m.IsFamily||m.IsFamilyOrAssembly)) L.Add("M "+tn+"."+m.Name+(m.IsGenericMethod?"<"+m.GetGenericArguments().Length+">":"")+"("+string.Join(",",m.GetParameters().Select(p=>TN(p.ParameterType)+" "+p.Name+(p.HasDefaultValue?"="+(p.DefaultValue??"null"):"")))+") : "+TN(m.ReturnType)+(m.IsAbstract?" abstract":m.IsVirtual&&!m.IsFinal?" virtual":""));
  foreach(var m in t.GetConstructors(bf).Where(m=>m.IsPublic||m.IsFamily||m.IsFamilyOrAssembly)) L.Add("C "+tn+"("+string.Join(",",m.GetParameters().Select(p=>TN(p.ParameterType)+" "+p.Name+(p.HasDefaultValue?"="+(p.DefaultValue??"null"):"")))+")");
  foreach(var f in t.GetFields(bf).Where(m=>m.IsPublic||m.IsFamily)) L.Add("F "+tn+"."+f.Name+" : "+TN(f.FieldType)+(f.IsLiteral?" = "+f.GetRawConstantValue():"")); }
  L.Sort(StringComparer.Ordinal); foreach(var l in L)Console.WriteLine(l);}
 static void Main(string[] a){ if(a[0]=="api"){Api();return;} root=a[0]; Directory.CreateDirectory(root); only=a.Length>1?a[1]:null;
 C("ver",()=>typeof(LiteDatabase).Assembly.GetName().ToString());
 // LINQ
 C("linq StartsWith Ordinal",()=>Mem((d,c)=>c.Find(x=>x.Name.StartsWith("bob",StringComparison.Ordinal)).ToList()));
 C("linq StartsWith OIC",()=>Mem((d,c)=>c.Find(x=>x.Name.StartsWith("bob",StringComparison.OrdinalIgnoreCase)).ToList()));
 C("linq StartsWith plain",()=>Mem((d,c)=>c.Find(x=>x.Name.StartsWith("bob")).ToList()));
 C("linq Contains Ordinal",()=>Mem((d,c)=>c.Find(x=>x.Name.Contains("BOB",StringComparison.Ordinal)).ToList()));
 C("linq Equals ordinal",()=>Mem((d,c)=>c.Find(x=>x.Name.Equals("BOB",StringComparison.Ordinal)).ToList()));
 C("linq string.Equals ordinal",()=>Mem((d,c)=>c.Find(x=>string.Equals(x.Name,"BOB",StringComparison.Ordinal)).ToList()));
 C("linq ToLower ==",()=>Mem((d,c)=>c.Find(x=>x.Name.ToLower()=="bob").ToList()));
 C("linq CurrentCulture",()=>Mem((d,c)=>c.Find(x=>x.Name.StartsWith("bob",StringComparison.CurrentCultureIgnoreCase)).ToList()));
 C("linq InvCulture",()=>Mem((d,c)=>c.Find(x=>x.Name.EndsWith("BY",StringComparison.InvariantCultureIgnoreCase)).ToList()));
 C("linq IndexOf",()=>Mem((d,c)=>c.Find(x=>x.Name.IndexOf("ob",StringComparison.Ordinal)>=0).ToList()));
 C("linq IndexOf plain",()=>Mem((d,c)=>c.Find(x=>x.Name.IndexOf("ob")>=0).ToList()));
 C("linq CompareTo",()=>Mem((d,c)=>c.Find(x=>x.Name.CompareTo("b")>0).ToList()));
 C("linq N<5",()=>Mem((d,c)=>c.Find(x=>x.N<5).ToList()));
 C("linq N<5||null",()=>Mem((d,c)=>c.Find(x=>x.N<5||x.N==null).ToList()));
 C("linq !(N>5)",()=>Mem((d,c)=>c.Find(x=>!(x.N>5)).ToList()));
 C("linq N!=1",()=>Mem((d,c)=>c.Find(x=>x.N!=1).ToList()));
 C("linq N.HasValue",()=>Mem((d,c)=>c.Find(x=>x.N.HasValue).ToList()));
 C("linq N.Value",()=>Mem((d,c)=>c.Find(x=>x.N.Value<5).ToList()));
 C("linq enum >=",()=>Mem((d,c)=>c.Find(x=>x.Level>=Level.Mid).ToList()));
 C("linq enum ==",()=>Mem((d,c)=>c.Find(x=>x.Level==Level.Mid||x.Level==Level.High).ToList()));
 C("linq levels.Contains",()=>{var levels=new[]{Level.Mid,Level.High};return Mem((d,c)=>c.Find(x=>levels.Contains(x.Level)).ToList());});
 C("linq levelsList.Contains",()=>{var levels=new List<Level>{Level.Mid,Level.High};return Mem((d,c)=>c.Find(x=>levels.Contains(x.Level)).ToList());});
 C("linq enum var ==",()=>{var l=Level.Mid;return Mem((d,c)=>c.Find(x=>x.Level==l).ToList());});
 C("linq enum !=",()=>Mem((d,c)=>c.Find(x=>x.Level!=Level.Mid).ToList()));
 C("linq enum Equals",()=>Mem((d,c)=>c.Find(x=>x.Level.Equals(Level.Mid)).ToList()));
 C("linq (int)enum",()=>Mem((d,c)=>c.Find(x=>(int)x.Level>=1).ToList()));
 C("linq (int)enum ==",()=>Mem((d,c)=>c.Find(x=>(int)x.Level==1).ToList()));
 C("dec Find str",()=>Mem((d,c)=>c.Find("Price = 31.6").ToList()));
 C("dec EQ dbl",()=>Mem((d,c)=>c.Find(Query.EQ("Price",31.6)).ToList()));
 C("dec EQ dec",()=>Mem((d,c)=>c.Find(Query.EQ("Price",31.6m)).ToList()));
 C("dec (decimal)d",()=>{double q=31.6;return Mem((d,c)=>c.Find(x=>x.Price==(decimal)q).ToList());});
 C("dec (double)P==d",()=>{double q=31.6;return Mem((d,c)=>c.Find(x=>(double)x.Price==q).ToList());});
 C("dec linq dec",()=>{decimal q=31.6m;return Mem((d,c)=>c.Find(x=>x.Price==q).ToList());});
 C("dec linq lit",()=>Mem((d,c)=>c.Find(x=>x.Price==31.6m).ToList()));
 C("dec DECIMAL()",()=>Mem((d,c)=>c.Find("Price = DECIMAL(31.6)").ToList()));
 C("dec >=",()=>Mem((d,c)=>c.Find("Price >= 31.6").ToList()));
 C("dec sql",()=>Mem((d,c)=>d.Execute("SELECT $ FROM p WHERE Price = 31.6").ToList().Count));
 C("dec sql DECIMAL",()=>Mem((d,c)=>d.Execute("SELECT $ FROM p WHERE Price = DECIMAL(31.6)").ToList().Count));
 C("dec whole",()=>Mem((d,c)=>c.Find("Price = 10").ToList()));
 C("dbl = int",()=>Mem((d,c)=>c.Find("D = 2").ToList()));
 C("dbl member dec",()=>Mem((d,c)=>c.Find(Query.EQ("D",1.5m)).ToList()));
 C("dbl >1",()=>Mem((d,c)=>c.Find(x=>x.D>1.5f).ToList()));
 C("dec sum",()=>Mem((d,c)=>c.Query().Select(x=>x.Price).ToList().Sum()));
 // index
 C("EnsureIndex unique over nonunique",()=>Mem((d,c)=>{var a1=c.EnsureIndex(x=>x.Name);var b=Try(()=>c.EnsureIndex(x=>x.Name,true));var dr=c.DropIndex("Name");var e=c.EnsureIndex(x=>x.Name,true);return a1+"|"+b+"|"+dr+"|"+e;}));
 C("EnsureIndex nonunique over unique",()=>Mem((d,c)=>{c.EnsureIndex(x=>x.Name,true);return Try(()=>c.EnsureIndex(x=>x.Name));}));
 C("EnsureIndex other expr same name",()=>Mem((d,c)=>{c.EnsureIndex("ix","$.Name");return Try(()=>c.EnsureIndex("ix","$.N"));}));
 C("EnsureIndex case expr",()=>Mem((d,c)=>{c.EnsureIndex(x=>x.Name);return Try(()=>c.EnsureIndex("Name","LOWER($.Name)"));}));
 C("EnsureIndex unique dup",()=>Mem((d,c)=>{c.Insert(new P{Id=9,Name="bob"});return Try(()=>c.EnsureIndex(x=>x.Name,true));}));
 C("EnsureIndex _id unique",()=>Mem((d,c)=>Try(()=>c.EnsureIndex(x=>x.Id,true))+"|"+Try(()=>c.EnsureIndex(x=>x.Id))));
 C("EnsureIndex Tags",()=>Mem((d,c)=>Try(()=>c.EnsureIndex(x=>x.Tags))+"|"+Try(()=>c.EnsureIndex("Tags2","$.Tags[*]"))));
 // mapper
 C("inherited id",()=>{using var db=new LiteDatabase(":memory:");db.GetCollection<Invoice>("i").Insert(new Invoice{InvoiceId=7,T="x"});return db.GetCollection("i").FindAll().First().ToString();});
 C("inherited id Field fix",()=>{var m=new BsonMapper();m.Entity<Invoice>().Field(x=>x.InvoiceId,"InvoiceId");using var db=new LiteDatabase(":memory:",m);db.GetCollection("i").Insert(new BsonDocument{["_id"]=ObjectId.NewObjectId(),["InvoiceId"]=7,["T"]="x"});var r=db.GetCollection<Invoice>("i").FindAll().First().InvoiceId;db.GetCollection<Invoice>("i").Insert(new Invoice{InvoiceId=7,T="x"});return r+"|"+string.Join(",",db.GetCollection("i").FindAll().Last().Keys)+"|"+db.GetCollection<Invoice>("i").Find(x=>x.InvoiceId==7).Count();});
 C("ulong",()=>{var d=new BsonDocument();d["n"]=5UL;return d["n"].Type;});
 C("ulong big",()=>{var d=new BsonDocument();d["n"]=ulong.MaxValue;return d["n"].Type+" "+d["n"];});
 C("ulong member",()=>{var m=new BsonMapper();return m.ToDocument(new P{Id=1,U=5})["U"].Type;});
 C("ToDocument list",()=>new BsonMapper().ToDocument(new List<int>{1}));
 C("ToDocument array",()=>new BsonMapper().ToDocument(new[]{1}));
 C("Serialize list",()=>new BsonMapper().Serialize(new List<int>{1}).ToString());
 C("ToDocument dict",()=>new BsonMapper().ToDocument(new Dictionary<string,int>{["a"]=1}).ToString());
 C("ToDocument null",()=>new BsonMapper().ToDocument<P>(null));
 C("map fail",()=>{using var db=new LiteDatabase(":memory:");db.GetCollection("b").Insert(new BsonDocument{["_id"]=1,["V"]="abc"});return db.GetCollection<Bad>("b").FindById(1).V;});
 C("map double->int",()=>{using var db=new LiteDatabase(":memory:");db.GetCollection("b").Insert(new BsonDocument{["_id"]=1,["V"]=3.7});return db.GetCollection<Bad>("b").FindById(1).V;});
 C("map null->int",()=>{using var db=new LiteDatabase(":memory:");db.GetCollection("b").Insert(new BsonDocument{["_id"]=1,["V"]=BsonValue.Null});return db.GetCollection<Bad>("b").FindById(1).V;});
 C("Min empty",()=>{using var db=new LiteDatabase(":memory:");var c=db.GetCollection<P>("p");return Try(()=>c.Min())+"|"+Try(()=>c.Max())+"|"+Try(()=>c.Min(x=>x.Id))+"|"+Try(()=>c.Max(x=>x.Name))+"|"+Try(()=>c.Max("Id"));});
 C("Min nonempty",()=>Mem((d,c)=>c.Min()+"|"+c.Max()+"|"+c.Min(x=>x.D)+"|"+c.Max(x=>x.Name)+"|"+c.Max(x=>x.N)));
 C("dict de",()=>{var o=System.Globalization.CultureInfo.CurrentCulture;System.Globalization.CultureInfo.CurrentCulture=new("de-DE");try{var m=new BsonMapper();var d=m.ToDocument(new DictE{Id=1,Map={[9.9]=1}});var s=d.ToString();var old=JsonSerializer.Deserialize("{\"_id\":1,\"Map\":{\"9,9\":1}}").AsDocument;return s+"|"+Try(()=>m.ToObject<DictE>(d).Map.Keys.First())+"|"+Try(()=>m.ToObject<DictE>(old).Map.Keys.First())+"|"+Try(()=>m.Deserialize<Dictionary<double,int>>(old["Map"]).Count);}finally{System.Globalization.CultureInfo.CurrentCulture=o;}});
 C("Global late",()=>{using var db=new LiteDatabase(":memory:");return ReferenceEquals(db.Mapper,BsonMapper.Global);});
 // query
 C("Select First",()=>Mem((d,c)=>c.Query().Where(x=>x.Id>1).OrderBy(x=>x.Name).Select(x=>x.Name).ToList()));
 C("Select anon",()=>Mem((d,c)=>c.Query().Select(x=>new{x.Id,x.Name}).ToList().Count));
 C("Query.All desc",()=>Mem((d,c)=>c.Find(Query.All("Name",Query.Descending)).ToList()));
 C("GroupBy",()=>Mem((d,c)=>c.Query().GroupBy("$.Level").Select("{l:@key,c:COUNT(*)}").ToList().Count));
 C("FindOne",()=>Mem((d,c)=>c.FindOne(x=>x.Name=="BOB")));
 C("SQL agg",()=>Mem((d,c)=>d.Execute("SELECT {c:COUNT(*),s:SUM(*.Price),m:MAX(*.N)} FROM p").ToList().Select(x=>x.ToString())));
 C("SQL insert/upd/del",()=>Mem((d,c)=>d.Execute("INSERT INTO z:INT VALUES {a:1},{a:2}").First()+"|"+d.Execute("UPDATE z SET a=a+1 WHERE _id>0").First()+"|"+d.Execute("DELETE z WHERE a=2").First()+"|"+d.Execute("SELECT $ FROM z").First()));
 C("Count pred",()=>Mem((d,c)=>c.Count(x=>x.Name=="bob")+"|"+c.Exists(x=>x.N==9)+"|"+c.LongCount()));
 C("Update miss",()=>Mem((d,c)=>c.Update(new P{Id=77})+"|"+c.Upsert(new P{Id=77})+"|"+c.Delete(77)+"|"+c.DeleteMany(x=>x.Id>1)));
 C("Insert dup",()=>Mem((d,c)=>c.Insert(new P{Id=1})));
 C("UpdateMany",()=>Mem((d,c)=>c.UpdateMany(x=>new P{Name=x.Name+"!"},x=>x.Id==1)+"|"+c.FindById(1).Name));
 C("Include",()=>{using var db=new LiteDatabase(":memory:");db.GetCollection<Ord>("orders").Insert(new Ord{Id=1,S="s"});db.GetCollection<Cust>("c").Insert(new Cust{Id=1,Orders={new Ord{Id=1},new Ord{Id=2}}});return db.GetCollection<Cust>("c").Include(x=>x.Orders).FindAll().First().Orders.Select(o=>o.Id+":"+o.S);});
 // tx
 C("BeginTrans nested",()=>Mem((d,c)=>d.BeginTrans()+"|"+d.BeginTrans()+"|"+d.Commit()+"|"+d.Commit()+"|"+d.Rollback()));
 foreach(var mode in new[]{"connection=direct","connection=shared"}){
 C(mode+" tx",()=>File_(mode,(d,f)=>{var r=d.BeginTrans()+"|"+d.BeginTrans();d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});return r+"|"+d.Commit()+"|"+d.Commit()+"|"+d.Rollback()+"|"+d.GetCollection("a").Count();}));
 C(mode+" commit other thread",()=>File_(mode,(d,f)=>{d.BeginTrans();d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});string r=null;var t=new Thread(()=>r=(string)Try(()=>d.Commit()));t.Start();t.Join();return r+"|"+Try(()=>d.Commit())+"|"+d.GetCollection("a").Count();}));
 C(mode+" rollback other thread",()=>File_(mode,(d,f)=>{d.BeginTrans();d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});string r=null;var t=new Thread(()=>r=(string)Try(()=>d.Rollback()));t.Start();t.Join();return r+"|"+Try(()=>d.Commit());}));
 C(mode+" BeginTrans other thr dies",()=>File_(mode,(d,f)=>{var t=new Thread(()=>{d.BeginTrans();d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});});t.Start();t.Join();return Try(()=>d.GetCollection("a").Insert(new BsonDocument{["_id"]=2}).ToString());}));
 C(mode+" 2nd db in BeginTrans",()=>{var f=F();var cs="filename="+f+";"+mode;using var d=new LiteDatabase(cs);d.GetCollection("a").Insert(new BsonDocument{["_id"]=0});return Try(()=>{using var e=new LiteDatabase(cs);d.BeginTrans();d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});var r=Try(()=>e.GetCollection("a").Count())+"|"+Try(()=>e.GetCollection("a").Insert(new BsonDocument{["_id"]=2}).ToString())+"|"+Try(()=>{using var g=new LiteDatabase(cs);return g.GetCollection("a").Count();});return r+"|"+Try(()=>d.Commit())+"|"+d.GetCollection("a").Count();});});
 C(mode+" after dispose",()=>{var f=F();var d=new LiteDatabase("filename="+f+";"+mode);var c=d.GetCollection("a");c.Insert(new BsonDocument{["_id"]=1});d.Dispose();return Try(()=>c.Count())+"|"+Try(()=>c.Insert(new BsonDocument()).ToString())+"|"+Try(()=>d.GetCollection("a").Count())+"|"+Try(()=>d.BeginTrans())+"|"+Try(()=>d.Commit())+"|"+Try(()=>d.Rollback())+"|"+Try(()=>{d.Checkpoint();return 1;})+"|"+Try(()=>{d.Dispose();return "disp2 ok";});});
 C(mode+" missing readonly",()=>{using var d=new LiteDatabase("filename="+F()+";readonly=true;"+mode);return d.GetCollection("a").Count();});
 C(mode+" missing dir",()=>{using var d=new LiteDatabase("filename="+Path.Combine(root,"nodir","x.db")+";"+mode);return d.GetCollection("a").Count();});
 C(mode+" write on readonly",()=>{var f=F();using(var d0=new LiteDatabase(f))d0.GetCollection("a").Insert(new BsonDocument{["_id"]=1});using var d=new LiteDatabase("filename="+f+";readonly=true;"+mode);return Try(()=>d.GetCollection("a").Insert(new BsonDocument{["_id"]=2}).ToString())+"|"+Try(()=>d.BeginTrans())+"|"+Try(()=>d.GetCollection("a").Insert(new BsonDocument{["_id"]=3}).ToString())+"|"+Try(()=>d.GetCollection("a").Count())+"|"+Try(()=>d.Commit())+"|"+Try(()=>d.GetCollection("a").EnsureIndex("x"))+"|"+Try(()=>{d.Checkpoint();return "cp";})+"|"+Try(()=>d.Rebuild());});
 C(mode+" files",()=>{var dir=Path.Combine(root,"d"+(n++));Directory.CreateDirectory(dir);var f=Path.Combine(dir,"x.db");using(var d=new LiteDatabase("filename="+f+";"+mode)){d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});}var r=Directory.GetFileSystemEntries(dir).Select(Path.GetFileName).OrderBy(x=>x).ToList();return r;});
 C(mode+" files while open",()=>{var dir=Path.Combine(root,"d"+(n++));Directory.CreateDirectory(dir);var f=Path.Combine(dir,"x.db");using(var d=new LiteDatabase("filename="+f+";"+mode)){d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});return Directory.GetFileSystemEntries(dir).Select(Path.GetFileName).OrderBy(x=>x).ToList();}});
 C(mode+" delete & recreate",()=>{var f=F();for(var i=0;i<3;i++){using(var d=new LiteDatabase("filename="+f+";"+mode)){if(d.GetCollection("a").Count()!=0)return "stale "+i;d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});}File.Delete(f);}return "ok";});
 C(mode+" restore over",()=>{var f=F();using(var d=new LiteDatabase("filename="+f+";"+mode))d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});File.Copy(f,f+".bak");using(var d=new LiteDatabase("filename="+f+";"+mode))d.GetCollection("a").Insert(new BsonDocument{["_id"]=2});File.Copy(f+".bak",f,true);using(var d=new LiteDatabase("filename="+f+";"+mode)){var k=d.GetCollection("a").Count();d.GetCollection("a").Insert(new BsonDocument{["_id"]=5});return k+"|"+d.GetCollection("a").Count();}});
 C(mode+" restore over move",()=>{var f=F();using(var d=new LiteDatabase("filename="+f+";"+mode))d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});File.Copy(f,f+".bak");using(var d=new LiteDatabase("filename="+f+";"+mode))d.GetCollection("a").Insert(new BsonDocument{["_id"]=2});File.Move(f+".bak",f,true);using(var d=new LiteDatabase("filename="+f+";"+mode)){var k=d.GetCollection("a").Count();d.GetCollection("a").Insert(new BsonDocument{["_id"]=5});return k+"|"+d.GetCollection("a").Count();}});
 C(mode+" move then open",()=>{var f=F();using(var d=new LiteDatabase("filename="+f+";"+mode))d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});File.Move(f,f+".2");using var e=new LiteDatabase("filename="+f+".2;"+mode);return e.GetCollection("a").Count();});
 C(mode+" twice same process",()=>{var cs="filename="+F()+";"+mode;using var d=new LiteDatabase(cs);d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});using var e=new LiteDatabase(cs);e.GetCollection("a").Insert(new BsonDocument{["_id"]=2});return d.GetCollection("a").Count();});
 C(mode+" rw + ro same process",()=>{var cs="filename="+F()+";"+mode;using var d=new LiteDatabase(cs);d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});using var e=new LiteDatabase(cs+";readonly=true");return e.GetCollection("a").Count();});
 C(mode+" initsize differs",()=>{var cs="filename="+F()+";"+mode;using var d=new LiteDatabase(cs+";initial size=1MB");d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});using var e=new LiteDatabase(cs);return e.GetCollection("a").Count();});
 C(mode+" upgrade differs",()=>{var cs="filename="+F()+";"+mode;using var d=new LiteDatabase(cs+";upgrade=true");d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});using var e=new LiteDatabase(cs);return e.GetCollection("a").Count();});
 C(mode+" collation differs",()=>{var cs="filename="+F()+";"+mode;using var d=new LiteDatabase(cs+";collation=en-US/None");d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});using var e=new LiteDatabase(cs+";collation=en-US/IgnoreCase");return e.GetCollection("a").Count()+"|"+e.Collation;});
 C(mode+" rebuild",()=>File_(mode,(d,f)=>{d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});return Try(()=>d.Rebuild())+"|"+d.GetCollection("a").Count();}));
 C(mode+" rebuild w peer",()=>{var cs="filename="+F()+";"+mode;using var d=new LiteDatabase(cs);d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});using var e=new LiteDatabase(cs);return Try(()=>d.Rebuild())+"|"+Try(()=>{d.Checkpoint();return "cp";})+"|"+e.GetCollection("a").Count();});
 C(mode+" rebuild pwd",()=>{var f=F();var cs="filename="+f+";"+mode;using(var d=new LiteDatabase(cs)){d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});d.Rebuild(new RebuildOptions{Password="p"});}using(var e=new LiteDatabase(cs+";password=p"))return e.GetCollection("a").Count()+"|"+Directory.GetFiles(root,Path.GetFileNameWithoutExtension(f)+"*").Select(Path.GetFileName).Count();});
 C(mode+" wrong pwd",()=>{var f=F();var cs="filename="+f+";"+mode;using(var d=new LiteDatabase(cs+";password=a"))d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});return Try(()=>{using var e=new LiteDatabase(cs+";password=b");return e.GetCollection("a").Count();})+"|"+Try(()=>{using var e=new LiteDatabase(cs);return e.GetCollection("a").Count();});});
 C(mode+" pwd on plain",()=>{var f=F();var cs="filename="+f+";"+mode;using(var d=new LiteDatabase(cs))d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});return Try(()=>{using var e=new LiteDatabase(cs+";password=b");return e.GetCollection("a").Count();});});
 C(mode+" v4 opts",()=>File_(mode+";cache size=5000;timeout=00:01:00;mode=Exclusive;log=255;flush=true;journal=true;limit size=1GB;async=true;utc=true",(d,f)=>d.GetCollection("a").Count()+"|"+d.Timeout));
 C(mode+" write in read loop",()=>File_(mode,(d,f)=>{var c=d.GetCollection("a");for(var i=1;i<=5;i++)c.Insert(new BsonDocument{["_id"]=i});foreach(var x in c.FindAll()){x["v"]=1;c.Update(x);}return c.Count("v=1");}));
 C(mode+" reader open other write",()=>File_(mode,(d,f)=>{var c=d.GetCollection("a");for(var i=1;i<=5;i++)c.Insert(new BsonDocument{["_id"]=i});using var r=c.Query().ExecuteReader();r.Read();string s=null;var t=new Thread(()=>s=(string)Try(()=>c.Insert(new BsonDocument{["_id"]=9}).ToString()));t.Start();t.Join();var k=1;while(r.Read())k++;return s+"|"+k;}));
 C(mode+" fs",()=>File_(mode,(d,f)=>{var ms=new MemoryStream(new byte[600000]);d.FileStorage.Upload("a/b","b.bin",ms);var o=new MemoryStream();d.FileStorage.Download("a/b",o);return o.Length+"|"+d.FileStorage.Exists("a/b")+"|"+d.FileStorage.Find("a/").Count()+"|"+d.FileStorage.Delete("a/b")+"|"+Try(()=>d.FileStorage.OpenRead("zz"));}));
 C(mode+" pragmas",()=>File_(mode,(d,f)=>{d.UserVersion=5;d.UtcDate=true;d.Timeout=TimeSpan.FromSeconds(3);d.CheckpointSize=10;d.LimitSize=10*1024*1024;return d.UserVersion+"|"+d.UtcDate+"|"+d.Timeout+"|"+d.CheckpointSize+"|"+d.LimitSize+"|"+Try(()=>d.Pragma("NOPE"))+"|"+Try(()=>{d.CheckpointSize=-1;return d.CheckpointSize;})+"|"+Try(()=>{d.LimitSize=1;return 1;});}));
 C(mode+" async tx",()=>{var f=F();return Task.Run(async()=>{using var d=new LiteDatabase("filename="+f+";"+mode);var res="";for(int i=0;i<1;i++){d.BeginTrans();d.GetCollection("a").Insert(new BsonDocument{["_id"]=1});var id=Environment.CurrentManagedThreadId;await Task.Delay(20).ConfigureAwait(false);}return "x";}).Result;});
 C(mode+" collections",()=>File_(mode,(d,f)=>{d.GetCollection("a").Insert(new BsonDocument());d.GetCollection("b");return Show(d.GetCollectionNames())+"|"+d.CollectionExists("a")+d.CollectionExists("A")+"|"+d.RenameCollection("a","c")+"|"+Try(()=>d.RenameCollection("zz","c"))+"|"+d.DropCollection("c")+d.DropCollection("c");}));
 C(mode+" relative path",()=>{Directory.SetCurrentDirectory(root);var nm="rel"+(n++)+".db";using(var d=new LiteDatabase("filename="+nm+";"+mode))d.GetCollection("a").Insert(new BsonDocument());return File.Exists(Path.Combine(root,nm));});
 C(mode+" symlink",()=>{var f=F();using(var d=new LiteDatabase("filename="+f+";"+mode))d.GetCollection("a").Insert(new BsonDocument());File.CreateSymbolicLink(f+".lnk",f);using(var d=new LiteDatabase("filename="+f+".lnk;"+mode))return d.GetCollection("a").Count();});
 C(mode+" hardlink/newline names",()=>{var f=Path.Combine(root,"ü mlaut "+(n++)+".db");using(var d=new LiteDatabase("filename="+f+";"+mode))d.GetCollection("a").Insert(new BsonDocument());using(var d=new LiteDatabase("filename="+f+";"+mode))return d.GetCollection("a").Count();});
 C(mode+" empty file",()=>{var f=F();File.WriteAllBytes(f,new byte[0]);using(var d=new LiteDatabase("filename="+f+";"+mode)){d.GetCollection("a").Insert(new BsonDocument());return d.GetCollection("a").Count();}});
 C(mode+" text file",()=>{var f=F();File.WriteAllText(f,"hello world");using(var d=new LiteDatabase("filename="+f+";"+mode)){d.GetCollection("a").Insert(new BsonDocument());return d.GetCollection("a").Count();}});
 C(mode+" text file 9k",()=>{var f=F();File.WriteAllText(f,new string('a',9000));using(var d=new LiteDatabase("filename="+f+";"+mode)){d.GetCollection("a").Insert(new BsonDocument());return d.GetCollection("a").Count();}});
 C(mode+" dispose w open reader",()=>{var f=F();var d=new LiteDatabase("filename="+f+";"+mode);var c=d.GetCollection("a");for(var i=1;i<=500;i++)c.Insert(new BsonDocument{["_id"]=i});var e=c.FindAll().GetEnumerator();e.MoveNext();d.Dispose();return Try(()=>{int k=1;while(e.MoveNext())k++;e.Dispose();return k;});});
 }
 C("direct while shared same proc",()=>{var f=F();using var d=new LiteDatabase("filename="+f+";connection=shared");d.GetCollection("a").Insert(new BsonDocument());using var e=new LiteDatabase(f);return e.GetCollection("a").Count();});
 C("direct after shared",()=>{var f=F();using(var d=new LiteDatabase("filename="+f+";connection=shared"))d.GetCollection("a").Insert(new BsonDocument());using var e=new LiteDatabase(f);return e.GetCollection("a").Count();});
 C("FileStream open after shared",()=>{var f=F();using(var d=new LiteDatabase("filename="+f+";connection=shared"))d.GetCollection("a").Insert(new BsonDocument());using var e=new FileStream(f,FileMode.Open,FileAccess.ReadWrite,FileShare.None);return e.Length>0;});
 C("stream db",()=>{var ms=new MemoryStream();using(var d=new LiteDatabase(ms))d.GetCollection("a").Insert(new BsonDocument());var b=ms.ToArray();var m2=new MemoryStream();m2.Write(b);using(var d=new LiteDatabase(m2))return d.GetCollection("a").Count();});
 C("stream db readonly",()=>{var ms=new MemoryStream();using(var d=new LiteDatabase(ms))d.GetCollection("a").Insert(new BsonDocument());using(var d=new LiteDatabase(new MemoryStream(ms.ToArray(),false)))return d.GetCollection("a").Count()+"|"+Try(()=>d.GetCollection("a").Insert(new BsonDocument()).ToString());});
 C("FileStream db",()=>{var f=F();using(var fs=new FileStream(f,FileMode.CreateNew))using(var d=new LiteDatabase(fs))d.GetCollection("a").Insert(new BsonDocument());using(var d=new LiteDatabase(f))return d.GetCollection("a").Count();});
 C("repo",()=>{using var r=new LiteRepository("filename="+F());r.Insert(new P{Id=1,Name="x"});r.Insert<P>(new[]{new P{Id=2}});r.Upsert(new P{Id=2,Name="y"});return r.Query<P>().Count()+"|"+r.SingleById<P>(2).Name+"|"+Try(()=>r.SingleById<P>(9))+"|"+Try(()=>r.First<P>(x=>x.Id==9))+"|"+r.Fetch<P>(x=>x.Id>0).Count+"|"+r.Delete<P>(1);});
 C("json",()=>JsonSerializer.Serialize(new BsonDocument{["a"]=1.0,["b"]=2L,["c"]=3.5m,["d"]=new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc),["e"]=Guid.Empty,["f"]=new byte[]{1},["g"]=double.NaN,["h"]=BsonValue.MinValue}));
 C("bson eq",()=>(new BsonValue(1)==new BsonValue(1L))+"|"+new BsonValue(1).CompareTo(new BsonValue(1.5))+"|"+new BsonValue("a").Equals(new BsonValue("A"))+"|"+(new BsonValue(31.6)==new BsonValue(31.6m)));
 C("collname bad",()=>Mem((d,c)=>Try(()=>d.GetCollection("a b").Insert(new BsonDocument()).ToString())+"|"+Try(()=>d.GetCollection("").Name)));
 foreach(var cs in new[]{"filename=a.db;readonly=1","filename=a.db;connection=foo","filename=a.db;initial size=abc","filename=a.db;foo=bar","filename=a.db;upgrade=yes","filename=a.db;","filename=a.db;password=","filename=a.db;password=a;b","filename='a;b.db'","filename=\"a;b.db\"","tenant=acme","Data Source=a.db","my;file.db","C:\\x\\y.db","filename=C:\\x\\y.db","filename = a.db ; password = x ","password=\"a\\\"b\";filename=a","filename=a.db;collation=en-US/IgnoreCase","filename=a.db;collation=xx","filename=a.db;filename=b.db","filename=a.db;readonly","=;"}) C("CS «"+cs+"»",()=>{var c=new ConnectionString(cs);return c.Filename+"|"+(c.Password??"null")+"|"+c.ReadOnly+"|"+c.Connection+"|"+c.InitialSize+"|"+c.Upgrade+"|"+c.Collation+"|"+c["foo"];});
 }
}
