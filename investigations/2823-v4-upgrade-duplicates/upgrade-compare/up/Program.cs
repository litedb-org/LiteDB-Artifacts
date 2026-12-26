using LiteDB; using System.Diagnostics;
var file=args[0]; var extra=args.Length>1?args[1]:"";
var sw=Stopwatch.StartNew(); long live=0; 
using(var db=new LiteDatabase($"filename={file};upgrade=true;{extra}")){
 var t=sw.Elapsed; Process.GetCurrentProcess().Refresh();
 var hwm=File.ReadLines("/proc/self/status").First(x=>x.StartsWith("VmHWM"));
 Console.WriteLine($"{Path.GetFileName(file)} {typeof(LiteDatabase).Assembly.GetCustomAttributes(false).OfType<System.Runtime.Versioning.TargetFrameworkAttribute>().First().FrameworkName} time={t.TotalSeconds:F1}s {hwm.Replace("\t"," ")} alloc={GC.GetTotalAllocatedBytes()/1e6:F0}MB size={new FileInfo(file).Length/1e6:F0}MB");
 foreach(var n in db.GetCollectionNames()) Console.WriteLine($"   {n}: {db.GetCollection(n).Count()} idx: {string.Join(",",db.GetCollection("$indexes").Find(x=>x["collection"]==n).Select(x=>x["name"].AsString+(x["unique"].AsBoolean?"!":"")))}");
}
