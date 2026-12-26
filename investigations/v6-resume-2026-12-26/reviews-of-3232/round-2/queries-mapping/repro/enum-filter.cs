using LiteDB; using var db=new LiteDatabase(":memory:"); var c=db.GetCollection<O>("o");
c.Insert(new O{Status=St.Open}); c.Insert(new O{Status=St.Closed}); St? f=null; 
void T(string n,Func<object> a){try{Console.WriteLine(n+": "+a());}catch(Exception e){Console.WriteLine(n+": "+e.GetType().Name+" "+e.Message);}}
T("optional enum filter, null",()=>c.Count(x=>f==null||x.Status==f)); f=St.Open; T("optional enum filter, Open",()=>c.Count(x=>f==null||x.Status==f)); f=null; T("cached shape, null again",()=>c.Count(x=>f==null||x.Status==f)); T("HasValue form",()=>c.Count(x=>!f.HasValue||x.Status==f.Value));
public enum St{Open,Closed} public class O{public int Id{get;set;} public St Status{get;set;}}
