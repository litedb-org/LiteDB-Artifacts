using LiteDB; using LiteDB.Engine; using LiteDB.Client.Coordinated;
const int C=255*1024; byte[] B(int n,byte v=1){var b=new byte[n];Array.Fill(b,v);return b;}
var root=args[0]; string T()=>root+"/"+Guid.NewGuid().ToString("N")+".db";
void Run(string n,Action a){try{a();Console.WriteLine(n+": ok");}catch(Exception e){Console.WriteLine(n+": EX "+e.GetType().Name+" "+e.Message.Split('\n')[0]);}}
string Rd(LiteFileInfo<string> i){var m=new MemoryStream();i.CopyTo(m);return m.Length+" of "+(m.Length>0?m.ToArray()[0]:"");}
void All(string mode,ILiteDatabase d){
 var s=d.FileStorage; Console.WriteLine("== "+mode);
 foreach(var n in new[]{"a.txt"," a.txt ","dir/","dir/ "}){
  Run($"Upload '{n}' then returned info CopyTo",()=>Console.Write(Rd(s.Upload("u"+n.Length,n,new MemoryStream(B(9))))+" "));
  Run($"  FindById CopyTo",()=>Console.Write(Rd(s.FindById("u"+n.Length))+" "));
  Run($"OpenWrite '{n}' Flush, FileInfo CopyTo, write more",()=>{using var w=s.OpenWrite("w"+n.Length,n);w.Write(B(C+3));w.Flush();Console.Write(Rd(w.FileInfo)+" ");w.Write(B(4));});
 }
 Run("replace: FileInfo CopyTo before flush, other name",()=>{s.Upload("r","old.txt",new MemoryStream(B(9,7)));using var w=s.OpenWrite("r","new.txt");w.Write(B(3,8));Console.Write(Rd(w.FileInfo)+" ");});
 Run("replace: FileInfo CopyTo before flush, same name",()=>{s.Upload("r","old.txt",new MemoryStream(B(9,7)));using var w=s.OpenWrite("r","old.txt");w.Write(B(3,8));Console.Write(Rd(w.FileInfo)+" ");});
 Run("info reuse",()=>{var i=s.FindById("r");using(var w=i.OpenWrite())w.Write(B(5,3));Console.Write(Rd(i));using(var w=i.OpenWrite()){w.Write(B(6,4));w.Flush();Console.Write(Rd(i)+" "+i.Filename);w.Write(B(C,4));}Console.Write(" "+Rd(i)+" "+Rd(s.FindById("r"))+" ");});
 Run("rolled back flush then info read",()=>{s.Upload("q","old.txt",new MemoryStream(B(9,7)));var i=s.FindById("q");d.BeginTrans();using(var w=i.OpenWrite())w.Write(B(5,3));d.Rollback();Console.Write(Rd(s.FindById("q"))+" ");});
 Run("small count damage: failed Upload in trans keeps chunks",()=>{foreach(var (nm,c,l) in new[]{("c1",1,3L*C),("c2",2,2L*C+1),("ok",3,3L*C),("c9",9,3L*C),("len0",3,0L),("short",2,5L)}){s.Delete("z");s.Upload("z","z",new MemoryStream(B(3*C,5)));var f=d.GetCollection("_files");var r=f.FindById("z");r["chunks"]=c;r["length"]=l;f.Update(r);
   s.OpenWrite("z","z"); var x=d.GetCollection("_chunks").FindAll().Count(k=>k["_id"]["f"]=="z"&&k["_id"]["n"]>=0);Console.Write($"{nm}:{x} ");}s.OpenWrite("z","z").Dispose();});
}
foreach(var m in new[]{ConnectionType.Direct,ConnectionType.Shared}){using var d=new LiteDatabase(new ConnectionString{Filename=T(),Connection=m});All(m.ToString(),d);}
{var f=T();using var h=new CoordinatedEngine(f);using var c=new CoordinatedEngine(f);using(var d0=new LiteDatabase(h,disposeOnClose:false))d0.GetCollection("x").Insert(new BsonDocument());using var d=new LiteDatabase(c,disposeOnClose:false);All("Coordinated client",d);}
{BsonValue X(string c,BsonValue v){if(c!="_files"||!v.IsDocument)return v;var n=new BsonDocument();foreach(var k in v.AsDocument)if(k.Key!="filename")n[k.Key]=k.Value;return n;}
 using var d=new LiteDatabase(new LiteEngine(new EngineSettings{Filename=T(),ReadTransform=X}));All("ReadTransform drops filename",d);}
