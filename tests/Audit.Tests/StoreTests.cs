using Audit.Schema;
using Audit.Store;
using Audit.Store.Sqlite;

namespace Audit.Tests;

public class StoreTests
{
    static readonly ScanInfo Info = new("root", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), "0.1.0", "1.0");

    static Node Type(string id, params Evidence[] evidence) =>
        new(NodeType.Type, id, id, new Dictionary<string, string> { ["loc"] = "1" }, evidence);

    [Fact]
    public async Task Ingest_merges_adapters_prefers_source_and_drops_dangling_edges()
    {
        var binary = new Evidence("a.dll", 0, 0, Confidence.Binary, "N.T");
        var source = new Evidence("Code.cs", 4, 2, Confidence.Source);
        var edge = new Edge(EdgeType.Calls, "t:a", "t:b", [source]);
        await using var store = await SqliteGraphStore.OpenAsync(":memory:");

        var scan = await Ingest.RunAsync(store, Info,
        [
            new AdapterOutput("one", "1", [Type("t:a", binary)], [edge, new Edge(EdgeType.Calls, "t:a", "t:gone", [source])], []),
            new AdapterOutput("two", "1", [Type("t:a", source), Type("t:b")], [edge], []),
        ]);

        var node = (await store.GetNodesAsync(scan).ToListAsync()).First(n => n.Id == "t:a");
        Assert.Equal([source, binary], node.Evidence);
        var stored = Assert.Single(await store.GetEdgesAsync(scan).ToListAsync());
        Assert.Equal(source, Assert.Single(stored.Evidence));
        Assert.Contains("1 edges dropped", Assert.Single(await store.GetDiagnosticsAsync(scan)).Message);
    }

    [Fact]
    public async Task The_latest_scan_is_returned_and_scans_stay_apart()
    {
        await using var store = await SqliteGraphStore.OpenAsync(":memory:");
        var first = await store.BeginScanAsync(Info);
        await store.AddNodesAsync(first, [Type("t:a")]);
        var second = await store.BeginScanAsync(Info);

        Assert.Equal(second, (await store.GetScanAsync())!.Id);
        Assert.Equal(Info, (await store.GetScanAsync(first))!.Info);
        Assert.Empty(await store.GetNodesAsync(second).ToListAsync());
    }

    [Fact]
    public async Task Removing_a_node_type_removes_its_edges_and_evidence()
    {
        var at = new Evidence("Code.cs", 1, 1, Confidence.Source);
        await using var store = await SqliteGraphStore.OpenAsync(":memory:");
        var scan = await store.BeginScanAsync(Info);
        var finding = new Node(NodeType.Finding, "n:1", "f", new Dictionary<string, string>(), [at]);
        var link = new Edge(EdgeType.Affects, "n:1", "t:a", [at]);
        await store.AddNodesAsync(scan, [Type("t:a", at), finding]);
        await store.AddEdgesAsync(scan, [link]);

        await store.RemoveNodesAsync(scan, NodeType.Finding);
        await store.AddNodesAsync(scan, [finding]);
        await store.AddEdgesAsync(scan, [link]);

        Assert.Single((await store.GetNodesAsync(scan, NodeType.Finding).SingleAsync()).Evidence);
        Assert.Single((await store.GetEdgesAsync(scan).SingleAsync()).Evidence);
    }
}
