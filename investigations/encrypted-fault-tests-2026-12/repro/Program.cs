// Findings of the encrypted-file fault tests on PR 3232. Runs against the referenced LiteDB.dll (v6 or 5.0.21).
using LiteDB; using LiteDB.Engine; using System.Text;
var root = Directory.CreateTempSubdirectory("enc").FullName; var only = args.Length > 0 ? args[0] : null;
Console.WriteLine("LiteDB " + typeof(LiteDatabase).Assembly.GetName().Version);
string Msg(Exception e){ while(e is AggregateException a && a.InnerExceptions.Count==1) e=a.InnerExceptions[0]; return e.GetType().Name+(e is LiteException l?"("+l.ErrorCode+")":"")+": "+e.Message.Split('\n')[0]; }
string T(Action a){ try{a();return "ok";}catch(Exception e){return Msg(e);} }
string Dir(string n){ var d=root+"/"+n; Directory.CreateDirectory(d); return d; }
string Ls(string d)=>string.Join(" ",Directory.GetFiles(d).OrderBy(x=>x).Select(f=>Path.GetFileName(f)+"("+new FileInfo(f).Length+")"));
byte[] Read(string f){ var c=f+".copy"; var p=System.Diagnostics.Process.Start("cp",new[]{f,c}); p.WaitForExit(); var b=File.ReadAllBytes(c); File.Delete(c); return b; }
bool Plain(string f)=>Read(f).AsSpan().IndexOf("SECRETMARKER"u8)>=0;
LiteDatabase Open(string f,string pw)=>new LiteDatabase(new ConnectionString{Filename=f,Password=pw});
void Fill(LiteDatabase db,int n){ var c=db.GetCollection("c"); for(var i=1;i<=n;i++) c.Insert(new BsonDocument{["_id"]=i,["v"]="SECRETMARKER "+i}); }
void Case(string id,string title,Action a){ if(only!=null&&only!=id) return; Console.WriteLine($"\n[{id}] {title}"); var r=T(a); if(r!="ok") Console.WriteLine("  case ended: "+r); }
void P(string s)=>Console.WriteLine("  "+s);

Case("E1","data file cut short beside a log with committed data", ()=>{ foreach(var pw in new[]{"old",null}) foreach(var cut in new[]{64,5000,8192}){
  var d=Dir("e1"+pw+cut); var f=d+"/data.db"; var db=Open(f,pw); Fill(db,100); var data=Read(f); var log=Read(d+"/data-log.db"); db.Dispose(); foreach(var x in Directory.GetFiles(d)) File.Delete(x);
  if(cut>=data.Length) continue; File.WriteAllBytes(f,data[..cut]); File.WriteAllBytes(d+"/data-log.db",log); var before=Ls(d); int n=-1; var r=T(()=>{ using var x=Open(f,pw); n=x.GetCollection("c").Count(); });
  P($"{(pw==null?"plain":"encrypted")}, cut to {cut}: before {before} | open: {r}, documents {n} of 100 | after {Ls(d)}"); } });
Case("E2","Rebuild with a password on a database in a stream", ()=>{ var ms=new MemoryStream(); var db=new LiteDatabase(ms); Fill(db,3); P("Rebuild(Password=new): "+T(()=>P("returned "+db.Rebuild(new RebuildOptions{Password="new"})))); db.Checkpoint(); P("content readable in the stream afterwards: "+(ms.ToArray().AsSpan().IndexOf("SECRETMARKER"u8)>=0)); });
Case("E3","setting a password leaves a readable copy", ()=>{ var d=Dir("e3"); var f=d+"/data.db"; using(var db=Open(f,null)){ Fill(db,3); db.Rebuild(new RebuildOptions{Password="new"}); } foreach(var x in Directory.GetFiles(d)) P(Path.GetFileName(x)+" readable without password: "+Plain(x));
  var d2=Dir("e3b"); using(var db=Open(d2+"/data.db","old")){ Fill(db,3); db.Rebuild(new RebuildOptions{Password="new"}); } foreach(var x in Directory.GetFiles(d2,"*backup*")) P("after old->new, "+Path.GetFileName(x)+" opens with the old password: "+T(()=>{using var b=Open(x,"old"); b.GetCollection("c").Count();})); });
Case("E4","scratch file of a crashed sort, database now has another password", ()=>{ var d=Dir("e4"); var f=d+"/data.db"; byte[] tmp; void Big(LiteDatabase db)=>db.GetCollection("big").Insert(Enumerable.Range(1,3000).Select(i=>new BsonDocument{["_id"]=i,["v"]=new string((char)('a'+i%26),900)+i}));
  int Sort(LiteDatabase db)=>db.GetCollection("big").Query().OrderBy("v").ToEnumerable().Count();
  { var o=Dir("e4o"); using var db=Open(o+"/data.db","old"); Big(db); using var en=db.GetCollection("big").Query().OrderBy("v").ToEnumerable().GetEnumerator(); en.MoveNext(); tmp=Read(o+"/data-tmp.db"); }
  using(var db=Open(f,"new")) Big(db); File.WriteAllBytes(d+"/data-tmp.db",tmp); using(var db=Open(f,"new")){ P("sort: "+T(()=>Sort(db))); P("sort again: "+T(()=>Sort(db))); } using(var db=Open(f,"new")) P("sort after a clean close and reopen: "+T(()=>Sort(db))); });
Case("E5","leftover log of a killed rebuild, next rebuild sets another password", ()=>{ var d=Dir("e5"); var f=d+"/data.db"; byte[] log; { var o=Dir("e5o"); using var x=Open(o+"/x.db","first"); Fill(x,3); log=Read(o+"/x-log.db"); } using(var db=Open(f,"old")) Fill(db,3); File.WriteAllBytes(d+"/data-temp-log.db",log);
  for(var i=1;i<=2;i++) P($"rebuild {i} to 'second': "+T(()=>{using var db=Open(f,"old"); db.Rebuild(new RebuildOptions{Password="second"});})+" | "+Ls(d)); });
Case("E6","one damaged byte in the first page of the log", ()=>{ var d=Dir("e6"); var f=d+"/data.db"; var db=Open(f,"old"); Fill(db,3); db.Checkpoint(); db.GetCollection("c").Insert(new BsonDocument{["_id"]=99}); var data=Read(f); var log=Read(d+"/data-log.db"); db.Dispose(); File.WriteAllBytes(f,data); log[5]^=4; File.WriteAllBytes(d+"/data-log.db",log); P("open with the right password: "+T(()=>{using var x=Open(f,"old"); P("documents "+x.GetCollection("c").Count());})); });
Case("E7","initial size together with a password", ()=>{ var d=Dir("e7"); P("create: "+T(()=>{using var x=new LiteDatabase(new ConnectionString{Filename=d+"/data.db",Password="old",InitialSize=1<<20});})+" | left behind: "+Ls(d)); P("create again without a password: "+T(()=>{using var x=Open(d+"/data.db",null);})); });
Case("E8","interrupted creation where only the end of the first page reached the disk", ()=>{ var d=Dir("e8"); File.WriteAllBytes(d+"/data.db",new byte[8192]); P("encrypted, 8192 zero bytes: "+T(()=>{using var x=Open(d+"/data.db","old");})); File.WriteAllBytes(d+"/p.db",new byte[8192]); P("plain, 8192 zero bytes: "+T(()=>{using var x=Open(d+"/p.db",null);})); });
Case("ECB","equal content is visible as equal blocks", ()=>{ var d=Dir("e9"); using(var db=Open(d+"/data.db","old")) for(var i=0;i<20;i++) db.GetCollection("c").Insert(new BsonDocument{["_id"]=i,["v"]=new string('x',5000)}); var b=File.ReadAllBytes(d+"/data.db"); var g=Enumerable.Range(512,b.Length/16-512).Select(i=>Convert.ToHexString(b,i*16,16)).GroupBy(x=>x).OrderByDescending(x=>x.Count()).First(); P($"{b.Length/16-512} encrypted blocks, the most frequent one occurs {g.Count()} times"); });
Directory.Delete(root,true);
