using LiteDB; using System; using System.IO; using System.Linq; using System.Collections.Generic;
// full upgrade of each file; compares content, indexes, FindById, index queries, source backup, temp files, second open
static class U{ static string Cut(string s,int n=230)=>s.Length>n?s.Substring(0,n):s;
 static void Main(string[] a){ var th=new System.Threading.Thread(()=>Run(a),16<<20); th.Start(); th.Join(); }
 static void Run(string[] a){ int same=0,n=0; var tmp=Path.GetTempPath()+"/litedb-up-"+System.Diagnostics.Process.GetCurrentProcess().Id; Directory.CreateDirectory(tmp); bool shrt=a.Length>1&&a[1]=="q";
  foreach(var f in Directory.GetFiles(a[0],"*.db").Where(x=>File.Exists(x+".txt")).OrderBy(x=>x,StringComparer.Ordinal)){ n++; foreach(var x in Directory.GetFiles(tmp)) File.Delete(x);
   var t=tmp+"/u.db"; File.Copy(f,t); var name=Path.GetFileName(f); string pw=name.Contains("-enc-")?"pw":null; var exp=File.ReadAllLines(f+".txt").Select(x=>x.StartsWith("D _chunks")?System.Text.RegularExpressions.Regex.Replace(x,@"_id:""(.*?)\\(\d{5})""",m=>"_id:{f:\""+m.Groups[1].Value+"\",n:"+int.Parse(m.Groups[2].Value)+"}"):x).ToArray(); var l=new List<string>(); var rows=new List<string>(); var pr=new List<string>();
   try{ using(var db=new LiteDatabase(new ConnectionString{Filename=t,Password=pw,Upgrade=true})){ l.Add("V "+db.UserVersion); 
      foreach(var c in db.GetCollectionNames().ToList()){ if(c=="_rebuild_errors"){ rows.AddRange(db.GetCollection(c).FindAll().Select(x=>"["+x["collection"].ToString()+"|"+x["pageID"].ToString()+"] "+x["message"].AsString)); continue; }
        l.Add("C "+c); var col=db.GetCollection(c); var all=col.FindAll().ToList(); foreach(var d in all) l.Add("D "+c+" "+Canon.S(d));
        if(col.Count()!=all.Count) pr.Add($"count {c} {col.Count()} {all.Count}");
        foreach(var d in all){ var g=col.FindById(d["_id"]); if(g==null||Canon.S(g)!=Canon.S(d)){ pr.Add("FindById "+c+" "+Cut(Canon.S(d),80)); break; } } }
      foreach(var i in db.GetCollection("$indexes").FindAll()) if(i["name"]!="_id"&&i["collection"]!="_rebuild_errors") l.Add("I "+i["collection"].AsString+" "+i["name"].AsString+" "+i["unique"].AsBoolean+" "+i["expression"].AsString); }
     if(Directory.GetFiles(tmp).Any(x=>x.Contains("temp")||x.Contains("-log"))) pr.Add("temp left"); var bk=Directory.GetFiles(tmp).Where(x=>x.Contains("backup")).ToList(); if(bk.Count!=1||!File.ReadAllBytes(bk[0]).SequenceEqual(File.ReadAllBytes(f))) pr.Add("backup differs");
     using(var db=new LiteDatabase(new ConnectionString{Filename=t,Password=pw,Upgrade=true})){ int k=0; foreach(var c in db.GetCollectionNames().Where(x=>x!="_rebuild_errors").ToList()){ var col=db.GetCollection(c); k+=col.FindAll().Count(); }
       if(k!=l.Count(x=>x.StartsWith("D "))) pr.Add("second open"); }
   }catch(Exception x){ Console.WriteLine("THROW "+name+" "+x.GetType().Name+" "+Cut(x.Message)); if(!File.ReadAllBytes(t).SequenceEqual(File.ReadAllBytes(f))) pr.Add("source changed"); if(Directory.GetFiles(tmp).Length!=1) pr.Add("files left "+string.Join(",",Directory.GetFiles(tmp).Select(Path.GetFileName))); foreach(var p in pr) Console.WriteLine("  PROBLEM "+p); continue; }
   string Key(string x){ if(!x.StartsWith("I ")) return x; var p=x.Split(' '); return "I "+p[1]+" "+p[2].Replace(".","")+" "+p[3]; }
   var e1=exp.Select(Key).GroupBy(x=>x).ToDictionary(x=>x.Key,x=>x.Count()); var l1=l.Select(Key).GroupBy(x=>x).ToDictionary(x=>x.Key,x=>x.Count());
   var mi=e1.Where(x=>l1.GetValueOrDefault(x.Key)<x.Value).Select(x=>x.Key).ToList(); var ex=l1.Where(x=>e1.GetValueOrDefault(x.Key)<x.Value).Select(x=>x.Key).ToList();
   if(mi.Count+ex.Count+rows.Count+pr.Count==0){ same++; continue; }
   Console.WriteLine($"DIFF {name} missing {mi.Count} extra {ex.Count} rows {rows.Count}"); foreach(var x in mi.Take(3)) Console.WriteLine("   - "+Cut(x)); foreach(var x in ex.Take(3)) Console.WriteLine("   + "+Cut(x)); foreach(var x in rows.Take(3)) Console.WriteLine("   ROW "+Cut(x)); foreach(var x in pr) Console.WriteLine("   PROBLEM "+x); }
  Console.WriteLine($"{same} of {n} the same without a row"); Directory.Delete(tmp,true); }}
