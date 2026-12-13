using System.Text.RegularExpressions;
using Audit.Schema;

namespace Audit.Analyzers;

/// <summary>
/// Candidate seams: groups of types that refer to each other more than to the rest, found on references between
/// the estate's own types, and on shared tables where the graph holds them. The same graph gives the same answer.
/// </summary>
public static partial class Seams
{
    /// <summary>Smaller groups say little, and more than this are not read.</summary>
    const int SmallestGroup = 4, MostGroups = 20;

    /// <summary>Other visiting orders tried, to say how far a group depends on the order.</summary>
    const int Orders = 4;

    /// <summary>Starting points for the sampled betweenness, which in full takes too long on a large estate.</summary>
    const int Pivots = 200;

    [GeneratedRegex(@"(^|\.)(Unit|Integration)?Tests?$|[a-z]Tests$", RegexOptions.CultureInvariant)]
    private static partial Regex TestName();

    public static SeamAnalysis Find(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges)
    {
        var graph = new ModuleGraph(nodes, edges);
        var byId = nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var tests = TestModules(nodes, edges, graph);

        // Nested types count as the type that holds them.
        var outer = new Dictionary<string, string>(StringComparer.Ordinal);
        string Outer(string id) => outer.TryGetValue(id, out var found) ? found : outer[id] = graph.OutermostType(id);

        var types = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in nodes.Where(n => n.Type == NodeType.Type))
            if (Outer(node.Id) == node.Id && graph.Of(node.Id) is { } module && !tests.Contains(module)) types.Add(node.Id);

        // How often one type refers to another: each different call, base and reference counts once.
        var seen = new HashSet<(EdgeType, string, string)>();
        var weights = new Dictionary<(string From, string To), int>();
        var tableUsers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            if (edge.Type is EdgeType.References or EdgeType.Calls or EdgeType.Inherits or EdgeType.Implements)
            {
                if (!byId.ContainsKey(edge.From) || !byId.ContainsKey(edge.To) || !seen.Add((edge.Type, edge.From, edge.To))) continue;
                var (from, to) = (Outer(edge.From), Outer(edge.To));
                if (from != to && types.Contains(from) && types.Contains(to))
                    weights[(from, to)] = weights.GetValueOrDefault((from, to)) + 1;
            }
            else if (edge.Type is EdgeType.Reads or EdgeType.Writes && byId.GetValueOrDefault(edge.To)?.Type == NodeType.Table)
            {
                var from = Outer(edge.From);
                if (!types.Contains(from)) continue;
                if (!tableUsers.TryGetValue(edge.To, out var users)) tableUsers[edge.To] = users = new(StringComparer.Ordinal);
                users.Add(from);
            }
        }

        // What nearly everything uses would pull unrelated types into one group, so it is set aside and listed.
        var usedBy = weights.Keys.GroupBy(k => k.To).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var widely = Math.Max(8, types.Count / 100);
        var hubs = usedBy.Where(u => u.Value >= widely).OrderByDescending(u => u.Value).ThenBy(u => byId[u.Key].Name, StringComparer.Ordinal)
            .Take(Math.Clamp(types.Count / 50, 1, 50)).Select(u => u.Key)
            .Concat(tableUsers.Where(t => t.Value.Count >= widely).Select(t => t.Key))
            .ToHashSet(StringComparer.Ordinal);

        // Types and tables are both points of the graph, so that using the same table draws types together.
        var links = new Dictionary<(string, string), double>();
        void Link(string a, string b, double weight)
        {
            if (hubs.Contains(a) || hubs.Contains(b)) return;
            var key = string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);
            links[key] = links.GetValueOrDefault(key) + weight;
        }

        foreach (var ((from, to), weight) in weights) Link(from, to, weight);
        foreach (var (table, users) in tableUsers)
            foreach (var user in users) Link(user, table, 1);

        var names = links.Keys.SelectMany(k => new[] { k.Item1, k.Item2 }).Distinct()
            .OrderBy(id => byId[id].Name, StringComparer.Ordinal).ThenBy(id => id, StringComparer.Ordinal).ToList();
        var index = names.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i, StringComparer.Ordinal);
        var adjacency = names.Select(_ => new Dictionary<int, double>()).ToArray();
        foreach (var ((a, b), weight) in links.OrderBy(l => index[l.Key.Item1]).ThenBy(l => index[l.Key.Item2]))
        {
            adjacency[index[a]][index[b]] = weight;
            adjacency[index[b]][index[a]] = weight;
        }

        var group = adjacency.Length == 0 ? [] : Louvain.Groups(adjacency);
        var others = Enumerable.Range(1, adjacency.Length == 0 ? 0 : Orders)
            .Select(seed => Louvain.Groups(adjacency, new Random(seed))).ToList();

        bool IsType(int i) => types.Contains(names[i]);
        var found = Enumerable.Range(0, names.Count).GroupBy(i => group[i])
            .Select(g => (Members: g.Where(IsType).ToList(), Tables: g.Where(i => !IsType(i)).ToList(), Label: g.Key))
            .Where(g => g.Members.Count >= SmallestGroup)
            .OrderByDescending(g => g.Members.Count).ThenBy(g => g.Members[0])
            .ToList();

        var numberOf = found.Take(MostGroups).Select((g, i) => (g.Label, Number: i + 1)).ToDictionary(x => x.Label, x => x.Number);
        var groups = found.Take(MostGroups).Select((g, i) =>
        {
            var inside = 0d;
            var across = 0d;
            foreach (var member in g.Members)
                foreach (var (other, weight) in adjacency[member])
                    if (!IsType(other)) continue;
                    else if (group[other] == g.Label) inside += weight;
                    else across += weight;

            var modules = g.Members.GroupBy(m => graph.Node(graph.Of(names[m])!).Name)
                .OrderByDescending(m => m.Count()).ThenBy(m => m.Key, StringComparer.Ordinal)
                .Select(m => $"{m.Key} ({m.Count()})").ToList();
            var main = g.Members.OrderByDescending(m => adjacency[m].Values.Sum()).ThenBy(m => m).Take(8)
                .Select(m => byId[names[m]].Name).ToList();
            var tables = g.Tables.Select(t => byId[names[t]].Name).Order(StringComparer.Ordinal).ToList();
            var shared = g.Tables.Where(t => tableUsers[names[t]].Any(u => !index.TryGetValue(u, out var at) || group[at] != g.Label))
                .Select(t => byId[names[t]].Name).Order(StringComparer.Ordinal).ToList();

            return new SeamGroup(i + 1, g.Members.Count, modules, main, (int)(inside / 2), (int)across,
                Held(g.Members, others), tables, shared, g.Members.Select(m => names[m]).ToList());
        }).ToList();

        var hubList = hubs.Select(id => new SeamHub(byId[id].Name, types.Contains(id) ? usedBy[id] : tableUsers[id].Count, id))
            .OrderByDescending(h => h.UsedBy).ThenBy(h => h.Name, StringComparer.Ordinal).ToList();

        var between = Betweenness(adjacency);
        var connectors = Enumerable.Range(0, names.Count).Where(i => IsType(i) && between[i] > 0)
            .Select(i => (Type: i, Score: between[i], Groups: adjacency[i].Keys.Append(i)
                .Select(n => numberOf.GetValueOrDefault(group[n])).Where(n => n > 0).Distinct().Count()))
            .Where(c => c.Groups > 1)
            .OrderByDescending(c => c.Score).ThenBy(c => c.Type).Take(10)
            .Select(c => new SeamConnector(byId[names[c.Type]].Name, graph.Node(graph.Of(names[c.Type])!).Name, c.Groups))
            .ToList();

        return new SeamAnalysis(types.Count, groups.Sum(g => g.Types), groups, found.Count - groups.Count, hubList, connectors,
            tableUsers.Count > 0, tests.Select(t => graph.Node(t).Name).Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>Modules that are tests, by name or by the test framework they use. They are no part to split out.</summary>
    static HashSet<string> TestModules(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges, ModuleGraph graph)
    {
        var tests = nodes.Where(n => n.Type == NodeType.Module && TestName().IsMatch(n.Name)).Select(n => n.Id)
            .ToHashSet(StringComparer.Ordinal);

        var frameworks = nodes.Where(n => n.Type is NodeType.Package or NodeType.ExternalApi && IsTestFramework(n.Name))
            .Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var edge in edges.Where(e => e.Type is EdgeType.DependsOn or EdgeType.UsesApi && frameworks.Contains(e.To)))
            if (graph.Of(edge.From) is { } module) tests.Add(module);

        return tests;
    }

    static bool IsTestFramework(string name) =>
        name.StartsWith("xunit", StringComparison.OrdinalIgnoreCase) || name.StartsWith("NUnit", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("MSTest", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Microsoft.VisualStudio.TestTools.", StringComparison.Ordinal);

    static int Held(List<int> members, List<int[]> others)
    {
        var pairs = (long)members.Count * (members.Count - 1) / 2;
        var together = others.Average(other => members.GroupBy(m => other[m]).Sum(g => (long)g.Count() * (g.Count() - 1) / 2));
        return (int)Math.Round(100 * together / pairs);
    }

    /// <summary>Brandes' algorithm, from evenly spaced starting points and ignoring weights.</summary>
    static double[] Betweenness(Dictionary<int, double>[] graph)
    {
        var count = graph.Length;
        var score = new double[count];
        var neighbours = graph.Select(n => n.Keys.Order().ToArray()).ToArray();
        var step = Math.Max(1, count / Pivots);

        var distance = new int[count];
        var paths = new double[count];
        var carried = new double[count];
        var order = new int[count];
        for (var start = 0; start < count; start += step)
        {
            Array.Fill(distance, -1);
            Array.Clear(paths);
            Array.Clear(carried);
            (distance[start], paths[start], order[0]) = (0, 1, start);

            // The order nodes are reached in is also the queue of the search.
            var reached = 1;
            for (var next = 0; next < reached; next++)
            {
                var node = order[next];
                foreach (var other in neighbours[node])
                {
                    if (distance[other] < 0) (distance[other], order[reached++]) = (distance[node] + 1, other);
                    if (distance[other] == distance[node] + 1) paths[other] += paths[node];
                }
            }

            for (var i = reached - 1; i > 0; i--)
            {
                var node = order[i];
                foreach (var before in neighbours[node])
                    if (distance[before] == distance[node] - 1) carried[before] += paths[before] / paths[node] * (1 + carried[node]);
                score[node] += carried[node];
            }
        }

        return score;
    }
}
