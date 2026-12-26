using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text.RegularExpressions;using LiteDB;using LiteDB.Engine;
class P{
 static string Ex(Exception e){var s="";for(;e!=null;e=e.InnerException)s+=e.GetType().Name+(e is LiteException l?"#"+l.ErrorCode:"")+": "+e.Message.Split('\n')[0]+" | ";return s;}
 public static List<string> Verify(string f,string exp,string extra){ // opens, compares
  var bad=new List<string>();
  using(var db=new LiteDatabase("filename="+f+";"+extra)){
   var l=Dump.All(db,false);var all=File.ReadAllLines(exp);
   var ed=all.Where(x=>x[0]=='D').ToHashSet();var gd=l.ToHashSet();
   var miss=ed.Where(x=>!gd.Contains(x)).ToList();var more=gd.Where(x=>!ed.Contains(x)).ToList();
   if(miss.Count+more.Count>0)bad.Add($"DOCS missing/changed {miss.Count} of {ed.Count}, unexpected {more.Count}; e.g. {miss.FirstOrDefault()} // {more.FirstOrDefault()}");
   if(l.Count!=ed.Count)bad.Add($"COUNT {l.Count} vs {ed.Count}");
   var ef=all.Where(x=>x[0]=='F').ToList();List<string> gf;
   try{gf=Dump.Files(db.FileStorage.FindAll().Select(x=>x.Id).ToList(),i=>db.FileStorage.OpenRead(i));if(!gf.SequenceEqual(ef))bad.Add("FILES differ "+gf.Count+" vs "+ef.Count);}catch(Exception e){bad.Add("FILES "+Ex(e));}
   var idx=db.GetCollection("$indexes").FindAll().ToList();
   foreach(var e in all.Where(x=>x[0]=='I').Select(x=>x.Split('\t'))){
     var nm=Regex.Replace(e[2],"[^a-zA-Z0-9]","");if(nm.Length>32)nm=nm.Substring(0,32);if(e[2]=="_id")nm="_id";
     var g=idx.FirstOrDefault(x=>x["collection"].AsString.Equals(e[1],StringComparison.OrdinalIgnoreCase)&&(x["name"].AsString.Equals(e[2],StringComparison.OrdinalIgnoreCase)||x["name"].AsString.Equals(nm,StringComparison.OrdinalIgnoreCase)));
     if(g==null){bad.Add("INDEX missing "+string.Join(" ",e));continue;}
     if(g["unique"].AsBoolean!=bool.Parse(e[4]))bad.Add("INDEX unique changed "+string.Join(" ",e));
     if(Regex.Replace(g["expression"].AsString,"\\s","")!=Regex.Replace(e[3],"\\s",""))Console.WriteLine($"    note: expression '{e[3]}' is now '{g["expression"].AsString}'");
     var col=db.GetCollection(e[1]);var x=BsonExpression.Create(g["expression"].AsString);
     foreach(var d in col.FindAll().Where((_,i)=>i%7==0).ToList())foreach(var k in x.Execute(d).ToList()){
       if(k.IsArray||k.IsDocument||k.IsMinValue||k.IsMaxValue)continue;
       var q=x.IsScalar?x.Source+" = @0":x.Source+" ANY = @0";bool ok;
       try{ok=col.Find(BsonExpression.Create(q,k)).Any(r=>r["_id"]==d["_id"]);}catch(Exception er){bad.Add("QUERY "+q+" "+Ex(er));goto next;}
       if(!ok){bad.Add($"INDEX {e[1]}.{e[2]} does not find _id {d["_id"]} by {k}");goto next;}
     } next:;
   }
   if(db.UserVersion!=(all.Where(x=>x[0]=='V').Select(x=>(int?)int.Parse(x.Substring(2))).FirstOrDefault()??db.UserVersion))bad.Add("USER_VERSION "+db.UserVersion);
  }
  return bad;}
 static string Hash(string f)=>File.Exists(f)?Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))):"-";
 static int Main(string[] a){
  if(a[0]=="open"){ // open <db> <extra> : upgrade only, exit code
    try{using(var db=new LiteDatabase("filename="+a[1]+";"+a[2])){var n=0;foreach(var c in db.GetCollectionNames())n+=db.GetCollection(c).Count();Console.WriteLine("OPENED "+n);}return 0;}catch(Exception e){Console.WriteLine("ERR "+Ex(e));return 3;}}
  if(a[0]=="verify"){ // verify db exp extra
    try{var b=Verify(a[1],a[2],a[3]);if(b.Count==0){Console.WriteLine("OK");return 0;}Console.WriteLine("BAD "+string.Join(" ;; ",b));return 4;}catch(Exception e){Console.WriteLine("ERR "+Ex(e));return 3;}}
  if(a[0]=="trace"){using(var db=new LiteDatabase("filename="+a[1]+";"+a[2])){}return 0;}
  if(a[0]=="big"){int n=int.Parse(a[2]);try{using(var db=new LiteDatabase("filename="+a[1]+";upgrade=true")){int ok=0,wrong=0;var b=new byte[900000];foreach(var d in db.GetCollection("big").FindAll()){new Random(d["_id"].AsInt32).NextBytes(b);if(b.AsSpan().SequenceEqual(d["b"].AsBinary))ok++;else wrong++;}Console.WriteLine($"big ok {ok} wrong {wrong} of {n}; small {db.GetCollection("small").FindAll().Count()} of 5100");}}catch(Exception e){Console.WriteLine("ERR "+Ex(e));}return 0;}
  if(a[0]=="batch"){ // lines: db \t exp[,exp2] \t extra
   foreach(var ln in File.ReadLines(a[1])){var q=ln.Split('\t');string r="";var dir=Path.GetDirectoryName(q[0]);var before=string.Join(",",Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x=>x));
    foreach(var e in q[1].Split(',')){try{var b=Verify(q[0],e,q[2]);r=b.Count==0?"OK "+Path.GetFileName(e):"BAD "+string.Join(" ;; ",b);if(b.Count==0)break;}catch(Exception x){r="ERR "+Ex(x);break;}}
    Console.WriteLine(Path.GetFileName(dir)+"\t"+before+"\t"+r);}
   return 0;}
  var tmp="/tmp/litedb-upgrade/run";
  foreach(var src in Directory.GetFiles(a[1],a[2]).Where(x=>File.Exists(x+".exp")).OrderBy(x=>x)){
   if(Directory.Exists(tmp))Directory.Delete(tmp,true);Directory.CreateDirectory(tmp);
   var f=tmp+"/x.db";File.Copy(src,f);if(File.Exists(src[..^3]+"-log.db"))File.Copy(src[..^3]+"-log.db",tmp+"/x-log.db");var h=Hash(f);
   var extra=a[3]+(src.Contains("pw")?(a[3]==""?"":";")+"password=abc":"");string r;
   try{var b=Verify(f,src+".exp",extra);r=b.Count==0?"ok":"BAD "+string.Join("\n      ",b);
     if(b.Count==0){using(var db=new LiteDatabase("filename="+f+";"+extra)){var c=db.GetCollectionNames().Where(x=>x[0]!='_').ToList();foreach(var n in c.Take(3))db.GetCollection(n).Insert(new BsonDocument{["_id"]="zz-new"});}
      using(var db=new LiteDatabase("filename="+f+";"+extra)){if(db.GetCollectionNames().Where(x=>x[0]!='_').Take(3).Any(n=>db.GetCollection(n).FindById("zz-new")==null))r="BAD write lost";}}
   }catch(Exception e){r="FAIL "+Ex(e)+(Hash(f)==h?" (source unchanged)":" (SOURCE CHANGED)")+" files: "+string.Join(",",Directory.GetFiles(tmp).Select(Path.GetFileName));}
   Console.WriteLine(Path.GetFileName(src).PadRight(24)+r);
  }
  return 0;}
}
