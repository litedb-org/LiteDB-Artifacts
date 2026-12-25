using System; using System.IO; using System.Text; using System.Linq; using System.Globalization; using LiteDB;
var path = args[1];
var m = new BsonMapper();
m.RegisterType<DateTime>(d => d.ToUniversalTime().ToString("o"), b => DateTime.Parse(b.AsString, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
using var db = new LiteDatabase(path, m);
Console.WriteLine(typeof(LiteDatabase).Assembly.GetName().Version);
if (args[0] == "write") { db.FileStorage.Upload("a.txt", "a.txt", new MemoryStream(Encoding.UTF8.GetBytes("hello"))); }
Console.WriteLine(db.GetCollection("_files").FindAll().First().ToString());
void T(string n, Func<object> f) { try { Console.WriteLine(n + ": " + f()); } catch (Exception e) { Console.WriteLine(n + ": THROWS " + e.GetType().Name + " " + e.Message); } }
T("FindById", () => db.FileStorage.FindById("a.txt").UploadDate.Kind);
T("OpenRead", () => new StreamReader(db.FileStorage.OpenRead("a.txt")).ReadToEnd());
T("FindAll", () => db.FileStorage.FindAll().Count());
T("Upload over", () => { db.FileStorage.Upload("a.txt", "a.txt", new MemoryStream(Encoding.UTF8.GetBytes("hello2"))); return "ok"; });
T("Upload new", () => { db.FileStorage.Upload("b.txt", "b.txt", new MemoryStream(Encoding.UTF8.GetBytes("b"))); return db.GetCollection("_files").FindById("b.txt"); });
