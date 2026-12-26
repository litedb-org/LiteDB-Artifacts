// Repeats the database calls of LiteDB Explorer 1.1.1 (LiteDbBridge.dll) with LiteDB 5.0.21.
// The extension itself is not run.
using System; using System.IO; using System.Linq; using System.Diagnostics; using LiteDB;
class P {
 static string Dir=Path.Combine(Path.GetTempPath(),"probe3053");
 static LiteDatabase Bridge(string p)=>new LiteDatabase("Filename="+p+";Mode=Shared"); // as GetDatabase does
 static void Try(string n, Action a){ try{a(); Console.WriteLine($"{n}: OK");}catch(Exception e){Console.WriteLine($"{n}: {e.GetType().Name}: {e.Message}");} }
 static int Child(string cs){ var i=new ProcessStartInfo(Environment.ProcessPath){UseShellExecute=false}; i.ArgumentList.Add("open"); i.ArgumentList.Add(cs); using var p=Process.Start(i); p.WaitForExit(); return p.ExitCode; }
 static int Main(string[] a){
  if(a.Length==2&&a[0]=="open"){ Try("  second process, "+Path.GetFileName(a[1]),()=>{using var d=new LiteDatabase(a[1]); d.GetCollection("c").Count();}); return 0; }
  if(Directory.Exists(Dir)) Directory.Delete(Dir,true); Directory.CreateDirectory(Dir);
  var c=new ConnectionString("Filename=x.db;Mode=Shared"); Console.WriteLine($"Mode=Shared parses to Connection={c.Connection}; Connection=shared parses to {new ConnectionString("Filename=x.db;Connection=shared").Connection}");
  var f=Path.Combine(Dir,"app.db");
  using(var d=new LiteDatabase("Filename="+f)) d.GetCollection("c").Insert(new BsonDocument{["_id"]=1,["x"]=1});
  Console.WriteLine("Explorer has the file open (Mode=Shared):");
  using(var d=Bridge(f)){ d.GetCollectionNames().ToArray(); Child("Filename="+f); Child("Filename="+f+";Connection=shared"); }
  Console.WriteLine("Control, first process uses Connection=shared:");
  using(var d=new LiteDatabase("Filename="+f+";Connection=shared")){ d.GetCollectionNames().ToArray(); Child("Filename="+f+";Connection=shared"); }
  Console.WriteLine("App has the file open with Connection=direct, Explorer opens:");
  using(var d=new LiteDatabase("Filename="+f)){ d.GetCollectionNames().ToArray(); Child("Filename="+f+";Mode=Shared"); }
  var pw=Path.Combine(Dir,"pw.db"); using(var d=new LiteDatabase("Filename="+pw+";Password=p")) d.GetCollection("c").Insert(new BsonDocument{["_id"]=1});
  Try("encrypted file",()=>{using var d=Bridge(pw); d.GetCollectionNames().ToArray();});
  if(a.Length>0){ var v4=Path.Combine(Dir,"v4.db"); File.Copy(a[0],v4); Try("v4 file",()=>{using var d=Bridge(v4); d.GetCollectionNames().ToArray();}); }
  if(a.Length>1){ var v6=Path.Combine(Dir,"v6.db"); File.Copy(a[1],v6); Try("v6 file",()=>{using var d=Bridge(v6); d.GetCollectionNames().ToArray();}); }
  // Cell edit: _id goes C# long -> JSON -> JavaScript number -> SQL text.
  var l=Path.Combine(Dir,"long.db"); using(var d=Bridge(l)){ var col=d.GetCollection("c"); long A=9007199254740993, B=9007199254740992;
   col.Insert(new BsonDocument{["_id"]=B,["name"]="other"}); col.Insert(new BsonDocument{["_id"]=A,["name"]="clicked"});
   var js=((double)A).ToString("F0"); // what JSON.parse and String() give for this value
   d.Execute($"UPDATE c SET name = 'edited' WHERE _id = {js}").ToList();
   foreach(var x in col.FindAll()) Console.WriteLine("  edit of _id "+A+": "+x.ToString());
   col.Insert(new BsonDocument{["_id"]=1,["price"]=1.5,["dec"]=1.5m,["big"]=5L}); 
   d.Execute("UPDATE c SET price = 2 WHERE _id = 1").ToList(); d.Execute("UPDATE c SET dec = 2.5 WHERE _id = 1").ToList(); d.Execute("UPDATE c SET big = 6 WHERE _id = 1").ToList();
   var r=col.FindById(1); Console.WriteLine($"  types after edits: price Double->{r["price"].Type}, dec Decimal->{r["dec"].Type}, big Int64->{r["big"].Type}"); }
  return 0; } }
