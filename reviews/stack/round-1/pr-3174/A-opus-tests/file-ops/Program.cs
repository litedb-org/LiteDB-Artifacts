using LiteDB;
var root=args[0]; int n=0;
void Case(string name, Action<string> f){ var dir=Path.Combine(root,(n++)+""); Directory.CreateDirectory(dir); try{ f(dir); Console.WriteLine($"OK    {name}"); } catch(Exception e){ Console.WriteLine($"FAIL  {name}: {e.GetType().Name}: {e.Message.Replace("\n"," ")}"); } LiteDatabase.ReleaseAllIdle(); }
void W(string f,string v,string x="",string conn="shared"){ using var d=new LiteDatabase($"Filename={f};Connection={conn};{x}"); d.GetCollection("t").Upsert(new BsonDocument{["_id"]=v}); }
string R(string f,string x="",string conn="shared"){ using var d=new LiteDatabase($"Filename={f};Connection={conn};{x}"); return string.Join(",",d.GetCollection("t").FindAll().Select(y=>y["_id"].AsString).OrderBy(z=>z)); }
void Eq(string a,string b){ if(a!=b) throw new Exception($"expected [{a}] got [{b}]"); }
foreach(var x in new[]{"","Durable Commits=false;","Password=p;","Password=p;Durable Commits=false;"}){
 foreach(var c in new[]{"shared","direct"}){
 Case($"delete all, recreate {x} {c}", d=>{ var f=d+"/a.db"; W(f,"1",x); foreach(var g in Directory.GetFiles(d)) File.Delete(g); W(f,"2",x,c); Eq("2",R(f,x)); });
 Case($"delete db only, recreate {x} {c}", d=>{ var f=d+"/a.db"; W(f,"1",x); File.Delete(f); W(f,"2",x,c); Eq("2",R(f,x)); });
 Case($"delete dir, recreate {x} {c}", d=>{ var f=d+"/a.db"; W(f,"1",x); Directory.Delete(d,true); Directory.CreateDirectory(d); W(f,"2",x,c); Eq("2",R(f,x)); });
 Case($"delete shm {x} {c}", d=>{ var f=d+"/a.db"; W(f,"1",x); File.Delete(f+"-shm"); W(f,"2",x,c); Eq("1,2",R(f,x)); });
 Case($"move all to b {x} {c}", d=>{ var f=d+"/a.db"; W(f,"1",x); foreach(var s in new[]{"","-log"}) if(File.Exists(d+"/a"+(s==""?"":s)+".db")) File.Move(d+"/a"+s+".db",d+"/b"+s+".db"); W(d+"/b.db","2",x,c); Eq("1,2",R(d+"/b.db",x)); W(f,"9",x,c); Eq("9",R(f,x)); });
 Case($"replace by rename {x} {c}", d=>{ var f=d+"/a.db"; W(f,"1",x); LiteDatabase.ReleaseIdle(f); File.Copy(f,d+"/bak"); W(f,"2",x); LiteDatabase.ReleaseIdle(f); W(f,"1",x); LiteDatabase.ReleaseIdle(f); R(f,x); File.Move(d+"/bak",f,true); Eq("1",R(f,x,c)); W(f,"3",x,c); Eq("1,3",R(f,x)); });
 Case($"copy over in place {x} {c}", d=>{ var f=d+"/a.db"; W(f,"1",x); LiteDatabase.ReleaseIdle(f); File.Copy(f,d+"/bak"); W(f,"2",x); LiteDatabase.ReleaseIdle(f); R(f,x); File.Copy(d+"/bak",f,true); Eq("1",R(f,x,c)); W(f,"3",x,c); Eq("1,3",R(f,x)); });
 Case($"copy both live, open copy {x} {c}", d=>{ var f=d+"/a.db"; W(f,"1",x); W(f,"2",x); File.Copy(f,d+"/c.db"); if(File.Exists(d+"/a-log.db")) File.Copy(d+"/a-log.db",d+"/c-log.db"); Eq("1,2",R(d+"/c.db",x,c)); W(f,"3",x); Eq("1,2,3",R(f,x)); });
 Case($"stray copies/readers {x} {c}", d=>{ var f=d+"/a.db"; W(f,"1",x); File.SetLastWriteTimeUtc(f,DateTime.UtcNow.AddDays(-1)); W(f,"2",x,c); Eq("1,2",R(f,x)); });
 }}
Case("rebuild pw then open",d=>{var f=d+"/a.db"; W(f,"1"); using(var b=new LiteDatabase($"Filename={f};Connection=shared")) b.Rebuild(new LiteDB.Engine.RebuildOptions{Password="q"}); Eq("1",R(f,"Password=q;")); try{ R(f); throw new InvalidDataException("opened without password"); }catch(LiteException){} Eq("1",R(f,"Password=q;")); W(f,"2","Password=q;"); Eq("1,2",R(f,"Password=q;"));});
Case("collation rebuild",d=>{var f=d+"/a.db"; W(f,"1"); using(var b=new LiteDatabase($"Filename={f};Connection=shared")) b.Rebuild(new LiteDB.Engine.RebuildOptions{Collation=new Collation("en-US/None")}); W(f,"2"); Eq("1,2",R(f)); Eq("1,2",R(f,"Collation=en-US/None;"));});
Case("timeout pragma/ user version adopt",d=>{var f=d+"/a.db"; using(var b=new LiteDatabase($"Filename={f};Connection=shared")){b.UserVersion=5;b.CheckpointSize=0;} using(var b=new LiteDatabase($"Filename={f};Connection=shared")){ Eq("5",b.UserVersion+""); b.CheckpointSize=1000; } W(f,"1"); Eq("1",R(f)); });
