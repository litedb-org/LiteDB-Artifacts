using LiteDB; using System.Diagnostics;
var cmd=args[0]; var f=args[1]; var extra=args.Length>2?args[2]:"";
void Kill(){ Console.Out.Flush(); Process.GetCurrentProcess().Kill(); Thread.Sleep(10000); }
var sw=Stopwatch.StartNew();
try{
 if(cmd=="mk"||cmd=="mkbig"){ int n=int.Parse(args[2]); var db=new LiteDatabase(f); 
  if(cmd=="mk"){ db.GetCollection("c").Insert(new BsonDocument{["_id"]=0,["v"]="seed"}); db.Checkpoint(); db.Execute("PRAGMA CHECKPOINT = 0"); }
  var c=db.GetCollection("c"); c.EnsureIndex("v"); c.EnsureIndex("w"); 
  for(int b=0;b<n/1000;b++) c.InsertBulk(Enumerable.Range(1+b*1000,1000).Select(i=>new BsonDocument{["_id"]=i,["v"]="value "+(i*7919%100003),["w"]=i%977,["t"]=new string('x',100)}));
  if(cmd=="mk") Kill(); db.Dispose(); Console.WriteLine("made "+new FileInfo(f).Length); return; }
 using(var db=new LiteDatabase("filename="+f+extra)){
  Console.WriteLine($"opened {sw.ElapsedMilliseconds} ms count {db.GetCollection("c").Count()} at {sw.ElapsedMilliseconds}");
  if(cmd=="commitkill"){ db.GetCollection("c").Insert(new BsonDocument{["_id"]=1000000+Random.Shared.Next(1000000),["v"]="late"}); Console.WriteLine("late committed, count "+db.GetCollection("c").Count()); Kill(); }
 }
}catch(Exception e){ Console.WriteLine($"{e.GetType().Name} after {sw.ElapsedMilliseconds} ms: {e.Message.Replace("\n"," ")}"); }
