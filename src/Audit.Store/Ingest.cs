using System.Globalization;
using Audit.Schema;

namespace Audit.Store;

/// <summary>Merges adapter output into one graph and writes it to the store.</summary>
public static class Ingest
{
    public static async Task<ScanId> RunAsync(
        IGraphStore store, ScanInfo info, IReadOnlyList<AdapterOutput> outputs, CancellationToken ct = default)
    {
        var nodes = outputs.SelectMany(o => o.Nodes)
            .GroupBy(n => n.Id)
            .Select(g =>
            {
                // The best evidence wins, so source is preferred over binary.
                var ranked = g.OrderBy(n => n.Evidence.Count == 0 ? Confidence.Inferred : n.Evidence.Min(e => e.Confidence)).ToList();
                var props = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (var pair in ranked.SelectMany(n => n.Props)) props.TryAdd(pair.Key, pair.Value);
                return ranked[0] with { Props = props, Evidence = Merge(g.SelectMany(n => n.Evidence)) };
            })
            .OrderBy(n => n.Id, StringComparer.Ordinal)
            .ToList();

        var ids = nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var diagnostics = outputs.SelectMany(o => o.Diagnostics).ToList();
        var edges = new List<Edge>();
        var dangling = 0;

        // References are resolved only now, because an edge may name a node from a later file.
        foreach (var group in outputs.SelectMany(o => o.Edges).GroupBy(e => e.Key).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var edge = group.First();
            if (ids.Contains(edge.From) && ids.Contains(edge.To))
                edges.Add(edge with { Evidence = Merge(group.SelectMany(e => e.Evidence)) });
            else
                dangling++;
        }

        if (dangling > 0)
            diagnostics.Add(new Diagnostic("info", "ingest", $"{dangling} edges dropped: they name a node no adapter emitted."));

        var scan = await store.BeginScanAsync(info, ct);
        await store.AddNodesAsync(scan, nodes, ct);
        await store.AddEdgesAsync(scan, edges, ct);
        await store.AddDiagnosticsAsync(scan, diagnostics, ct);
        return scan;
    }

    // Evidence from a binary names its line inside Member, so numbers there must sort as numbers.
    static readonly StringComparer MemberOrder = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering);

    static List<Evidence> Merge(IEnumerable<Evidence> evidence) => evidence
        .Distinct()
        .OrderBy(e => e.Confidence).ThenBy(e => e.File, StringComparer.Ordinal).ThenBy(e => e.Line).ThenBy(e => e.Column).ThenBy(e => e.Member, MemberOrder)
        .ToList();
}
