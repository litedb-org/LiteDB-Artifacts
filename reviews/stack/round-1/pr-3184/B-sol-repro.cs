using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using LiteDB.SourceGenerator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
namespace LiteDB.AotTests;
[TestClass]
public class ReviewBCompilerEdgeTests
{
    [DataTestMethod]
    [DataRow("normal", "[LiteDB.BsonSourceGenerated] public sealed class R { public int Id {get;set;} }")]
    [DataRow("keywords", "namespace @event { [LiteDB.BsonSourceGenerated] public sealed partial class @class { public int @int {get;set;} } public sealed partial class @class { public string @string {get;set;} } }")]
    [DataRow("nested-enum", "public static class E { public enum State { A } } [LiteDB.BsonSourceGenerated] public sealed class R { public int Id {get;set;} public E.State State {get;set;} }")]
    [DataRow("required", "[LiteDB.BsonSourceGenerated] public sealed class R { public int Id {get;set;} public required string Name {get;set;} }")]
    [DataRow("file", "[LiteDB.BsonSourceGenerated] file sealed class R { public int Id {get;set;} }")]
    [DataRow("hidden", "public class Base { public int Id {get;set;} } [LiteDB.BsonSourceGenerated] public sealed class R : Base { [LiteDB.BsonIgnore] public new string Id {get;set;} }")]
    public void AcceptedModelMustCompile(string name, string source)
    {
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p)).Append(MetadataReference.CreateFromFile(typeof(BsonMapper).Assembly.Location));
        var compilation = CSharpCompilation.Create("Edge" + name, new[] { CSharpSyntaxTree.ParseText(source) }, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var inputErrors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.AreEqual(0, inputErrors.Length, string.Join("\n", inputErrors.Select(d => d.ToString())));
        var diagnostics = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new BsonSourceGenerationAnalyzer()))
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics.Select(d => d.ToString())));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new BsonSourceGenerator().AsSourceGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generationDiagnostics);
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
        Assert.IsFalse(errors.Any(), string.Join("\n", errors.Select(d => d.ToString())));
    }
}

public class ReviewBHiddenBase
{
    public int Id { get; set; }
    public int Value { get; set; }
}
[LiteDB.BsonSourceGenerated]
public sealed class ReviewBHiddenDerived : ReviewBHiddenBase
{
    [LiteDB.BsonIgnore] public new int Value { get; set; }
}
[TestClass]
public class ReviewBHiddenRuntimeTests
{
    [TestMethod]
    public void IgnoredHiddenPropertyMustNotReplaceMappedBaseProperty()
    {
        var mapper = new BsonMapper();
        LiteDB.Generated.LiteDbGeneratedMappings.Register(mapper);
        using var db = new LiteDatabase(new MemoryStream(), mapper);
        var collection = db.GetGeneratedCollection<ReviewBHiddenDerived>("rows");
        var input = new ReviewBHiddenDerived { Id = 1, Value = 99 };
        ((ReviewBHiddenBase)input).Value = 42;
        collection.Insert(input);
        var document = db.GetCollection("rows").FindById(1);
        Assert.AreEqual(42, document["Value"].AsInt32, "Mapped base value must be stored; ignored derived value is 99.");
    }
}

[TestClass]
public class ReviewBConcurrencyTests
{
    [TestMethod]
    public void SharedMapperFirstUseFromEightThreads()
    {
        var mapper = new BsonMapper();
        LiteDB.Generated.LiteDbGeneratedMappings.Register(mapper);
        using var start = new System.Threading.Barrier(8);
        var tasks = Enumerable.Range(1, 8).Select(id => System.Threading.Tasks.Task.Factory.StartNew(() =>
        {
            Assert.IsTrue(start.SignalAndWait(TimeSpan.FromSeconds(10)));
            for (var round = 0; round < 3; round++)
            {
                var input = new ReviewBHiddenDerived { Id = id, Value = id + round };
                var document = mapper.ToDocument(input);
                var result = mapper.ToObject<ReviewBHiddenDerived>(document);
                Assert.AreEqual(id, result.Id);
                using var db = new LiteDatabase(new MemoryStream(), mapper);
                var collection = db.GetGeneratedCollection<ReviewBHiddenDerived>("rows");
                collection.Insert(input);
                Assert.AreEqual(id, collection.FindById(id).Id);
            }
        }, System.Threading.CancellationToken.None, System.Threading.Tasks.TaskCreationOptions.LongRunning,
            System.Threading.Tasks.TaskScheduler.Default)).ToArray();
        Assert.IsTrue(System.Threading.Tasks.Task.WaitAll(tasks, TimeSpan.FromSeconds(30)));
    }
}
