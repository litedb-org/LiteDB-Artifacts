using LiteDB; using System; using System.Collections.Generic; using System.Linq; using System.IO;
static class P {
 static DateTime Z(DateTime d)=>DateTime.SpecifyKind(d,DateTimeKind.Utc);
 static string Try(Func<string> f){try{return f();}catch(Exception e){return "!"+e.GetType().Name+":"+e.Message.Split('\n')[0];}}
 const string N="72000000000";
 static void Main(string[] a){
  if(a[0]=="fuzz") Fuzz(int.Parse(a[1]),a[2]=="utc",int.Parse(a[3])); else Misc();
 }
 static void Misc(){
  var B=Z(new DateTime(2020,3,29,0,30,0));
  using(var db=new LiteDatabase(":memory:"){UtcDate=true}){var c=db.GetCollection("r");
   c.Insert(new BsonDocument{["_id"]=1,["t"]=B,["n"]=72000000000L});c.Insert(new BsonDocument{["_id"]=2,["t"]=B.AddHours(1),["n"]=0L});c.Insert(new BsonDocument{["_id"]=3,["t"]=B.AddHours(1),["n"]=36000000000L});
   string q="select @key k, COUNT(*) c from r group by $.t + $.n"; Console.WriteLine("group scan  "+string.Join(" ",db.Execute(q).ToList().Select(x=>x.ToString()))); c.EnsureIndex("x","$.t + $.n"); Console.WriteLine("group index "+string.Join(" ",db.Execute(q).ToList().Select(x=>x.ToString())));}
  foreach(var w in new[]{"","where $.t + 5 > DATETIME_UTC('2019-01-01')","where MAP($.tags[*] => @ + 'x') ANY = 'bx' AND $.t + 5 > DATETIME_UTC('2019-01-01')"})
  using(var db=new LiteDatabase(":memory:"){UtcDate=true}){var c=db.GetCollection("r");c.Insert(new BsonDocument{["_id"]=1,["t"]=B,["tags"]=new BsonArray{"b","a"}});c.EnsureIndex("x","MAP($.tags[*] => @ + 'x')");
   Console.WriteLine($"order by multikey [{w}] "+Try(()=>string.Join(" ",db.Execute($"select _id from r {w} order by MAP($.tags[*] => @ + 'x')").ToList().Select(x=>x.ToString()))));}
  using(var db=new LiteDatabase(":memory:"){UtcDate=true}){var c=db.GetCollection("r");c.Insert(new BsonDocument{["_id"]=1,["t"]=B,["a"]=1});c.EnsureIndex("x","$.t + 5");
   BsonArray n; try{n=new BsonArray(new List<BsonValue>{null,5});}catch(Exception e){Console.WriteLine("nullarr "+e.GetType().Name);n=new BsonArray();}
   foreach(var s in new[]{"$.t + 5 IN @0","$.a = 2 AND $.t + 6 IN @0","$.a = 1 OR $.t + 6 IN @0"}) Console.WriteLine("null item "+s+" "+Try(()=>c.Count(BsonExpression.Create(s,n)).ToString()));
   Console.WriteLine("nullparam "+Try(()=>c.Count(BsonExpression.Create("$.t + 5 = @0 OR $.t + 6 = @7",new BsonValue[]{null})).ToString()));
   Console.WriteLine("nested "+Try(()=>{var deep=new BsonArray();for(int i=0;i<100000;i++)deep=new BsonArray{deep};return c.Count(BsonExpression.Create("$.a = 2 AND $.t + 6 = @0",new BsonArray{deep})).ToString();}));
   var big=new BsonArray(Enumerable.Range(0,2000000).Select(i=>new BsonValue(i)));var e1=BsonExpression.Create("$.a = 2 AND $.t + 6 IN @0",big);
   for(int k=0;k<3;k++){var sw=System.Diagnostics.Stopwatch.StartNew();c.Count(e1);Console.WriteLine("big IN ms "+sw.ElapsedMilliseconds);}
   foreach(var s in new[]{"$.a = 2 AND $.t + 6 = FIRST(ITEMS(@0))","$.a = 1 OR $.t + 6 = LAST(ITEMS(@0))","$.t + 6 = @0 OR $.a = 1"}) Console.WriteLine("empty first "+s+" "+Try(()=>c.Count(BsonExpression.Create(s,new BsonArray())).ToString()));
   foreach(var s in new[]{"$.t + 5 > NOW()","$.t + 5 < NOW() AND $.a = 1","$.t + 5 != GUID()","$.t + 5 != @0 + NOW()"}) Console.WriteLine(s+" "+Try(()=>c.Count(BsonExpression.Create(s,5)).ToString()));
   Console.WriteLine("where false + throwing "+Try(()=>c.Query().Where("1 = 2").Where(BsonExpression.Create("$.t + 5 = @0 + 9000000000000000000",B)).Count().ToString()));
   Console.WriteLine("DeleteMany throwing "+Try(()=>c.DeleteMany(BsonExpression.Create("$.a = 2 AND $.t + 6 = @0 + 9000000000000000000",B)).ToString()));
  }
 }
 static void Fuzz(int seed0,bool utc,int secs){
  var sw=System.Diagnostics.Stopwatch.StartNew(); int runs=0,diff=0,used=0,sumused=0; long h=17; var seen=new Dictionary<string,int>(); int limit=utc?int.MaxValue:4000;
  for(int s=seed0; sw.Elapsed.TotalSeconds<secs && runs<limit; s++){ var r=new Random(s);
   string[] scal={"$.t + "+N,"$.t - -"+N,"$.t + $.n",N+" + $.t","$.sub.t + "+N,"$.t + "+N+" + 36000000000","IIF($.a > 3,$.t,$.u) + "+N,"COALESCE($.zz,$.t + "+N+")","IIF($.a > 3,$.t + "+N+",$.t)","$.t","$.a","$.a + 1","MAX(MAP($.d[*] => @ + "+N+"))","FIRST(FILTER(MAP($.d[*] => @ + "+N+") => @ > 5))","[$.t + "+N+"]","{x:$.t + "+N+"}","TO_UTC($.t + "+N+")","TO_LOCAL($.t + "+N+")","DATETIME($.t + "+N+")"};
   string[] mul={"MAP($.d[*] => @ + "+N+")","MAP($.d => @ + "+N+")","FILTER(MAP($.d[*] => @ + "+N+") => @ != 5)","ITEMS([$.t + "+N+", $.t])","UNION(MAP($.d[*] => @ + "+N+"),$.d[*])","$.d[*]"};
   var baseD=Z(new DateTime(2020,r.Next(2)==0?3:10,r.Next(2)==0?29:25,0,0,0)).AddHours(-3);
   var ps=new List<BsonValue>(); var kindFlip=r;
   BsonValue Val(){int k=r.Next(12); DateTime d=baseD.AddMinutes(30*r.Next(24)); if(k<9) return k==8?new BsonValue(d.ToLocalTime()):new BsonValue(d); if(k==9)return r.Next(8); if(k==10)return N.Length+72000000000L; return BsonValue.Null;}
   string P0(BsonValue v){ps.Add(v);return "@"+(ps.Count-1);}
   string Shape(string sx,string v)=>sx.StartsWith("[")?"["+v+"]":sx.StartsWith("{")?"{x:"+v+"}":v;
   string pickS=scal[r.Next(scal.Length)], pickM=mul[r.Next(mul.Length)];
   string Leaf(){ var ops=new[]{"=","!=",">",">=","<","<="}; 
    if(r.Next(4)==0){var m=r.Next(3)>0?pickM:mul[r.Next(mul.Length)]; var q=r.Next(3)>0?" ANY ":" ALL "; int k=r.Next(8); if(k==0)return m+q+"BETWEEN "+P0(Val())+" AND "+P0(Val()); if(k==1)return m+q+"IN "+P0(new BsonArray{Val(),Val()}); return m+q+ops[r.Next(6)]+" "+P0(Val());}
    var e=r.Next(3)>0?pickS:scal[r.Next(scal.Length)]; int j=r.Next(11);
    if(j==0)return e+" BETWEEN "+Shape(e,P0(Val()))+" AND "+Shape(e,P0(Val())); if(j==1)return e+" IN ["+Shape(e,P0(Val()))+","+Shape(e,P0(Val()))+"]"; if(j==2&&!e.StartsWith("[")&&!e.StartsWith("{"))return "ITEMS("+P0(new BsonArray{Val(),Val()})+") ANY = "+e;
    if(j==3)return "("+e+" "+ops[r.Next(6)]+" "+Shape(e,P0(Val()))+") = "+(r.Next(2)==0?"true":"false"); if(j==4)return Shape(e,P0(Val()))+" "+ops[r.Next(6)]+" "+e; if(j==5)return e+" = "+Shape(e,P0(Val())+" + 36000000000"); if(j==6) return e+" IN "+P0(new BsonArray{Val(),Val()});
    return e+" "+ops[r.Next(6)]+" "+Shape(e,P0(Val()));}
   string Cond(int d)=>d==0||r.Next(3)==0?Leaf():"("+Cond(d-1)+(r.Next(2)==0?" AND ":" OR ")+Cond(d-1)+")";
   var cond=Cond(r.Next(4)); var idx=new List<string>{pickS,pickM}; if(r.Next(2)==0)idx.Add(scal[r.Next(scal.Length)]); if(r.Next(3)==0)idx.Add(mul[r.Next(mul.Length)]);
   var docs=Enumerable.Range(0,14).Select(i=>new BsonDocument{["_id"]=i,["t"]=r.Next(8)==0?new BsonValue(r.Next(8)):baseD.AddMinutes(30*r.Next(20)),["u"]=baseD.AddHours(r.Next(8)),["a"]=r.Next(8),["n"]=r.Next(3)*36000000000L,["sub"]=new BsonDocument{["t"]=baseD.AddMinutes(30*r.Next(20))},["d"]=r.Next(6)==0?new BsonValue(baseD.AddHours(r.Next(8))):new BsonArray(Enumerable.Range(0,r.Next(4)).Select(_=>new BsonValue(baseD.AddMinutes(30*r.Next(20)))))}).ToList();
   string plan=null;
   string R(bool w){using var db=new LiteDatabase(":memory:"){UtcDate=utc};var c=db.GetCollection("r"); int k=0; if(w)foreach(var i in idx.Distinct())c.EnsureIndex("x"+k++,i); c.Insert(docs);
     return Try(()=>{var q=c.Query().Where(BsonExpression.Create(cond,ps.ToArray())); if(w){plan=Try(()=>q.GetPlan()["index"].ToString());} return string.Join(",",q.ToList().Select(x=>x["_id"].AsInt32).OrderBy(x=>x));});}
   var A=R(false); string Bb; try{Bb=R(true);}catch(Exception e){Bb="ix!"+e.GetType().Name;} runs++; foreach(var ch in A+plan+Bb)h=h*31+ch; if(plan!=null&&!plan.Contains("\"_id\""))used++; if(plan!=null&&plan.Contains(N))sumused++;
   if(Bb.StartsWith("ix!")){runs--;continue;}
   if(A!=Bb){diff++; if(diff<=6)Console.WriteLine($"DIFF seed={s}\n {cond}\n ps={string.Join(" ",ps)}\n idx={string.Join(" ; ",idx)}\n scan={A}\n index={Bb}\n plan={plan}");}
   if(A.StartsWith("!")){var key=A.Length>90?A.Substring(0,90):A; seen[key]=seen.GetValueOrDefault(key)+1;}
  }
  Console.WriteLine($"runs={runs} diffs={diff} otherIndex={used} sumIndexInPlan={sumused} hash={h}"); foreach(var x in seen.OrderByDescending(x=>x.Value).Take(5))Console.WriteLine($" {x.Value} {x.Key}");
 }
}
