using LiteDB; using System.Globalization;
var f=args[1]; 
BsonMapper M(){ var m=new BsonMapper();
 if(args[2]=="ticks") m.RegisterType<DateTime>(d=>d.Ticks, b=>new DateTime(b.AsInt64));
 if(args[2]=="iso") m.RegisterType<DateTime>(d=>d.ToString("o"), b=>DateTime.Parse(b.AsString,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind));
 return m;}
using var db=new LiteDatabase(f,M());
if(args[0]=="w"){ db.FileStorage.Upload("a","a.txt",new MemoryStream(new byte[]{1,2})); }
Console.WriteLine(db.GetCollection("_files").FindAll().First().ToString());
try{ Console.WriteLine("read: "+db.FileStorage.FindById("a").UploadDate.ToString("o")); }catch(Exception e){Console.WriteLine(e.GetType().Name+": "+e.Message);}
try{ using var ms=new MemoryStream(); db.FileStorage.Download("a",ms); Console.WriteLine("download "+ms.Length); }catch(Exception e){Console.WriteLine(e.GetType().Name+": "+e.Message);}
