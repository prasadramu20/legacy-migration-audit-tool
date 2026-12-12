using System.Diagnostics;
using Audit.Analyzers;
using Audit.Reporting;
using Audit.Schema;
using Audit.Store;
using Audit.Store.Sqlite;
using Xunit.Abstractions;

namespace Audit.Tests;

/// <summary>
/// The size assumed for a large estate: 100 modules and about 1 million lines. The graph is made up,
/// so this says nothing about extraction, only about storing, analyzing and reporting.
/// </summary>
public class ScaleTests(ITestOutputHelper log)
{
    const int Modules = 100, TypesPerModule = 100, MethodsPerType = 10, LinesPerType = 100, CallsPerMethod = 3;

    [Fact]
    public async Task A_large_graph_is_stored_analyzed_and_reported()
    {
        var output = Estate();
        using var work = new TempEstate();
        var clock = Stopwatch.StartNew();

        await using var store = await SqliteGraphStore.OpenAsync(Path.Combine(work.Root, "audit.db"));
        var id = await Ingest.RunAsync(store, new ScanInfo("synthetic", DateTimeOffset.UnixEpoch, "test", SchemaVersion.Current), [output]);
        Lap("ingest");

        var rules = RulePack.LoadAll([Path.Combine(AppContext.BaseDirectory, "rules", "dotnet")]);
        var findings = await Blockers.RunAsync(store, id, rules);
        Lap("rules");

        await Assessment.RunAsync(store, id, new ScoringOptions(), []);
        Lap("assessment");

        var model = await Report.BuildAsync(store, (await store.GetScanAsync(id))!);
        var html = Report.Markdown(model);
        var markdown = Report.Markdown(model);
        var sarif = Report.Sarif(model);
        Lap("report");

        log.WriteLine($"{output.Nodes.Count} nodes, {output.Edges.Count} edges, {findings} findings; " +
            $"html {html.Length / 1024} KB, markdown {markdown.Length / 1024} KB, sarif {sarif.Length / 1024} KB");

        Assert.Equal(Modules, model.Modules.Count);
        // One BinaryFormatter use in each module, and one cycle between the first two.
        Assert.Equal(Modules, model.Findings.Count(f => f.RuleId == "NET-SER-001"));
        Assert.Equal(2, model.Assessments.Count(a => a.Cycle == 1));
        Assert.Equal(Modules - 1, model.Assessments.Max(a => a.Wave));

        void Lap(string stage)
        {
            log.WriteLine($"{stage}: {clock.Elapsed.TotalSeconds:0.0} s");
            clock.Restart();
        }
    }

    /// <summary>A chain of modules, each also using the first, with one endpoint at the far end.</summary>
    static AdapterOutput Estate()
    {
        var nodes = new List<Node>();
        var edges = new List<Edge>();

        string Add(NodeType type, string name, params (string Key, string Value)[] props)
        {
            var id = Identity.NodeId(type, name);
            nodes.Add(new Node(type, id, name, props.ToDictionary(p => p.Key, p => p.Value),
                [new Evidence($"{name}.cs", 1, 1, Confidence.Source)]));
            return id;
        }

        void Link(EdgeType type, string from, string to) =>
            edges.Add(new Edge(type, from, to, [new Evidence("Code.cs", 1, 1, Confidence.Source)]));

        var formatter = Add(NodeType.ExternalApi, "System.Runtime.Serialization.Formatters.Binary.BinaryFormatter",
            (Props.QualifiedName, "System.Runtime.Serialization.Formatters.Binary.BinaryFormatter"));
        var common = Add(NodeType.ExternalApi, "System.Collections.Generic.List",
            (Props.QualifiedName, "System.Collections.Generic.List"));

        var modules = new List<string>();
        var methods = new List<string>();
        for (var m = 0; m < Modules; m++)
        {
            var module = Add(NodeType.Module, $"M{m:000}", (Props.Loc, $"{TypesPerModule * LinesPerType}"));
            modules.Add(module);
            if (m > 0) Link(EdgeType.DependsOn, module, modules[m - 1]);
            if (m > 1) Link(EdgeType.DependsOn, module, modules[0]);

            for (var t = 0; t < TypesPerModule; t++)
            {
                var type = Add(NodeType.Type, $"M{m:000}.T{t}");
                Link(EdgeType.Contains, module, type);
                for (var f = 0; f < MethodsPerType; f++)
                {
                    var method = Add(NodeType.Method, $"M{m:000}.T{t}.F{f}", (Props.Complexity, "3"));
                    methods.Add(method);
                    Link(EdgeType.Contains, type, method);
                    Link(EdgeType.UsesApi, method, common);
                    if (t == 0 && f == 0) Link(EdgeType.UsesApi, method, formatter);
                }
            }
        }

        // The first two modules depend on each other.
        Link(EdgeType.DependsOn, modules[0], modules[1]);
        Link(EdgeType.Exposes, modules[^1], Add(NodeType.Endpoint, "Default.aspx", (Props.Protocol, "webforms")));

        for (var i = 0; i < methods.Count; i++)
            for (var c = 1; c <= CallsPerMethod; c++)
                Link(EdgeType.Calls, methods[i], methods[(i + c * 7) % methods.Count]);

        return new AdapterOutput("synthetic", "test", nodes, edges, []);
    }
}
