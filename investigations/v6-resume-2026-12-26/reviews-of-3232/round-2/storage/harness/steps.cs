using LiteDB; // script: commands on argv, ';'-less; each arg one step
LiteDatabase db=null!;
foreach(var a in args){ var p=a.Split('|'); try{ switch(p[0]){
 case "open": db=new LiteDatabase(p[1]); break;
 case "put": {var c=db.GetCollection("d"); var n=int.Parse(p[2]); for(int i=0;i<n;i++) c.Upsert(new BsonDocument{["_id"]=int.Parse(p[1])+i,["x"]=new string('z',500)}); break;}
 case "count": Console.WriteLine($"{a} = {db.GetCollection("d").Count()}"); continue;
 case "range": Console.WriteLine($"{a} = {db.GetCollection("d").Find(Query.Between("_id",int.Parse(p[1]),int.Parse(p[2]))).Count()}"); continue;
 case "order": Console.WriteLine($"{a} = {db.GetCollection("d").Query().OrderByDescending("x").ToList().Count}"); continue;
 case "spill": {db.GetCollection("d").InsertBulk(Enumerable.Range(1,int.Parse(p[1])).Select(i=>new BsonDocument{["_id"]=i,["x"]="SECRET-"+((i*7919)%1000003)+new string('s',p.Length>2?int.Parse(p[2]):900)})); break;}
 case "spillread": { using var rd=db.GetCollection("d").Query().OrderBy("x").Select("{x}").ExecuteReader(); rd.Read(); Console.WriteLine("reading; open files:"); foreach(var fd in Directory.GetFiles("/proc/self/fd")) { try{ var t=new FileInfo(fd).LinkTarget; if(t!=null&&(t.Contains("litedb")||t.Contains(".db")||t.StartsWith("/tmp"))) Console.WriteLine("  "+t+"  "+(File.Exists(t)?File.GetUnixFileMode(t).ToString():"gone")); }catch{} } if(p.Length>1){ var q=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("bash",new[]{p[1]}))!; q.WaitForExit(); } break;}
 case "big": db.GetCollection("d").InsertBulk(Enumerable.Range(int.Parse(p[1]),int.Parse(p[2])).Select(i=>new BsonDocument{["_id"]=i,["x"]=new string((char)('a'+i%26),900)})); break;
 case "cp": db.Checkpoint(); break; case "rebuild": db.Rebuild(); break; case "close": db.Dispose(); break;
 case "sh": {var s=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("bash",new[]{"-c",p[1]}))!; s.WaitForExit(); continue;}
 case "kill": System.Diagnostics.Process.GetCurrentProcess().Kill(); break;
 } Console.WriteLine($"ok {a}"); }catch(Exception e){ Console.WriteLine($"ERR {a}: {e.GetType().Name} {e.Message}"); } }
