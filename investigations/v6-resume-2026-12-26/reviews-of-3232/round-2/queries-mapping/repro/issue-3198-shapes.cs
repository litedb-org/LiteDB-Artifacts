using LiteDB; 
using var db=new LiteDatabase(":memory:"); var c=db.GetCollection<R>("r"); for(int i=1;i<=5;i++) c.Insert(new R{Id=i,I=i,Name="n"+i,City="c"+i,Active=true});
var k=Environment.GetEnvironmentVariable("CASE"); string text="n3", none=null; DateTime? since=new DateTime(2020,1,1);
void P(Func<object> g){try{Console.Write(g()+" ");}catch(Exception e){Console.Write(e.GetType().Name+" ");}}
switch(k){
 case "1": P(()=>c.Count(x=>x.Active&&(x.I==1||(text!=null&&(x.Name==text||x.City==text))))); break;
 case "2": P(()=>c.Count(x=>x.Active&&(text==null||x.Name==text||x.City==text))); break;
 case "3": P(()=>c.Count(x=>x.Active&&((text!=null&&(x.Name==text||x.City==text))||x.I==1))); break;
 case "4": P(()=>c.Count(x=>x.I==1||(x.Active&&(text==null||x.Name==text)&&(since==null||x.At<since)))); break;
 case "5": P(()=>c.Count(x=>x.Active&&(x.I==1||(x.I==2&&(none==null||x.City==none))))); break;
 case "6": P(()=>c.Count("$.Active = true AND ($.I=1 OR (@0!=null AND ($.Name=@0 OR $.City=@0)))",text)); break;
 case "7": P(()=>c.Count("$.Active = true AND ($.I=1 OR (true AND ($.Name='n3' OR $.City='c3')))")); break;
 case "8": P(()=>c.Count(x=>x.Active&&((none==null||x.Name==none)&&(text==null||x.Name==text||x.City==text)))); break;
 case "9": P(()=>c.DeleteMany(x=>x.Active&&(x.I==1||(text!=null&&(x.Name==text||x.City==text))))); break;
 case "10": P(()=>c.Count(x=>x.I==1||(text!=null&&(x.Name==text||(since!=null&&x.City==text))))); break;
}
Console.WriteLine("survived"); public class R{public int Id{get;set;} public int I{get;set;} public string Name{get;set;} public string City{get;set;} public bool Active{get;set;} public DateTime At{get;set;}}
