using System; using System.IO; using System.Linq; using System.Diagnostics; using System.Threading; using LiteDB;
static class P {
  static void Put(string cs,int n=1){ using var db=new LiteDatabase(cs); var c=db.GetCollection("c"); for(int i=0;i<n;i++) c.Insert(new BsonDocument{["x"]=i}); }
  static int Cnt(string cs){ using var db=new LiteDatabase(cs); return db.GetCollection("c").Count(); }
  static Process Child(string args){ var s=new ProcessStartInfo(Environment.ProcessPath,"exec "+typeof(P).Assembly.Location+" "+args){RedirectStandardInput=true,RedirectStandardOutput=true}; return Process.Start(s); }
  static int Main(string[] a){
    if(a[0]=="ro"){ using var db=new LiteDatabase($"filename={a[1]};connection=shared;readonly=true"); Console.WriteLine(db.GetCollection("c").Count()); Console.ReadLine(); return 0; }
    if(a[0]=="linger"){ Put($"filename={a[1]};connection=shared",3); Console.WriteLine("disposed"); Console.ReadLine(); return 0; }
    if(a[0]=="exit"){ Put($"filename={a[1]};connection=shared;shared linger=60000",3); Console.WriteLine("disposed"); return 0; }
    var D=Path.Combine(Path.GetTempPath(),"b-opus-"+Guid.NewGuid().ToString("n")); Directory.CreateDirectory(D);
    try {
      foreach(var seq in new[]{true,false}) foreach(var ro in new[]{true}) foreach(var threads in new[]{2,4}){
        var f=Path.Combine(D,$"c{seq}{ro}{threads}.db"); Put($"filename={f};connection=shared",1);
        Process c=null; if(ro){ c=Child("ro "+f); c.StandardOutput.ReadLine(); }
        int bad=0, left=0, late=0, rounds=100;
        for(int r=0;r<rounds;r++){
          var gate=new Barrier(threads); long total=0;
          var ts=Enumerable.Range(0,threads).Select(_=>new Thread(()=>{ var db=new LiteDatabase($"filename={f};connection=shared"); gate.SignalAndWait(); db.GetCollection("c").Insert(new BsonDocument()); gate.SignalAndWait(); if(seq) lock(gate) db.Dispose(); else db.Dispose(); })).ToArray();
          foreach(var t in ts) t.Start(); foreach(var t in ts) t.Join();
          var log=new FileInfo(f.Replace(".db","-log.db")); if(log.Exists&&log.Length>0) left++;
          var copy=f+".copy"; File.Copy(f,copy,true); int want=1+(r+1)*threads, have;
          try{ have=Cnt($"filename={copy};connection=direct"); }catch(Exception e){ have=-1; Console.WriteLine(e.GetType().Name+": "+e.Message); }
          foreach(var x in Directory.GetFiles(D,Path.GetFileName(copy)+"-*")) File.Delete(x);
          if(have!=want){ bad++; if(bad<3) Console.WriteLine($"   round {r}: copy of .db has {have} of {want}"); }
          if(have!=want && ro && bad==1){ Thread.Sleep(2500); File.Copy(f,copy,true); if(Cnt($"filename={copy};connection=direct")!=want) late++; }
        }
        Console.WriteLine($"dispose {(seq?"one after another":"at the same time")}: readonly peer={ro} threads={threads}: rounds={rounds} log left={left} incomplete .db={bad} still incomplete after linger={late}");
        if(c!=null){ c.StandardInput.WriteLine(); c.WaitForExit(); }
      }
      foreach(var mode in new[]{"shared","direct"}){
        var f=Path.Combine(D,"m"+mode+".db"); var g=f+"2.db"; var c=Child("linger "+f); c.StandardOutput.ReadLine(); File.Move(f,g); var s=Stopwatch.StartNew(); string res; do{
        try{ res=Cnt($"filename={g};connection={mode}").ToString(); }catch(Exception e){ res=e.GetType().Name+": "+e.Message; } Console.WriteLine($"peer lingers, move, open {mode} at {s.ElapsedMilliseconds} ms: {res}"); if(res=="3")break; Thread.Sleep(400);}while(s.ElapsedMilliseconds<4000);
        c.StandardInput.WriteLine(); c.WaitForExit(); }
      { var f=Path.Combine(D,"e.db"); var c=Child("exit "+f); c.StandardOutput.ReadLine(); var s=Stopwatch.StartNew(); c.WaitForExit(); Console.WriteLine($"exit while lingering {s.ElapsedMilliseconds} ms rc {c.ExitCode} files {string.Join(",",Directory.GetFiles(D,"e*").Select(Path.GetFileName))}"); }
    } finally { LiteDatabase.ReleaseAllIdle(); Directory.Delete(D,true); }
    return 0;
  }
}
