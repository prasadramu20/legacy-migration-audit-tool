using Audit.Adapter.DotNet;
using Audit.Analyzers;
using Audit.Schema;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace Audit.Tests;

public class BinaryTests
{
    const string Source = """
        using System;
        using System.Collections.Generic;
        using System.IO;
        using System.Runtime.Serialization.Formatters.Binary;
        using System.Web.UI;

        namespace Shop
        {
            public class CartPage : Page
            {
                readonly BinaryFormatter _shared = new BinaryFormatter();

                public CartPage() { }

                public void Save<T>(Stream stream, List<T> items, ref int count, int[] sizes)
                {
                    Action write = () => new BinaryFormatter().Serialize(stream, Name(new Inner()));
                    write();
                }

                public IEnumerable<object> Lazy() { yield return new BinaryFormatter(); }

                string Name(Inner inner) { return "cart"; }

                public class Inner { }
            }
        }
        """;

    /// <summary>Compiles the way a legacy estate would have been built: against .NET Framework 4.8.</summary>
    internal static void Compile(TempEstate estate, string path, string assembly, string source, bool symbols = true,
        string[]? references = null, bool optimize = false)
    {
        var framework = Path.Combine(
            Environment.GetEnvironmentVariable("NUGET_PACKAGES")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
            "microsoft.netframework.referenceassemblies.net48", "1.0.3", "build", ".NETFramework", "v4.8");

        var compilation = CSharpCompilation.Create(assembly,
            [CSharpSyntaxTree.ParseText(SourceText.From(source, System.Text.Encoding.UTF8), path: @"C:\build\agent\Code.cs")],
            new[] { "mscorlib", "System", "System.Core", "System.Web" }
                .Select(n => Path.Combine(framework, n + ".dll"))
                .Concat(references ?? [])
                .Select(p => MetadataReference.CreateFromFile(p)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: optimize ? OptimizationLevel.Release : OptimizationLevel.Debug));

        var full = Path.Combine(estate.Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        using var dll = File.Create(full);
        using var pdb = symbols ? File.Create(Path.ChangeExtension(full, ".pdb")) : null;
        var result = compilation.Emit(dll, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        Assert.True(result.Success, string.Join('\n', result.Diagnostics));
    }

    static List<Node> Findings(AdapterOutput output)
    {
        var rules = RulePack.Load(Path.Combine(AppContext.BaseDirectory, "rules", "dotnet")).Rules;
        return Blockers.Match(output.Nodes, output.Edges, rules).Nodes.Where(n => n.Type == NodeType.Finding).ToList();
    }

    static HashSet<string> Keys(IEnumerable<Node> findings) => findings.Select(f => f.Props["fingerprint"]).ToHashSet();

    [Fact]
    public void An_assembly_without_source_yields_findings_with_locations()
    {
        using var estate = new TempEstate();
        Compile(estate, "deployed/Shop.dll", "Shop", Source);

        var (output, failed) = Extractor.Extract(estate.Root);

        Assert.Equal(0, failed);
        var findings = Findings(output);
        Assert.Contains(findings, f => f.Props["ruleId"] == "NET-WEB-001");
        Assert.All(findings.SelectMany(f => f.Evidence), e =>
        {
            Assert.Equal(Confidence.Binary, e.Confidence);
            Assert.Equal("deployed/Shop.dll", e.File);
            Assert.DoesNotContain("build", e.Member); // the builder's paths stay out
        });
        Assert.Contains(findings.SelectMany(f => f.Evidence), e => e.Member!.Contains("Code.cs:"));
        // Lambdas and iterators are reported against the method that was written.
        Assert.Contains(findings.SelectMany(f => f.Evidence), e => e.Member!.StartsWith("Shop.CartPage.Save"));
        Assert.Contains(findings.SelectMany(f => f.Evidence), e => e.Member!.StartsWith("Shop.CartPage.Lazy"));
        Assert.DoesNotContain(output.Nodes, n => n.Name.Contains("__") || n.Name.Contains("<>"));
        // Roslyn adds no TargetFrameworkAttribute, as with builds for 3.5 and earlier.
        Assert.Equal("unknown", output.Nodes.Single(n => n.Type == NodeType.Module).Props[Props.TargetFramework]);
    }

    [Fact]
    public void Source_and_binary_of_the_same_code_merge_into_one_graph()
    {
        using var source = new TempEstate().Project("Shop", "v4.8", Source, "<Reference Include=\"System.Web\" />");
        var (sourceOnly, _) = Extractor.Extract(source.Root);

        using var both = new TempEstate().Project("Shop", "v4.8", Source, "<Reference Include=\"System.Web\" />");
        Compile(both, "deployed/Shop.dll", "Shop", Source);
        var (merged, _) = Extractor.Extract(both.Root);

        // The same types, methods and findings: the binary adds evidence, not duplicates.
        static IEnumerable<string> Code(AdapterOutput output) =>
            output.Nodes.Where(n => n.Type is NodeType.Module or NodeType.Type or NodeType.Method).Select(n => $"{n.Type} {n.Name}").Order();
        Assert.Equal(Code(sourceOnly), Code(merged));
        Assert.Equal(Keys(Findings(sourceOnly)), Keys(Findings(merged)));
        Assert.All(Findings(merged), f =>
        {
            Assert.Contains(f.Evidence, e => e.Confidence == Confidence.Source);
            Assert.Contains(f.Evidence, e => e.Confidence == Confidence.Binary);
        });
        var calls = sourceOnly.Edges.Where(e => e.Type == EdgeType.Calls).Select(e => e.Key).ToHashSet();
        Assert.NotEmpty(calls);
        Assert.Subset(merged.Edges.Select(e => e.Key).ToHashSet(), calls);
    }

    [Fact]
    public void A_dependency_that_is_not_there_is_reported_and_does_not_stop_the_scan()
    {
        using var work = new TempEstate();
        Compile(work, "Vendor.dll", "Vendor", "namespace Vendor { public class Gateway { } }");
        using var estate = new TempEstate();
        Compile(estate, "Billing.dll", "Billing",
            "using System.Runtime.Serialization.Formatters.Binary; class B : Vendor.Gateway { void M() { new BinaryFormatter(); } }",
            symbols: false, references: [Path.Combine(work.Root, "Vendor.dll")]);
        estate.Write("native.dll", "not an assembly");

        var (output, failed) = Extractor.Extract(estate.Root);

        Assert.Equal(0, failed);
        Assert.Single(Findings(output));
        Assert.Contains(output.Diagnostics, d => d.Message == "Referenced assembly not analysed: Vendor");
        Assert.Contains(output.Diagnostics, d => d.Unit == "native.dll" && d.Message == "Not a .NET assembly.");
    }

    [Fact]
    public void Build_output_folders_are_read_only_when_configured()
    {
        using var estate = new TempEstate();
        Compile(estate, "site/bin/Shop.dll", "Shop", Source);

        var (without, _) = Extractor.Extract(estate.Root);
        Assert.DoesNotContain(without.Nodes, n => n.Type == NodeType.Module);
        Assert.Contains(without.Diagnostics, d => d.Message.StartsWith("1 assemblies in bin"));

        estate.Write("audit.yml", "target: net10.0\nbinaries: [\"site/bin/*.dll\"]\n");
        var (with, _) = Extractor.Extract(estate.Root);
        Assert.Single(with.Nodes, n => n.Type == NodeType.Module);

        estate.Write("audit.yml", "exclude: [\"site/**\"]\n");
        var (excluded, _) = Extractor.Extract(estate.Root);
        Assert.Empty(excluded.Nodes);
    }
}
