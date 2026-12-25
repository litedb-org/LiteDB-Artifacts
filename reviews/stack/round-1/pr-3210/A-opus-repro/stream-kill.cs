using System; using System.IO; using System.Linq; using System.Threading.Tasks; using LiteDB;
var path=args[1];
if(args[0]=="write") {
 var fs=new FileStream(path,System.IO.FileMode.Create,FileAccess.ReadWrite); var db=new LiteDatabase(fs); var col=db.GetCollection("b");
 col.Insert(Enumerable.Range(1,500).Select(i=>new BsonDocument{["_id"]=i,["x"]=new string('x',300)}));
 var reader=col.Query().ExecuteReader(); reader.Read(); // a result that is being read
 Task.Run(()=>{ var w=System.Diagnostics.Stopwatch.StartNew(); for(int i=0;w.ElapsedMilliseconds<6000;i++) col.Update(new BsonDocument{["_id"]=1+i%5,["x"]="u"+i}); }).Wait();
 Console.WriteLine("6 s of updates acknowledged; the process is killed now"); Console.Out.Flush(); System.Diagnostics.Process.GetCurrentProcess().Kill(); System.Threading.Thread.Sleep(5000);
} else {
 foreach (var how in new[]{"stream","path"}) try { using var db= how=="stream" ? new LiteDatabase(new FileStream(path,System.IO.FileMode.Open,FileAccess.ReadWrite)) : new LiteDatabase(path); Console.WriteLine($"open by {how}: {db.GetCollection("b").Count()} documents, _id 1 = {db.GetCollection("b").FindById(1)["x"].AsString.Substring(0,2)}"); } catch(Exception e){ Console.WriteLine($"open by {how}: FAILED {e.GetType().Name}: {e.Message}"); }
}
