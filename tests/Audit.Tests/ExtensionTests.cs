using Audit.Adapter.DotNet;
using Audit.Cli;
using Audit.Reporting;
using Audit.Schema;
using Audit.Store.Sqlite;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;

namespace Audit.Tests;

/// <summary>What an add-on pack can plug into: the adapter's reading of code, and the report.</summary>
public class ExtensionTests
{
    /// <summary>Marks every method, to show which node each path hands out.</summary>
    sealed class Marker : IDotNetExtension
    {
        public void Source(SyntaxTree tree, SemanticModel model, ISourceContext context)
        {
            foreach (var method in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                context.Graph.Has(context.Owner(method), "seen", context.At(method.Identifier.GetLocation()));
        }

        public void Method(MethodDefinition method, IMethodContext context)
        {
            if (!method.IsConstructor) context.Graph.Has(context.Owner, "seen", context.At(method.Body.Instructions[0]));
        }
    }

    sealed class Broken : IDotNetExtension
    {
        public void Source(SyntaxTree tree, SemanticModel model, ISourceContext context) => throw new InvalidOperationException("broken");
        public void Method(MethodDefinition method, IMethodContext context) => throw new InvalidOperationException("broken");
    }

    sealed class Section : IReportSection
    {
        public string Id => Report.TableSection;

        public IReadOnlyList<Report.Block> Write(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges) =>
            [new Report.Heading(2, "Added here"), new Report.Table(["Methods"], [[nodes.Count(n => n.Type == NodeType.Method).ToString()]])];
    }

    const string Source = "namespace Shop { public class Cart { public void Save() { } } }";

    static List<string> Marked(AdapterOutput output)
    {
        var names = output.Nodes.ToDictionary(n => n.Id, n => n.Name);
        return output.Edges.Where(e => e.Type == EdgeType.Has && names[e.To] == "seen").Select(e => names[e.From]).ToList();
    }

    [Fact]
    public void Source_and_binary_give_an_extension_the_same_node_for_a_method()
    {
        using var source = new TempEstate().Project("Shop", "v4.8", Source);
        using var binary = new TempEstate();
        BinaryTests.Compile(binary, "deployed/Shop.dll", "Shop", Source);

        var fromSource = Extractor.Extract(source.Root, extensions: [new Marker()]).Output;
        var fromBinary = Extractor.Extract(binary.Root, extensions: [new Marker()]).Output;

        var owner = Assert.Single(Marked(fromSource));
        Assert.Contains("Save", owner);
        Assert.Single(Marked(fromBinary));
        Assert.Equal(
            fromSource.Edges.Single(e => e.Type == EdgeType.Has).From,
            fromBinary.Edges.Single(e => e.Type == EdgeType.Has).From);
    }

    [Fact]
    public void A_failing_extension_is_reported_and_the_audit_goes_on()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", Source);

        var (output, failed) = Extractor.Extract(estate.Root, extensions: [new Broken(), new Marker()]);

        Assert.Equal(0, failed);
        Assert.Single(output.Diagnostics, d => d.Level == "error" && d.Message.Contains("broken"));
        Assert.Single(Marked(output));
    }

    sealed class Counting : IDotNetExtension
    {
        int _files;

        public void Source(SyntaxTree tree, SemanticModel model, ISourceContext context) => _files++;
        public void Method(MethodDefinition method, IMethodContext context) { }

        public void Complete(IEstateContext context)
        {
            foreach (var (_, file) in context.Files("*.map"))
                context.Warn(file, $"seen after {_files} source files");
        }
    }

    [Fact]
    public void An_extension_is_told_when_all_is_read_and_given_the_files_of_the_estate()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", Source);
        File.WriteAllText(Path.Combine(estate.Root, "Shop", "model.map"), "x");
        Directory.CreateDirectory(Path.Combine(estate.Root, "Shop", "obj"));
        File.WriteAllText(Path.Combine(estate.Root, "Shop", "obj", "copy.map"), "x");

        var (output, _) = Extractor.Extract(estate.Root, extensions: [new Counting()]);

        var seen = Assert.Single(output.Diagnostics, d => d.Message.StartsWith("seen after", StringComparison.Ordinal));
        Assert.Equal("Shop/model.map", seen.Unit);
        Assert.NotEqual("seen after 0 source files", seen.Message);
    }

    sealed class Beside : IReportSection
    {
        public string Id => "beside";
        public bool BesideDependencies => true;
        public IReadOnlyList<Report.Block> Write(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges) =>
            [new Report.Heading(2, "Beside the seams")];
    }

    [Fact]
    public async Task A_section_can_be_placed_with_the_dependencies()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", Source);
        using var work = new TempEstate();
        var db = Path.Combine(work.Root, "audit.db");
        Assert.Equal(0, await Commands.Build(work.Root).Parse(["run", estate.Root, "--db", db, "--out", Path.Combine(work.Root, "out")]).InvokeAsync());
        await using var store = await SqliteGraphStore.OpenAsync(db);
        var scan = (await store.GetScanAsync(null))!;

        var model = await Report.BuildAsync(store, scan, sections: [new Section(), new Beside()]);

        Assert.Equal("Beside the seams", Assert.IsType<Report.Heading>(Assert.Single(model.BesideDependencies)).Text);
        var markdown = Report.Markdown(model);
        Assert.True(markdown.IndexOf("Candidate seams", StringComparison.Ordinal) < markdown.IndexOf("Beside the seams", StringComparison.Ordinal));
        Assert.True(markdown.IndexOf("Beside the seams", StringComparison.Ordinal) < markdown.IndexOf("Added here", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_section_is_written_into_the_report_and_without_one_table_usage_is_not_assessed()
    {
        using var estate = new TempEstate().Project("Shop", "v4.8", Source);
        using var work = new TempEstate();
        var db = Path.Combine(work.Root, "audit.db");
        Assert.Equal(0, await Commands.Build(work.Root).Parse(["run", estate.Root, "--db", db, "--out", Path.Combine(work.Root, "out")]).InvokeAsync());
        await using var store = await SqliteGraphStore.OpenAsync(db);
        var scan = (await store.GetScanAsync(null))!;

        var without = await Report.BuildAsync(store, scan);
        var with = await Report.BuildAsync(store, scan, sections: [new Section()]);

        Assert.Contains("Not assessed", Report.Markdown(without));
        Assert.Contains("Added here", Report.Markdown(with));
        Assert.DoesNotContain("Not assessed: which code reads", Report.Markdown(with));
    }
}
