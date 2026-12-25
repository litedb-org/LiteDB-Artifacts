using System;
using System.IO;
using System.Linq;
using LiteDB.SourceGenerator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
namespace LiteDB.AotTests
{
    [TestClass] public class ZReviewB
    {
        void Run(string name, string src)
        {
            var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
                .Append(MetadataReference.CreateFromFile(typeof(BsonSourceGeneratedAttribute).Assembly.Location));
            var c = CSharpCompilation.Create("X", new[] { CSharpSyntaxTree.ParseText(src) }, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
            var own = c.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
            var an = c.WithAnalyzers(System.Collections.Immutable.ImmutableArray.Create<DiagnosticAnalyzer>(new BsonSourceGenerationAnalyzer())).GetAnalyzerDiagnosticsAsync().Result;
            CSharpGeneratorDriver.Create(new BsonSourceGenerator().AsSourceGenerator()).RunGeneratorsAndUpdateCompilation(c, out var o, out _);
            Console.WriteLine($"{name}: source errors {own.Length}; LDBSG [{string.Join("; ", an.Select(d => d.Id + " " + d.GetMessage()))}]; after generation: " +
                string.Join(" | ", o.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).Select(d => d.Severity + " " + d.Id + " " + d.GetMessage())));
        }
        [TestMethod] public void Shapes()
        {
            Run("required", "[LiteDB.BsonSourceGenerated] public sealed class R { public int Id { get; set; } public required string Name { get; set; } }");
            Run("bsonctor", "[LiteDB.BsonSourceGenerated] public sealed class R { public R(){} [LiteDB.BsonCtor] public R(int id){Id=id;} public int Id { get; set; } }");
            Run("base+derived id", "public class Person { public int PersonId {get;set;} } [LiteDB.BsonSourceGenerated] public sealed class Employee : Person { public int EmployeeId { get; set; } }");
            Run("nullable list", "using System.Collections.Generic; [LiteDB.BsonSourceGenerated] public sealed class R { public int Id { get; set; } public List<string?> L {get;set;} = new(); public string?[] A {get;set;} = new string?[0]; public Dictionary<string,object> D {get;set;} = new(); }");
        }
    }
}
