using System; using System.Collections.Generic; using System.Globalization; using System.IO; using System.Linq; using System.Text; using LiteDB; using LiteDB.Engine;
public class Poco { public int Id {get;set;} public string Name {get;set;} public DateTime Date {get;set;} public decimal Price {get;set;} public List<string> Tags {get;set;} public Sub Sub {get;set;} public Guid G {get;set;} public DayOfWeek Day {get;set;} public int? N {get;set;} }
public class Sub { public string City {get;set;} public int Zip {get;set;} }
public static class Common {
  public static readonly string[] Strs = { "", "a","A","b","B","ä","Ä","ae","z","Z","ss","ß","SS","co-op","coop","Co\u00adop","a\0b","ab","a b","é","e\u0301","ı","i","I","İ","日本","😀","_x","-x","x","1","10","2","\u200b","\u200bq","q","ñ","n","o","ö","ø","Å","å","aa" };
  public static IEnumerable<BsonValue> Values() {
    yield return BsonValue.Null; foreach (var i in new[]{0,1,-1,2,10,int.MaxValue,int.MinValue}) yield return i;
    foreach (var i in new[]{3L,long.MaxValue,long.MinValue,9007199254740993L,5000000000L}) yield return i;
    foreach (var d in new[]{0.5,19.99,1e300,-1e300,double.Epsilon,double.PositiveInfinity,double.NegativeInfinity,double.NaN,9007199254740992.0,0.1,1e-7}) yield return d;
    foreach (var d in new[]{0.1m,20.01m,decimal.MaxValue,decimal.MinValue,1.10m,0.0000000000000000000000000001m}) yield return d;
    foreach (var s in Strs) yield return s;
    yield return new string('k',1000); yield return new string('é',500);
    yield return new BsonValue(new byte[0]); yield return new BsonValue(new byte[]{1,2,3}); yield return new BsonValue(new byte[]{1,2});yield return new BsonValue(new byte[]{255});
    yield return new Guid("11111111-2222-3333-4444-555555555555"); yield return new Guid("00000000-0000-0000-0000-000000000001");
    yield return new ObjectId("507f1f77bcf86cd799439011"); yield return new ObjectId("507f1f77bcf86cd799439010");
    yield return true; yield return false;
    yield return new DateTime(2020,2,29,1,2,3,DateTimeKind.Utc); yield return DateTime.MinValue; yield return DateTime.MaxValue; yield return new DateTime(1969,1,1,0,0,0,DateTimeKind.Utc);
    yield return new BsonArray(); yield return new BsonArray(1,2); yield return new BsonArray(1,"2"); yield return new BsonArray(2);
    yield return new BsonDocument{["a"]=1}; yield return new BsonDocument{["a"]=BsonValue.Null}; yield return new BsonDocument(); yield return new BsonDocument{["b"]=1,["a"]=2}; yield return new BsonDocument{["a"]=2,["b"]=1};
  }
  public static readonly string[] Exprs = { "$.v","LOWER($.s)","UPPER($.s)","$.tags[*]","$.items[*].name","COUNT($.tags)","LENGTH($.s)","$.n*2","$.n+$.m","{a:$.n,b:$.s}","[$.n,$.s]","$.[\"my field\"]","$.sub.city","YEAR($.d)","SUBSTRING($.s,0,1)","$.n > 5","IIF($.n>5,'hi','lo')","COALESCE($.missing,$.n)","$.missing","TRIM($.s)","ANY($.tags[*])","SUM($.items[*].q)","MAX($.items[*].q)","$.items[@.q>2].name","$.s","$.n","$.d","$.g","CONCAT($.tags[*],$.s)","DISTINCT($.tags[*])","$.s = 'a'","$.n BETWEEN 2 AND 5","$.s LIKE 'a%'","STRING($.n)","INT32($.n)","DOUBLE($.n)","DATE_DIFF('day',$.d,$.d2)","KEYS($)","MAP($.items[*]=>@.name)","FILTER($.items[*]=>@.q>2)","SPLIT($.csv,',')","$.items[0].name","$.items[-1].name","FIRST($.tags[*])","JOIN($.tags[*])","IS_NULL($.missing)","JSON($.js)","RANDOM_X", "$.n % 3", "$.n - 1", "$.n / 2", "FORMAT($.n,'00')","REPLACE($.s,'a','b')","LPAD($.s,5,'x')","SORT($.items[*]=>@.q)","ITEMS($.tags)","ARRAY($.tags[*])","$.s = $.s2","NOT_X","MONTH($.d)","DATEADD('day',1,$.d)","ROUND($.x,1)","ABS($.n)","TO_LOCAL_X" };
  public static List<string> IndexErr = new List<string>();
  public static BsonDocument Row(int i) { var r=new Random(i); return new BsonDocument{["_id"]=i,["n"]=i%17,["m"]=i%3,["s"]=Strs[i%Strs.Length],["s2"]="a",["d"]=new DateTime(2000,1,1,0,0,0,DateTimeKind.Utc).AddDays(i*37%5000),["d2"]=new DateTime(2010,1,1,0,0,0,DateTimeKind.Utc),["g"]=new Guid(i,0,0,new byte[8]),["my field"]=i%5,["sub"]=new BsonDocument{["city"]="C"+i%7},["tags"]=new BsonArray(Enumerable.Range(0,i%4).Select(x=>(BsonValue)Strs[(i+x)%Strs.Length])),["items"]=new BsonArray(Enumerable.Range(0,i%3+1).Select(x=>(BsonValue)new BsonDocument{["name"]="n"+(i*x%11),["q"]=x+i%4})),["csv"]="a,b,"+i%3,["js"]="{\"a\":"+i%3+"}",["x"]=i*0.5,["pad"]=new string('p',i%50==0?20000:i%300)}; }
  public static void Build(LiteDatabase db, Action beforeLog, int rows=300) {
    db.UserVersion=42; 
    var mixed=db.GetCollection("mixed"); int k=0; mixed.EnsureIndex("v","$.v"); 
    foreach (var v in Values()) { try { mixed.Insert(new BsonDocument{["_id"]=k++,["v"]=v}); } catch(Exception e) { IndexErr.Add("mixed "+v+": "+e.Message.Split((char)10)[0]); } }
    var ids=db.GetCollection("ids"); foreach (var v in Values()) { if (v.IsNull) continue; try { ids.Insert(new BsonDocument{["_id"]=v,["x"]=1}); } catch(Exception e) { IndexErr.Add("id "+e.Message.Split('\n')[0]); } }
    var uq=db.GetCollection("uq"); uq.EnsureIndex("v","$.v",true); k=0; foreach (var v in Values()) { try { uq.Insert(new BsonDocument{["_id"]=k++,["v"]=v}); } catch(Exception) { } }
    var rowsC=db.GetCollection("rows"); rowsC.Insert(Enumerable.Range(1,rows).Select(Row));
    int c=0; for (int e=0;e<Exprs.Length;e++) { var col=db.GetCollection("e"+e); try { col.Insert(Enumerable.Range(1,60).Select(Row)); col.EnsureIndex("ix",Exprs[e],false); c++; } catch(Exception ex) { IndexErr.Add(Exprs[e]+": "+ex.Message.Split('\n')[0]); db.DropCollection("e"+e); } }
    var pc=db.GetCollection<Poco>("poco"); pc.EnsureIndex(x=>x.Name); pc.EnsureIndex(x=>x.Name.ToLower()); pc.EnsureIndex(x=>x.Date.Year); pc.EnsureIndex(x=>x.Tags); pc.EnsureIndex(x=>x.Sub.City); pc.EnsureIndex(x=>x.Day); pc.EnsureIndex(x=>x.N); pc.EnsureIndex("t2",x=>x.Tags.Select(z=>z.ToUpper())); pc.EnsureIndex("G",x=>x.G,true); pc.EnsureIndex("price",x=>x.Price);
    pc.Insert(Enumerable.Range(1,rows).Select(i=>new Poco{Id=i,Name=Strs[i%Strs.Length],Date=new DateTime(2000+i%20,1+i%12,1,3,0,0,DateTimeKind.Utc),Price=i*1.1m,Tags=new List<string>{Strs[i%Strs.Length],"t"+i%5},Sub=new Sub{City="c"+i%4,Zip=i},G=new Guid(i,1,1,new byte[8]),Day=(DayOfWeek)(i%7),N=i%3==0?(int?)null:i}));
    var tmp=db.GetCollection("tmp"); tmp.Insert(Enumerable.Range(1,200).Select(Row)); db.RenameCollection("tmp","renamed"); db.GetCollection("gone").Insert(Enumerable.Range(1,200).Select(Row)); db.DropCollection("gone");
    var rn=db.GetCollection("renamed"); rn.EnsureIndex("a","$.n"); rn.EnsureIndex("b","$.s"); rn.DropIndex("a"); rn.EnsureIndex("c","$.tags[*]");
    for(int i=0;i<3;i++) db.FileStorage.Upload("f/"+i,"file"+i+".bin",new MemoryStream(Enumerable.Range(0,300000*i+10).Select(x=>(byte)(x*7+i)).ToArray()));
    beforeLog?.Invoke();
    // changes that stay in the log
    rowsC.EnsureIndex("late","$.s"); rowsC.Insert(Enumerable.Range(1001,rows).Select(Row)); rowsC.DeleteMany("_id < 50"); rowsC.UpdateMany("{n: n + 100}","_id > 1100");
    mixed.Update(new BsonDocument{["_id"]=3,["v"]="changed"}); db.GetCollection("logonly").Insert(new BsonDocument{["_id"]="only"});
    pc.DeleteMany("_id % 10 = 0"); db.UserVersion=43;
  }
  static string J(BsonValue v) => v.IsDocument?"{"+string.Join(",",v.AsDocument.Select(k=>k.Key+":"+J(k.Value)))+"}":v.IsArray?"["+string.Join(",",v.AsArray.Select(J))+"]":v.IsDouble?"D"+BitConverter.DoubleToInt64Bits(v.AsDouble).ToString("x"):v.IsDecimal?"M"+v.AsDecimal.ToString(System.Globalization.CultureInfo.InvariantCulture):v.IsBinary?"B"+Convert.ToBase64String(v.AsBinary):v.IsDateTime?"T"+v.AsDateTime.ToUniversalTime().Ticks:JsonSerializer.Serialize(v);
  static string H(IEnumerable<BsonValue> v) { var l=v.Select(J).ToList(); uint h=2166136261; foreach(var s in l) foreach(var ch in s) h=(h^ch)*16777619; return l.Count+":"+h.ToString("x")+(l.Count<4?" "+string.Join(" | ",l.Select(x=>x.Length>100?x.Substring(0,100):x)):""); }
  static string Hs(IEnumerable<BsonValue> v) { var l=v.Select(J).OrderBy(x=>x,StringComparer.Ordinal).ToList(); uint h=2166136261; foreach(var s in l) foreach(var ch in s) h=(h^ch)*16777619; return l.Count+":"+h.ToString("x")+(l.Count<4?" "+string.Join(" | ",l.Select(x=>x.Length>100?x.Substring(0,100):x)):""); }
  public static List<string> Dump(LiteDatabase db) {
    var o=new List<string>(); void T(string n, Func<string> f){ string r; try{r=f();}catch(Exception e){r="EX "+e.GetType().Name+" "+e.Message.Split('\n')[0];} o.Add(n+" => "+r); }
    var names=db.GetCollectionNames().OrderBy(x=>x,StringComparer.Ordinal).ToList(); o.Add("cols "+string.Join(",",names)); T("uv",()=>db.UserVersion.ToString()); T("coll",()=>db.Collation.ToString()); T("limit",()=>db.LimitSize.ToString()); T("timeout",()=>db.Timeout.ToString());
    foreach(var n in names) { var c=db.GetCollection(n); T(n+".all",()=>Hs(c.FindAll())); T(n+".count",()=>c.Count()+"/"+c.LongCount());
      T(n+".idx",()=>string.Join(";",db.Execute("select $ from $indexes").ToList().Select(d=>d.AsDocument).Where(d=>d["collection"].AsString==n).OrderBy(d=>d["name"].AsString,StringComparer.Ordinal).Select(d=>d["name"].AsString+"="+d["expression"].AsString+","+d["unique"]))); 
      T(n+".min",()=>J(c.Min())+J(c.Max())); }
    int i=0; foreach(var v in Values()) { var vv=v; if(!(v.IsDouble&&double.IsNaN(v.AsDouble))) { T("mixed.eq"+i,()=>Hs(db.GetCollection("mixed").Find(Query.EQ("v",vv)))); T("ids.byid"+i,()=>{var d=vv.IsNull?null:db.GetCollection("ids").FindById(vv); return d==null?"null":J(d);}); T("uq.eq"+i,()=>Hs(db.GetCollection("uq").Find(Query.EQ("v",vv)))); T("mixed.gt"+i,()=>Hs(db.GetCollection("mixed").Find(Query.GT("v",vv)))); T("mixed.lte"+i,()=>Hs(db.GetCollection("mixed").Find(Query.LTE("v",vv))));} i++; }
    foreach(var s in Strs) { var ss=s; T("rows.s="+Esc(s),()=>Hs(db.GetCollection("rows").Find(Query.EQ("s",ss)))); T("rows.sw="+Esc(s),()=>Hs(db.GetCollection("rows").Find(Query.StartsWith("s",ss)))); T("poco.n="+Esc(s),()=>db.GetCollection<Poco>("poco").Find(x=>x.Name==ss).Select(x=>x.Id).OrderBy(x=>x).Aggregate("",(a,b)=>a+","+b)); T("poco.tag="+Esc(s),()=>db.GetCollection<Poco>("poco").Find(x=>x.Tags.Contains(ss)).Select(x=>x.Id).OrderBy(x=>x).Aggregate("",(a,b)=>a+","+b));
       T("e1.lower="+Esc(s),()=>Hs(db.GetCollection("e1").Find(BsonExpression.Create("LOWER($.s) = LOWER(@0)",new BsonValue(ss))))); T("e3.tags="+Esc(s),()=>Hs(db.GetCollection("e3").Find(BsonExpression.Create("$.tags[*] ANY = @0",new BsonValue(ss))))); T("ren.tags="+Esc(s),()=>Hs(db.GetCollection("renamed").Find(BsonExpression.Create("$.tags[*] ANY = @0",new BsonValue(ss)))));}
    T("mixed.order",()=>H(db.GetCollection("mixed").Query().OrderBy("v").Select("{v}").ToEnumerable().Select(x=>x["v"])));
    T("rows.order",()=>H(db.GetCollection("rows").Query().OrderBy("s").Select("{s}").ToEnumerable().Select(x=>(BsonValue)x["s"])));
    T("rows.top",()=>H(db.GetCollection("rows").Query().OrderByDescending("_id").Limit(5).ToEnumerable()));
    T("rows.group",()=>Hs(db.Execute("select {n:@key,c:count(*)} from rows group by n").ToEnumerable()));
    for(int e=0;e<Exprs.Length;e++) { if(!names.Contains("e"+e)||Exprs[e].Contains("[*]")||Exprs[e].Contains("$.items[@")) continue; int ee=e; var probe=Row(7); T("e"+e+" ord "+Exprs[e],()=>Hs(db.GetCollection("e"+ee).Query().OrderBy(Exprs[ee]).ToEnumerable())); T("e"+e+" ex "+Exprs[e],()=>Hs(db.GetCollection("e"+ee).Find(BsonExpression.Create("("+Exprs[ee]+") = @0", BsonExpression.Create(Exprs[ee]).ExecuteScalar(probe))))); }
    T("files",()=>string.Join(";",db.FileStorage.FindAll().OrderBy(f=>f.Id).Select(f=>{var ms=new MemoryStream(); f.CopyTo(ms); return f.Id+f.Filename+ms.Length+Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(ms.ToArray()));})));
    T("year",()=>db.GetCollection<Poco>("poco").Find(x=>x.Date.Year==2005).Count().ToString()); T("clos",()=>{var suf="_s"; return db.GetCollection<Poco>("poco").Find(x=>x.Name+suf=="a_s").Count().ToString();});
    return o; }
  static string Esc(string s)=>string.Concat(s.Select(c=>c<127&&c>32?c.ToString():"\\u"+((int)c).ToString("x4")));
}
