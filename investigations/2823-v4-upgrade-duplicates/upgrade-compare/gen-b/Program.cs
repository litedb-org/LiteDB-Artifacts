using LiteDB; using System.Globalization;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var kind=args[0]; var file=args[1]; var n=int.Parse(args[2]); var pw=args.Length>3?";password="+args[3]:"";
File.Delete(file);
var r=new Random(7); Guid G(){var b=new byte[16]; r.NextBytes(b); return new Guid(b);}
using var db=new LiteDatabase($"filename={file};journal=false"+pw);
if(kind.StartsWith("small")) { var c=db.GetCollection("rows"); bool guid=kind.EndsWith("guid");
 for(int s=0;s<n;s+=10000) c.InsertBulk(Enumerable.Range(s,Math.Min(10000,n-s)).Select(i=>new BsonDocument{["_id"]=guid?new BsonValue(G()):i,["name"]="name"+r.Next(),["age"]=r.Next(100),["email"]="u"+i+"@x.org",["tags"]=new BsonArray{"t"+r.Next(50),"t"+r.Next(50)}}));
 c.EnsureIndex("name"); c.EnsureIndex("age"); c.EnsureIndex("email",true); c.EnsureIndex("tags","$.tags[*]"); }
else if(kind.StartsWith("large")) { var c=db.GetCollection("rows"); bool guid=kind.EndsWith("guid"); var p=new byte[1000000]; 
 for(int i=0;i<n;i++){ r.NextBytes(p); c.Insert(new BsonDocument{["_id"]=guid?new BsonValue(G()):i,["p"]=p,["k"]=i}); } c.EnsureIndex("k",true);}
else if(kind=="dup") { var c=db.GetCollection("rows"); var pad=new string('p',300);
 for(int s=0;s<n;s+=5000) c.InsertBulk(Enumerable.Range(s,Math.Min(5000,n-s)).SelectMany(i=>new[]{"key"+i.ToString("D7"),"KEY"+i.ToString("D7")}.Select((id,k)=>new BsonDocument{["_id"]=id,["k"]=k,["u"]=id,["p"]=pad})));
 c.EnsureIndex("u",true); c.EnsureIndex("k"); }
else if(kind=="chunks") { for(int i=0;i<n;i++){ var p=new byte[200000]; r.NextBytes(p); db.FileStorage.Upload("f"+i,"f"+i,new MemoryStream(p)); db.FileStorage.Upload("F"+i,"F"+i,new MemoryStream(p)); } }
if(kind=="bigdup"){ var c=db.GetCollection("rows"); for(int i=0;i<n;i++) foreach(var id in new[]{"k"+i,"K"+i}){ var p=new byte[9000000]; r.NextBytes(p); c.Insert(new BsonDocument{["_id"]=id,["p"]=p}); } }
Console.WriteLine($"{kind} {new FileInfo(file).Length/1e6} MB");
