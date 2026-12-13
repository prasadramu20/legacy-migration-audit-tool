using System.Globalization;
using System.Text.Json;
using Audit.Schema;
using Audit.Store;

namespace Audit.Analyzers;

/// <summary>
/// Metrics, cycles, migration waves and scores per module. Each result is an Assessment node that
/// AFFECTS its module; one more, for the estate, records how the scores were made.
/// </summary>
public static class Assessment
{
    public const string Estate = "estate";

    sealed class Result
    {
        public required Node Module;
        public double? Loc, Complexity, Covered, Effort, Risk;
        public int Methods, FanIn, FanOut, Blockers, Points, Wave, Cycle;
    }

    /// <param name="nodes">The graph with its findings, so that blockers can be counted.</param>
    public static (IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges) Assess(
        IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges, ScoringOptions options,
        IReadOnlyDictionary<string, (int Covered, int Total)> coverage, IReadOnlyList<string> notes)
    {
        var graph = new ModuleGraph(nodes, edges);
        var results = nodes.Where(n => n.Type == NodeType.Module).ToDictionary(n => n.Id, n => new Result { Module = n }, StringComparer.Ordinal);

        var complexity = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var method in nodes.Where(n => n.Type == NodeType.Method))
        {
            if (!int.TryParse(method.Props.GetValueOrDefault(Props.Complexity), out var value) || graph.Of(method.Id) is not { } module) continue;
            if (!complexity.TryGetValue(module, out var list)) complexity[module] = list = [];
            list.Add(value);
        }

        foreach (var (id, result) in results)
        {
            if (int.TryParse(result.Module.Props.GetValueOrDefault(Props.Loc), out var loc)) result.Loc = loc;
            if (complexity.TryGetValue(id, out var values)) (result.Methods, result.Complexity) = (values.Count, values.Average());
            if (coverage.TryGetValue(result.Module.Name, out var lines)) result.Covered = (double)lines.Covered / lines.Total;

            foreach (var dependency in graph.Dependencies(id))
            {
                result.FanOut++;
                results[dependency].FanIn++;
            }
        }

        // Only migration blockers count. NFR findings never change a band or a wave.
        var byId = nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var links = edges.Where(e => e.Type is EdgeType.Violates or EdgeType.Affects).ToLookup(e => (e.From, e.Type), e => e.To);
        foreach (var finding in nodes.Where(n => n.Type == NodeType.Finding))
        {
            var rule = byId[links[(finding.Id, EdgeType.Violates)].Single()];
            if (rule.Props["family"] != Rule.Blocker) continue;
            if (graph.Of(links[(finding.Id, EdgeType.Affects)].Single()) is not { } module) continue;

            results[module].Blockers++;
            results[module].Points += Enum.Parse<Severity>(rule.Props["severity"]) switch
            {
                Severity.Blocker => 8,
                Severity.High => 4,
                Severity.Medium => 2,
                _ => 1,
            };
        }

        var limits = options.Thresholds;
        foreach (var result in results.Values)
        {
            double? size = result.Loc / limits.Loc;
            double? complex = (result.Complexity - 1) / (limits.Complexity - 1);
            var blockers = result.Points / limits.BlockerPoints;
            var coupling = (result.FanIn + result.FanOut) / limits.Coupling;

            result.Effort = ScoringOptions.Score(
                (options.Effort.Size, size), (options.Effort.Complexity, complex), (options.Effort.Blockers, blockers));
            result.Risk = ScoringOptions.Score(
                (options.Risk.Blockers, blockers), (options.Risk.Coupling, coupling),
                (options.Risk.Complexity, complex), (options.Risk.Coverage, 1 - result.Covered));
        }

        // Modules in a cycle move together. A unit is one wave after the latest unit it depends on.
        var cycles = 0;
        var names = results.Keys.OrderBy(id => results[id].Module.Name, StringComparer.Ordinal).ThenBy(id => id, StringComparer.Ordinal);
        foreach (var component in Cycles.Components(names, graph.Dependencies))
        {
            var members = component.ToHashSet(StringComparer.Ordinal);
            var wave = 1 + component.SelectMany(graph.Dependencies).Where(d => !members.Contains(d))
                .Select(d => results[d].Wave).DefaultIfEmpty(0).Max();
            var cycle = component.Count > 1 ? ++cycles : 0;
            foreach (var id in component) (results[id].Wave, results[id].Cycle) = (wave, cycle);
        }

        var added = new List<Node>();
        var affects = new List<Edge>();
        foreach (var (id, r) in results.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            var unknown = new List<string>();
            if (r.Loc is null) unknown.Add("size");
            if (r.Complexity is null) unknown.Add("complexity");
            if (r.Covered is null) unknown.Add("coverage");
            if (r.Module.Props.GetValueOrDefault(Props.Analysis) == "partial") unknown.Add("part of the code");

            var props = new Dictionary<string, string>
            {
                ["wave"] = Text(r.Wave),
                ["cycle"] = Text(r.Cycle),
                ["methods"] = Text(r.Methods),
                ["fanIn"] = Text(r.FanIn),
                ["fanOut"] = Text(r.FanOut),
                ["blockers"] = Text(r.Blockers),
                ["blockerPoints"] = Text(r.Points),
                ["effortBand"] = options.Band(r.Effort),
                ["riskBand"] = options.Band(r.Risk),
                ["unknown"] = string.Join(", ", unknown),
            };
            if (r.Complexity is { } c) props["complexity"] = c.ToString("0.0", CultureInfo.InvariantCulture);
            if (r.Covered is { } covered) props["coverage"] = (covered * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
            if (r.Effort is { } effort) props["effort"] = effort.ToString("0.00", CultureInfo.InvariantCulture);
            if (r.Risk is { } risk) props["risk"] = risk.ToString("0.00", CultureInfo.InvariantCulture);

            var node = new Node(NodeType.Assessment, Identity.NodeId(NodeType.Assessment, id), r.Module.Name, props, []);
            added.Add(node);
            affects.Add(new Edge(EdgeType.Affects, node.Id, id, []));
        }

        var unmatched = coverage.Keys.Where(k => !results.Values.Any(r => r.Module.Name.Equals(k, StringComparison.OrdinalIgnoreCase)))
            .Order(StringComparer.Ordinal).ToList();
        var all = notes.ToList();
        if (unmatched.Count > 0) all.Add($"Coverage packages that match no module: {string.Join(", ", unmatched)}");

        added.Add(new Node(NodeType.Assessment, Identity.NodeId(NodeType.Assessment, Estate), Estate,
            new Dictionary<string, string>
            {
                ["scoring"] = options.Describe(),
                ["notes"] = string.Join('\n', all),
                ["seams"] = JsonSerializer.Serialize(Seams.Find(nodes, edges)),
            }, []));

        return (added, affects);

        static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Run after the rules, whose findings it counts.</summary>
    public static async Task RunAsync(
        IGraphStore store, ScanId scan, ScoringOptions options, IEnumerable<string> coverageFiles, CancellationToken ct = default)
    {
        await store.RemoveNodesAsync(scan, NodeType.Assessment, ct);

        var nodes = await store.GetNodesAsync(scan, ct: ct).ToListAsync(ct);
        var edges = await store.GetEdgesAsync(scan, ct: ct).ToListAsync(ct);
        var (packages, notes) = Coverage.Read(coverageFiles);
        var (added, links) = Assess(nodes, edges, options, packages, notes);

        await store.AddNodesAsync(scan, added, ct);
        await store.AddEdgesAsync(scan, links, ct);
    }
}
