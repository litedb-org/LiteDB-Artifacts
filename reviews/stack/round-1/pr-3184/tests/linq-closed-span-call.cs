// net10.0, C# 14. Run against 5.0.21 and against the top of the stack. args[0] (optional): System.Core.dll files to inspect.
using System; using System.IO; using System.Linq; using System.Reflection.Metadata; using System.Reflection.PortableExecutable; using LiteDB;
foreach (var file in args)
{
    using var pe = new PEReader(File.OpenRead(file)); var md = pe.GetMetadataReader();
    foreach (var t in md.TypeDefinitions.Select(md.GetTypeDefinition).Where(t => md.GetString(t.Name) == "Expression`1"))
        Console.WriteLine(file.Split("referenceassemblies.")[^1] + ": " + string.Join(", ", t.GetMethods().Select(md.GetMethodDefinition).Where(m => md.GetString(m.Name) == "Compile").Select(m => "Compile/" + md.GetBlobReader(m.Signature).ReadSignatureParameterCount())));
}
void T(string n, Func<object> f) { try { Console.WriteLine(n + ": " + f()); } catch (Exception e) { Console.WriteLine(n + ": THROWS " + e.GetType().Name + " <- " + e.InnerException?.GetType().Name + " " + e.InnerException?.Message); } }
using var db = new LiteDatabase(new MemoryStream(), new BsonMapper());
var col = db.GetCollection<Row>("r"); col.Insert(new Row { Id = 1, S = "True", B = true });
int[] ids = { 1, 2, 3 }, ids2 = { 1, 2, 3 }; var n = 0;
Console.WriteLine("== " + typeof(LiteDatabase).Assembly.Location);
T("captured local", () => col.Count(x => x.Id > n));
T("x.B == ids.SequenceEqual(ids2)", () => col.Find(x => x.B == ids.SequenceEqual(ids2)).Count());
T("x.S == Helper(ids.Contains(3))", () => col.Find(x => x.S == P.Helper(ids.Contains(3))).Count());
T("ids.Contains(x.Id)", () => col.Find(x => ids.Contains(x.Id)).Count());
public class Row { public int Id { get; set; } public string S { get; set; } public bool B { get; set; } }
public static class P { public static string Helper(bool b) => b.ToString(); }
static class X { public static int ReadSignatureParameterCount(this BlobReader r) { var h = r.ReadSignatureHeader(); if (h.IsGeneric) r.ReadCompressedInteger(); return r.ReadCompressedInteger(); } }
