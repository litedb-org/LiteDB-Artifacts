using System; using System.IO; using System.Linq; using System.Collections.Generic; using LiteDB; using LiteDB.Engine;
// gen <dir> ; dump <file> [pw] [ro]; 
static class P { 
 static string CS(string f,string pw,string col,string extra="") => $"filename={f};"+(string.IsNullOrEmpty(pw)?"":$"password={pw};")+(string.IsNullOrEmpty(col)?"":$"collation={col};")+extra;
 static void Main(string[] a) {
  if(a[0]=="gen") { Directory.CreateDirectory(a[1]);
   foreach(var pw in new[]{"","pw"}) foreach(var col in new[]{"","en-US/None","/None","de-DE/IgnoreCase","tr-TR/IgnoreCase","en-US/IgnoreCase,IgnoreNonSpace,IgnoreSymbols","/Ordinal","sv-SE/StringSort"}) {
    var name=(pw==""?"plain":"enc")+"_"+(col==""?"def":col.Replace("/","-").Replace(",","+")); var f=Path.Combine(a[1],name+".db"); 
    Common.IndexErr.Clear();
    try { var db=new LiteDatabase(CS(f,pw,col)); 
     Common.Build(db,()=>{db.Checkpoint(); db.CheckpointSize=0;});
     File.Copy(f,Path.Combine(a[1],name+".L.db")); File.Copy(f.Replace(".db","-log.db"),Path.Combine(a[1],name+".L-log.db"));
     File.WriteAllLines(Path.Combine(a[1],name+".dump"),Common.Dump(db)); if(pw==""&&col=="") File.WriteAllLines(Path.Combine(a[1],"indexerr.txt"),Common.IndexErr);
     db.CheckpointSize=1000; db.Dispose(); Console.WriteLine(name+" ok "+new FileInfo(f).Length+" log "+new FileInfo(Path.Combine(a[1],name+".L-log.db")).Length); } catch(Exception e) { Console.WriteLine(name+" FAIL "+e); }
   } }
  else if(a[0]=="small") { Directory.CreateDirectory(a[1]); foreach(var pw in new[]{"","pw"}) foreach(var log in new[]{false,true}) { var f=Path.Combine(a[1],(pw==""?"plain":"enc")+(log?"L":"C")+".db"); var t=f+".tmp"; if(File.Exists(t)) File.Delete(t); var db=new LiteDatabase(CS(t,pw,"")); Small.Build(db,log?()=>{db.Checkpoint();db.CheckpointSize=0;}:(Action)null); File.WriteAllText(f+".txt",Small.Check(db)); if(!log) db.Dispose(); var tl=Path.ChangeExtension(t,null)+"-log.tmp"; File.Copy(t,f,true); if(log) File.Copy(tl,f.Replace(".db","-log.db"),true); Console.WriteLine(f+" log="+(File.Exists(tl)?new FileInfo(tl).Length:-1)); } }
  // every state in dir: open with 5.0.21; ok => check, append a row, leave (exit w/o dispose) with log
  else if(a[0]=="states") { var pw=a.Length>2?a[2]:""; var w=a.Length>3; int ok=0,ref_=0; var msgs=new Dictionary<string,int>(); foreach(var f in Directory.GetFiles(a[1],"*.db").Where(x=>!x.EndsWith("-log.db")).OrderBy(x=>x)) { string r; try { var db=new LiteDatabase(CS(f,pw,"")); r="OK"; File.WriteAllText(f+".old",Small.Check(db)); if(w){ db.CheckpointSize=0; db.GetCollection("z").Insert(new BsonDocument{["_id"]=1}); File.Copy(f,f+"2",true); File.Copy(f.Replace(".db","-log.db"),f.Replace(".db","-log.db")+"2",true); } db.Dispose(); if(w){ File.Copy(f+"2",f,true); File.Copy(f.Replace(".db","-log.db")+"2",f.Replace(".db","-log.db"),true);} ok++; } catch(Exception e) { r=e.GetType().Name+" "+e.Message.Split('\n')[0]; ref_++; } msgs[r]=msgs.TryGetValue(r,out var c)?c+1:1; File.WriteAllText(f+".res",r); } foreach(var m in msgs) Console.WriteLine(m.Value+" x "+m.Key); }
  else if(a[0]=="dump") { using var db=new LiteDatabase(CS(a[1],a.Length>2?a[2]:"","",a.Length>3?a[3]:"")); foreach(var l in Common.Dump(db)) Console.WriteLine(l); }
  else if(a[0]=="big") { using var db=new LiteDatabase(CS(a[1],"","")); var c=db.GetCollection("a"); c.EnsureIndex("s","$.s"); c.EnsureIndex("low","LOWER($.s)"); c.EnsureIndex("tags","$.tags[*]"); int n=int.Parse(a[2]); for(int i=0;i<n;i+=20000) c.InsertBulk(Enumerable.Range(i,20000).Select(x=>new BsonDocument{["_id"]=x,["s"]="Name "+(x*7919%n),["n"]=x*0.37,["tags"]=new BsonArray("t"+x%50,"u"+x%1000)}),20000); }
  else if(a[0]=="touch") { try { using var db=new LiteDatabase(CS(a[1],a.Length>2?a[2]:"","",a.Length>3?a[3]:"")); Console.WriteLine("OPENED "+db.GetCollection("rows").Count()); if(a.Length>4) db.GetCollection("rows").Insert(new BsonDocument{["_id"]=777777}); } catch(Exception e) { Console.WriteLine("REFUSED "+e.GetType().Name+" "+e.Message); } }
 } }
