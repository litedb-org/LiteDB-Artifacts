using LiteDB; using var db=new LiteDatabase(":memory:"); var c=db.GetCollection<R>("r"); for(int i=1;i<=5;i++) c.Insert(new R{Id=i,I=i,B=i>3,S="n"+i,At=new DateTime(2024,3,9+i)});
Flt o=null; TimeSpan? sp=null; double? d=2.7; 
void P(string n,Func<object> g){try{Console.WriteLine(n+": "+g());}catch(Exception e){Console.WriteLine(n+": "+e.GetType().Name+" "+e.Message[..Math.Min(170,e.Message.Length)].Replace("\n"," "));}}
P("o==null||x.I==o.I",()=>c.Count(x=>o==null||x.I==o.I)); P("o!=null&&x.S==o.S",()=>c.Count(x=>o!=null&&x.S==o.S)); P("o==null||x.I==o.N.Value",()=>c.Count(x=>o==null||x.I==o.N.Value)); 
P("sp==null||x.I>sp.Value.TotalHours",()=>c.Count(x=>sp==null||x.I>sp.Value.TotalHours));
P("I>2&&(d==null?B:I>(int)d)",()=>c.Count(x=>x.I>2&&(d==null?x.B:x.I>(int)d.Value))); d=null; P("same, d null",()=>c.Count(x=>x.I>2&&(d==null?x.B:x.I>(int)d.Value)));
P("cond alone",()=>c.Count(x=>d==null?x.B:x.I>1)); P("I>2&&(d==null?B:I>1)",()=>c.Count(x=>x.I>2&&(d==null?x.B:x.I>1)));
o=new Flt{I=3,S="n3"}; P("o set",()=>c.Count(x=>o==null||x.I==o.I));
var utc=new DateTime(2024,3,12,5,0,0,DateTimeKind.Utc); P("new[]{utc.Date}.Any(z=>z==x.At.Date)",()=>c.Count(x=>new[]{utc.Date}.Any(z=>z==x.At.Date))); P("Select First",()=>c.Count(x=>x.K.Select(y=>y.Date).First()==utc.Date));
public class Flt{public int I;public int? N;public string S{get;set;}} public class R{public int Id{get;set;} public int I{get;set;} public string S{get;set;} public bool B{get;set;} public DateTime At{get;set;} public List<DateTime> K{get;set;}=new();}
