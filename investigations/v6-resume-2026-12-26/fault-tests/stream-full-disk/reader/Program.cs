// Opens a file with LiteDB from source: reader stream|name <file>
using LiteDB;
try
{
    using var stream = args[0] == "stream" ? new FileStream(args[1], FileMode.Open, FileAccess.ReadWrite) : null;
    using var db = stream != null ? new LiteDatabase(stream) : new LiteDatabase(args[1]);
    Console.WriteLine($"opened, {db.GetCollection("d").FindAll().Count()} documents");
}
catch (Exception ex) { Console.WriteLine(ex); }
