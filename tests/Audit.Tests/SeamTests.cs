using Audit.Adapter.DotNet;
using Audit.Analyzers;
using Audit.Schema;

namespace Audit.Tests;

public class SeamTests
{
    // Two features, each four types that use one another, and a Log that everything uses.
    static string Feature(string name) => $$"""
        namespace Shop.{{name}}
        {
            public class {{name}}Service { {{name}}Store store; {{name}}Rules rules; public void Run({{name}}Item item) { Shop.Log.Write(); store.Save(item); rules.Check(item); } }
            public class {{name}}Store { {{name}}Rules rules; public void Save({{name}}Item item) { Shop.Log.Write(); } }
            public class {{name}}Rules { public void Check({{name}}Item item) { var other = new {{name}}Item(); Shop.Log.Write(); } }
            public class {{name}}Item { public {{name}}Item Next; }
        }
        """;

    static readonly string Code = "namespace Shop { public static class Log { public static void Write() { } } }\n";

    static TempEstate Estate() => new TempEstate().Project("Shop", "v4.8",
        Code + Feature("Orders") + Feature("Stock") + "namespace Shop.Extra { " +
        string.Concat(Enumerable.Range(1, 6).Select(i => $"class Page{i} {{ void Show() {{ Shop.Log.Write(); }} }} ")) + "}");

    static SeamAnalysis Find(TempEstate estate)
    {
        var (output, failed) = Extractor.Extract(estate.Root);
        Assert.Equal(0, failed);
        return Seams.Find(output.Nodes, output.Edges);
    }

    static string Short(string name) => name.Split('.')[^1];

    [Fact]
    public void Types_that_use_one_another_are_grouped_and_what_all_use_is_set_aside()
    {
        using var estate = Estate();

        var seams = Find(estate);

        Assert.Equal(
            ["OrdersItem,OrdersRules,OrdersService,OrdersStore", "StockItem,StockRules,StockService,StockStore"],
            seams.Groups.Select(g => string.Join(',', g.MainTypes.Select(Short).Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal));
        Assert.All(seams.Groups, g => Assert.Equal(100, g.HeldTogether));
        Assert.All(seams.Groups, g => Assert.Equal(["Shop (4)"], g.Modules));
        Assert.Equal("Log", Short(Assert.Single(seams.Hubs).Name));
        Assert.False(seams.UsesTables);
        Assert.All(seams.Groups, g => Assert.Equal(4, g.Members.Distinct().Count()));
    }

    [Fact]
    public void A_field_a_parameter_and_a_new_object_are_references()
    {
        using var estate = Estate();

        var (output, _) = Extractor.Extract(estate.Root);

        var names = output.Nodes.ToDictionary(n => n.Id, n => Short(n.Name));
        var references = output.Edges.Where(e => e.Type == EdgeType.References).Select(e => $"{names[e.From]} {names[e.To]}").ToList();
        Assert.Contains("OrdersService OrdersStore", references); // a field
        Assert.Contains("OrdersStore OrdersItem", references); // a parameter
        Assert.Contains("OrdersRules OrdersItem", references); // a new object
        Assert.DoesNotContain("OrdersItem OrdersItem", references);
    }

    [Fact]
    public void Binaries_give_the_same_groups_as_source()
    {
        using var source = Estate();
        using var binaries = new TempEstate();
        BinaryTests.Compile(binaries, "deployed/Shop.dll", "Shop",
            Code + Feature("Orders") + Feature("Stock") + "namespace Shop.Extra { " +
            string.Concat(Enumerable.Range(1, 6).Select(i => $"class Page{i} {{ void Show() {{ Shop.Log.Write(); }} }} ")) + "}");

        static IEnumerable<string> Groups(SeamAnalysis seams) =>
            seams.Groups.Select(g => string.Join(',', g.MainTypes.Select(Short).Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal);

        Assert.Equal(Groups(Find(source)), Groups(Find(binaries)));
    }

    static Node Type(string name, string module) => new(NodeType.Type, name, name, new Dictionary<string, string>(), []);
    static Edge Edge(EdgeType type, string from, string to) => new(type, from, to, []);

    /// <summary>A graph built by hand: modules holding types, and references between them.</summary>
    static (List<Node> Nodes, List<Edge> Edges) Graph(string module, params string[] types)
    {
        var nodes = new List<Node> { new(NodeType.Module, module, module, new Dictionary<string, string>(), []) };
        nodes.AddRange(types.Select(t => Type(t, module)));
        return (nodes, types.Select(t => Edge(EdgeType.Contains, module, t)).ToList());
    }

    [Fact]
    public void Types_using_one_table_are_drawn_together_and_a_table_used_outside_is_marked()
    {
        var (nodes, edges) = Graph("Shop", "A", "B", "C", "D", "E", "F", "G", "H");
        nodes.Add(new(NodeType.Table, "t1", "Orders", new Dictionary<string, string>(), []));
        nodes.Add(new(NodeType.Table, "t2", "Stock", new Dictionary<string, string>(), []));
        foreach (var type in new[] { "A", "B", "C", "D" }) edges.Add(Edge(EdgeType.Writes, type, "t1"));
        foreach (var type in new[] { "E", "F", "G", "H" }) edges.Add(Edge(EdgeType.Writes, type, "t2"));
        edges.Add(Edge(EdgeType.Reads, "E", "t1"));

        var seams = Seams.Find(nodes, edges);

        Assert.True(seams.UsesTables);
        Assert.Equal(["A,B,C,D", "E,F,G,H"], seams.Groups.Select(g => string.Join(',', g.MainTypes.Order())).Order());
        var orders = seams.Groups.Single(g => g.Tables.Contains("Orders"));
        Assert.Equal(["Orders"], orders.SharedTables);
    }

    [Fact]
    public void A_test_module_is_left_out()
    {
        var (nodes, edges) = Graph("Shop.Tests", "A", "B", "C", "D");
        foreach (var (from, to) in new[] { ("A", "B"), ("B", "C"), ("C", "D") }) edges.Add(Edge(EdgeType.Calls, from, to));

        var seams = Seams.Find(nodes, edges);

        Assert.Equal(0, seams.Types);
        Assert.Empty(seams.Groups);
        Assert.Equal(["Shop.Tests"], seams.TestModules);
    }

    [Fact]
    public void The_same_graph_gives_the_same_seams_in_whatever_order_it_is_given()
    {
        var (nodes, edges) = Graph("Big", [.. Enumerable.Range(0, 300).Select(i => $"T{i:000}")]);
        var random = new Random(7);
        for (var i = 0; i < 900; i++)
        {
            var from = random.Next(300);
            edges.Add(Edge(EdgeType.References, $"T{from:000}", $"T{(from / 30 * 30) + random.Next(30):000}"));
        }

        var first = System.Text.Json.JsonSerializer.Serialize(Seams.Find(nodes, edges));
        nodes.Reverse();
        edges.Reverse();

        Assert.Equal(first, System.Text.Json.JsonSerializer.Serialize(Seams.Find(nodes, edges)));
    }
}
