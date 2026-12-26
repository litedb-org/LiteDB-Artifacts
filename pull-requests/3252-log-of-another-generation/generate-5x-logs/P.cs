using LiteDB;
// history of one database: every state is a copy (data, log)
var o=args[0]; Directory.CreateDirectory(o);
foreach (var pw in new[]{null,"x"}) { var e=pw==null?"p":"e"; var f=o+"/w.db"; var lf=o+"/w-log.db";
 void Clean(){ foreach(var x in Directory.GetFiles(o,"w*")) File.Delete(x);} 
 void Snap(string n){ File.Copy(f,$"{o}/{n}_{e}.db",true); if(File.Exists(lf)&&new FileInfo(lf).Length>0) File.Copy(lf,$"{o}/{n}_{e}.log",true); }
 LiteDatabase O()=>new(new ConnectionString{Filename=f,Password=pw});
 void NoCk(LiteDatabase db){ dynamic q=db; try{ q.CheckpointSize=0; }catch{ try { db.Execute("PRAGMA CHECKPOINT = 0"); } catch{} } }
 void Ins(LiteDatabase db,string c,int a,int n){ for(var i=a;i<a+n;i++) db.GetCollection(c).Insert(new BsonDocument{["_id"]=i,["x"]=new string('a',i%50*20),["v"]=0}); }
 void Upd(LiteDatabase db,string c,int a,int n,int v){ for(var i=a;i<a+n;i++) db.GetCollection(c).Update(new BsonDocument{["_id"]=i,["x"]=new string('a',i%50*20),["v"]=v}); }
 try { foreach (var db2 in new[]{"A","B"}) { Clean();
  using(var db=O()) { Ins(db,"c"+db2,0,120); Ins(db,"d",0,30); } Snap(db2+"0");
  using(var db=O()) { NoCk(db); Upd(db,"c"+db2,0,10,1); Snap(db2+"0upd"); Ins(db,"e",0,40); Snap(db2+"0ins"); db.Checkpoint(); Upd(db,"c"+db2,5,10,2); Snap(db2+"1upd"); } Snap(db2+"1");
  using(var db=O()) { NoCk(db); try { db.Rebuild(); } catch(Exception x){ Console.WriteLine($"{o} rebuild {e} {x.Message}"); } Snap(db2+"rb"); try { Upd(db,"c"+db2,0,10,3); Snap(db2+"rbupd"); db.BeginTrans(); Upd(db,"d",0,3,9); db.Commit(); Ins(db,"g",0,20); Snap(db2+"rbins"); } catch(Exception x){ Console.WriteLine($"{o} after rebuild {e} {x.Message}"); } } 
  Clean(); } } catch(Exception x){ Console.WriteLine($"{o} {e} {x}"); }
 try{Clean();}catch{} }
