using System; using System.IO; using System.Linq; using LiteDB;
public class Doc{public int Id{get;set;} public string Name{get;set;} public int N{get;set;} public decimal Price{get;set;}}
static class P{ static int Main(string[] a){ var f=a[1]; try{ switch(a[0]){
 case "make": using(var d=new LiteDatabase("filename="+f+(a.Length>2?";"+a[2]:""))){ Fill(d);} break;
 case "makewal": { var d=new LiteDatabase("filename="+f+(a.Length>2?";"+a[2]:"")); Fill(d); d.Checkpoint(); d.GetCollection<Doc>("docs").Insert(new Doc{Id=1000,Name="wal",N=-1}); Console.WriteLine("wal made"); System.Diagnostics.Process.GetCurrentProcess().Kill(); } break;
 case "read": using(var d=new LiteDatabase("filename="+f+(a.Length>2?";"+a[2]:""))) Console.WriteLine("5.0.21 count "+d.GetCollection("docs").Count().ToString()+" first "+d.GetCollection("docs").FindOne("N>=0")?.ToString()); break;
 case "hold": using(var d=new LiteDatabase("filename="+f+(a.Length>2?";"+a[2]:""))){ Console.WriteLine("held "+d.GetCollection("docs").Count()); System.Threading.Thread.Sleep(int.Parse(a[3])); } break;
 } return 0; }catch(Exception e){ Console.WriteLine("5.0.21 EX "+e.GetType().Name+": "+e.Message); return 1; } }
 static void Fill(LiteDatabase d){ var c=d.GetCollection<Doc>("docs"); c.EnsureIndex(x=>x.Name); c.EnsureIndex(x=>x.N); c.Insert(Enumerable.Range(1,300).Select(i=>new Doc{Id=i,Name="n"+(300-i).ToString("000"),N=300-i,Price=i+0.6m})); }
}
