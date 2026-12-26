// App (connection=shared) and LiteDB Explorer 1.1.1's connection string on one file, LiteDB 5.0.21.
// usage: SharedProbe "<extra connection string of the first process>"
using System; using System.IO; using System.Linq; using System.Diagnostics; using LiteDB;
class P { static int Main(string[] a){
 var f=Path.Combine(Path.GetTempPath(),"probe3053s","app.db");
 if(a[0]=="app"){ using var d=new LiteDatabase("Filename="+f+";Connection=shared"); var c=d.GetCollection("c"); for(int i=2;i<=2000;i++) c.Insert(new BsonDocument{["_id"]=i,["name"]=new string('n',200)}); Console.WriteLine("  app: count after its inserts = "+c.Count()); return 0; }
 var dir=Path.GetDirectoryName(f)!; if(Directory.Exists(dir)) Directory.Delete(dir,true); Directory.CreateDirectory(dir);
 using(var d=new LiteDatabase("Filename="+f)) d.GetCollection("c").Insert(new BsonDocument{["_id"]=1,["name"]="one"});
 Console.WriteLine("Explorer side uses: "+a[0]);
 using(var d=new LiteDatabase("Filename="+f+";"+a[0])){ d.Execute("SELECT * FROM c").ToList();
  var i=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false}; i.ArgumentList.Add("app"); using(var p=Process.Start(i)!) p.WaitForExit();
  try{ d.Execute("UPDATE c SET name = 'edited' WHERE _id = 1").ToList(); d.Checkpoint(); }catch(Exception e){Console.WriteLine("  explorer edit: "+e.GetType().Name+": "+e.Message);} }
 try{ using var d=new LiteDatabase("Filename="+f); var c=d.GetCollection("c"); Console.WriteLine($"  after both closed: Count()={c.Count()}, FindAll()={c.FindAll().Count()}, doc 1 = {c.FindById(1)?["name"]}"); }catch(Exception e){Console.WriteLine("  reopen: "+e.GetType().Name+": "+e.Message);} return 0; } }
