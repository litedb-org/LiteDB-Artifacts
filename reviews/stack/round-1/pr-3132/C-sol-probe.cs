using LiteDB;
var root = Path.Combine(Path.GetTempPath(), "litedb-C-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var source = Path.Combine(root,"source"); Directory.CreateDirectory(source);
var original = Path.Combine(source,"test.db");
void Read(string path) { using var db = new LiteDatabase($"Filename={path};Connection=Shared;Shared Linger=0"); Console.WriteLine("COUNT=" + db.GetCollection("items").Count() + "; VALUE=" + db.GetCollection("items").FindById(1)["value"].AsString); }
try {
 using (var db = new LiteDatabase($"Filename={original};Connection=Shared;Shared Linger=0")) db.GetCollection("items").Insert(new BsonDocument { ["_id"] = 1, ["value"] = "retained" });
 Console.WriteLine("FILES=" + string.Join(",", Directory.GetFiles(source).Select(Path.GetFileName)));
 Read(original);
 var target = Path.Combine(root,"target"); Directory.Move(source,target);
 var moved = Path.Combine(target,"test.db");
 var before = File.ReadAllBytes(moved);
 try { Read(moved); Console.WriteLine("MOVE PASS"); } catch (Exception ex) { Console.WriteLine("MOVE FAIL=" + ex); }
 Console.WriteLine("MOVE REFUSAL PRESERVED DB=" + before.SequenceEqual(File.ReadAllBytes(moved)));
 File.Delete(moved + "-shm");
 Read(moved); Console.WriteLine("REMOVE SHM PASS");
 using (var rw = new LiteDatabase($"Filename={moved};Connection=Shared;Shared Linger=0"))
 using (var ro = new LiteDatabase($"Filename={moved};Connection=Shared;ReadOnly=true;Shared Linger=0"))
 { Console.WriteLine("MIXED READONLY COUNT=" + ro.GetCollection("items").Count()); try { ro.GetCollection("items").Insert(new BsonDocument { ["_id"] = 2 }); Console.WriteLine("READONLY WRITE UNEXPECTED PASS"); } catch (Exception ex) { Console.WriteLine("READONLY WRITE REFUSED=" + ex.GetType().Name); } }
 if (!OperatingSystem.IsWindows()) {
  File.SetUnixFileMode(moved + "-shm", UnixFileMode.UserRead);
  try { using var ro = new LiteDatabase($"Filename={moved};Connection=Shared;ReadOnly=true;Shared Linger=0"); Console.WriteLine("UNWRITABLE SHM READ COUNT=" + ro.GetCollection("items").Count()); }
  finally { File.SetUnixFileMode(moved + "-shm", UnixFileMode.UserRead | UnixFileMode.UserWrite); }
 }
 var cs = new ConnectionString { Filename=moved, Connection=ConnectionType.Shared, SharedOneFile=false, SharedMemorySize=4194304, SharedProcessCapacity=42, SharedGenerationCapacity=13, SharedLinger=0, Password="a;\"b" };
 var parsed = new ConnectionString(cs.ToString(true));
 Console.WriteLine("CONNECTION ROUNDTRIP=" + (parsed.Filename==cs.Filename && parsed.Password==cs.Password && parsed.SharedOneFile==cs.SharedOneFile && parsed.SharedProcessCapacity==42 && parsed.SharedGenerationCapacity==13 && parsed.SharedMemorySize==4194304 && parsed.SharedLinger==0));
} finally { LiteDatabase.ReleaseAllIdle(); Directory.Delete(root,true); }
