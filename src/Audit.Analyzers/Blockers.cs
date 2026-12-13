using System.Globalization;
using Audit.Schema;
using Audit.Store;

namespace Audit.Analyzers;

/// <summary>Matches rules, both blockers and NFR indicators, against the graph. Findings are stored as nodes.</summary>
public static class Blockers
{
    static readonly Version Target = new(10, 0);

    // Evidence from a binary names its line inside Member, so numbers there must sort as numbers.
    static readonly StringComparer MemberOrder = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering);

    sealed record Hit(Rule Rule, string Affected, string Kind, string Matched, IEnumerable<Evidence> Evidence);

    public static (IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges) Match(
        IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges, IReadOnlyList<Rule> rules)
    {
        var graph = new ModuleGraph(nodes, edges);
        var applicable = rules
            .Where(r => r.AppliesTo.TargetAtLeast.Length == 0 || Version.Parse(r.AppliesTo.TargetAtLeast) <= Target)
            .ToList();

        var hits = new List<Hit>();
        var notAssessed = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var rule in applicable)
        {
            if (rule.Match.Absent is { } absent) notAssessed[rule.Id] = Absent(rule, absent, graph, edges, hits);
            else Present(rule, graph, nodes, edges, hits);
        }

        var findings = new List<Node>();
        var links = new List<Edge>();

        // Every rule that was checked is stored, matched or not. It shows that the scan was analyzed.
        var ruleNodes = applicable.OrderBy(r => r.Id, StringComparer.Ordinal)
            .ToDictionary(r => r.Id, r => RuleNode(r, notAssessed.GetValueOrDefault(r.Id)));

        foreach (var group in hits.GroupBy(h => Identity.Fingerprint(h.Rule.Id, h.Affected, h.Kind)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var (rule, affected, _, _, _) = group.First();
            var evidence = group.SelectMany(h => h.Evidence).Distinct()
                .OrderBy(e => e.Confidence).ThenBy(e => e.File, StringComparer.Ordinal).ThenBy(e => e.Line).ThenBy(e => e.Column).ThenBy(e => e.Member, MemberOrder)
                .ToList();

            var finding = new Node(NodeType.Finding, Identity.NodeId(NodeType.Finding, group.Key), rule.Title, new Dictionary<string, string>
            {
                ["fingerprint"] = group.Key,
                ["ruleId"] = rule.Id,
                ["match"] = string.Join(", ", group.Select(h => h.Matched).Where(m => m.Length > 0).Distinct().Order(StringComparer.Ordinal)),
            }, evidence);
            findings.Add(finding);
            links.Add(new Edge(EdgeType.Violates, finding.Id, ruleNodes[rule.Id].Id, []));
            links.Add(new Edge(EdgeType.Affects, finding.Id, affected, []));
        }

        return ([.. ruleNodes.Values, .. findings], links);
    }

    static void Present(Rule rule, ModuleGraph graph, IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges, List<Hit> hits)
    {
        var match = rule.Match;
        bool InScope(string id) => rule.Scope != Rule.Web || graph.Hosted.Contains(graph.Of(id) ?? "");

        var excused = match.UnlessUses is not { } unless ? new HashSet<string>(StringComparer.Ordinal) : edges
            .Where(e => e.Type is EdgeType.UsesApi or EdgeType.Inherits or EdgeType.Implements)
            .Where(e => graph.Node(e.To) is { Type: NodeType.ExternalApi } api
                && Names(api) is var (names, unresolved, written) && names.Any(n => unless.Any(p => Matches(p, n, unresolved && n != written))))
            .Select(e => e.From)
            .ToHashSet(StringComparer.Ordinal);

        if (match.UnlessClientOnly is { } client) excused.UnionWith(ContractsOfClients(client, graph, nodes, edges));

        if (match.TargetFramework is { } frameworks)
        {
            foreach (var module in nodes.Where(n => n.Type == NodeType.Module && InScope(n.Id)))
            {
                var framework = module.Props.GetValueOrDefault(Props.TargetFramework, "");
                if (frameworks.Any(f => framework.StartsWith(f, StringComparison.OrdinalIgnoreCase)))
                    hits.Add(new Hit(rule, module.Id, "targetFramework", framework, module.Evidence));
            }
        }

        foreach (var edge in edges)
        {
            if (edge.Type == EdgeType.Has && match.Construct is { } constructs)
            {
                var construct = graph.Node(edge.To).Name;
                if (constructs.Contains(construct, StringComparer.Ordinal) && InScope(edge.From))
                    hits.Add(new Hit(rule, edge.From, "construct", "", edge.Evidence));
                continue;
            }

            if (edge.Type is not (EdgeType.UsesApi or EdgeType.Inherits or EdgeType.Implements)) continue;
            var api = graph.Node(edge.To);
            if (api.Type != NodeType.ExternalApi || !InScope(edge.From) || excused.Contains(edge.From)) continue;

            var (names, unresolved, written) = Names(api);
            foreach (var (wanted, kind) in new[] { (match.UsesApi, "usesApi"), (edge.Type == EdgeType.UsesApi ? null : match.Inherits, "inherits") })
            {
                if (wanted is null) continue;
                var found = names.FirstOrDefault(n => wanted.Any(p => Matches(p, n, unresolved && n != written))
                    && match.Except?.Any(p => Matches(p, n, guessed: false)) != true);
                if (found is null) continue;

                // A name-only match is never reported with more confidence than it has.
                var affected = rule.Per == "type" ? graph.OutermostType(edge.From) : edge.From;
                hits.Add(new Hit(rule, affected, kind, found,
                    unresolved ? edge.Evidence.Select(e => e with { Confidence = Confidence.Inferred }) : edge.Evidence));
            }
        }

        if (match.ConfigElement is not { } elements) return;
        foreach (var setting in nodes.Where(n => n.Type == NodeType.Setting && InScope(n.Id)))
        {
            foreach (var wanted in elements)
            {
                if (!string.Equals(setting.Props.GetValueOrDefault(Props.Element), wanted.Element, StringComparison.OrdinalIgnoreCase)) continue;
                if (wanted.Secret && setting.Props.GetValueOrDefault(Props.ContainsSecret) != "true") continue;
                if (wanted.Attribute is { } attribute
                    && !wanted.Values!.Contains(setting.Props.GetValueOrDefault(attribute, ""), StringComparer.OrdinalIgnoreCase)) continue;

                var found = wanted.Attribute is { } a ? $"{a}={setting.Props[a]}" : "";
                hits.Add(new Hit(rule, setting.Id, "configElement", found, setting.Evidence));
            }
        }
    }

    /// <summary>What uses APIs in modules that only call services, and is not implemented there.</summary>
    static IEnumerable<string> ContractsOfClients(ClientOnly client, ModuleGraph graph, IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges)
    {
        var references = edges.Where(e => e.Type is EdgeType.UsesApi or EdgeType.Inherits or EdgeType.Implements).ToList();

        HashSet<string> ModulesUsing(List<string> apis) => references
            .Where(e => graph.Node(e.To) is { Type: NodeType.ExternalApi } api
                && Names(api) is var (names, unresolved, written) && names.Any(n => apis.Any(p => Matches(p, n, unresolved && n != written))))
            .Select(e => graph.Of(e.From) ?? "")
            .ToHashSet(StringComparer.Ordinal);

        var clients = ModulesUsing(client.Calls);
        clients.ExceptWith(ModulesUsing(client.Hosts));
        clients.ExceptWith(edges.Where(e => e.Type is EdgeType.Exposes or EdgeType.Contains
                && graph.Node(e.To) is { Type: NodeType.Endpoint } endpoint && endpoint.Props.GetValueOrDefault(Props.Protocol) == "wcf")
            .Select(e => graph.Of(e.From) ?? ""));
        clients.ExceptWith(nodes.Where(n => n.Type == NodeType.Setting
                && n.Props.GetValueOrDefault(Props.Element) == "system.serviceModel/services/service")
            .Select(n => graph.Of(n.Id) ?? ""));

        var implemented = edges.Where(e => e.Type is EdgeType.Implements or EdgeType.Inherits)
            .Select(e => (e.To, graph.Of(e.From) ?? ""))
            .ToHashSet();

        return references.Select(e => e.From)
            .Where(from => graph.Of(from) is { } module && clients.Contains(module) && !implemented.Contains((from, module)));
    }

    /// <returns>The modules an absence says nothing about, because not all of their code was read.</returns>
    static List<string> Absent(Rule rule, Absence absent, ModuleGraph graph, IReadOnlyList<Edge> edges, List<Hit> hits)
    {
        var skipped = new List<string>();
        foreach (var id in graph.Entry.Order(StringComparer.Ordinal))
        {
            var closure = graph.Closure(id);
            var present = edges.Any(e =>
            {
                if (e.Type is not (EdgeType.UsesApi or EdgeType.Inherits or EdgeType.Implements or EdgeType.DependsOn)) return false;
                if (!closure.Contains(graph.Of(e.From) ?? "")) return false;
                var to = graph.Node(e.To);
                if (to.Type == NodeType.Package) return absent.Package.Contains(to.Name, StringComparer.OrdinalIgnoreCase);

                // Here a doubtful name counts as present: better to miss than to report what is there.
                return to.Type == NodeType.ExternalApi && Names(to).Names.Any(n => absent.Api.Any(p => Matches(p, n, guessed: false)));
            });
            if (present) continue;

            var module = graph.Node(id);
            if (closure.Any(m => graph.Node(m).Props.GetValueOrDefault(Props.Analysis) == "partial")) skipped.Add(module.Name);
            else hits.Add(new Hit(rule, id, "absent", "", module.Evidence));
        }

        return skipped;
    }

    /// <returns>The names a reference may stand for, and for an unresolved one the name as the code writes it.</returns>
    static (string[] Names, bool Unresolved, string? Written) Names(Node api) =>
        api.Props.GetValueOrDefault(Props.Unresolved) == "true"
            ? (api.Props.GetValueOrDefault(Props.Candidates, "").Split(';'), true, api.Name)
            : ([api.Props.GetValueOrDefault(Props.QualifiedName, api.Name)], false, null);

    // A name guessed from a using directive could belong to any namespace the file imports, so a prefix
    // proves nothing. A namespace that the code itself writes out is not a guess.
    static bool Matches(string pattern, string name, bool guessed) =>
        pattern.EndsWith(".*", StringComparison.Ordinal)
            ? !guessed && name.AsSpan().StartsWith(pattern.AsSpan(0, pattern.Length - 1), StringComparison.Ordinal)
            : string.Equals(pattern, name, StringComparison.Ordinal);

    static Node RuleNode(Rule rule, List<string>? notAssessed)
    {
        var props = new Dictionary<string, string>
        {
            ["version"] = rule.Version.ToString(),
            ["family"] = rule.Family,
            ["category"] = rule.Category,
            ["title"] = rule.Title,
            ["severity"] = rule.Severity.ToString(),
            ["effort"] = rule.Effort,
            ["remediation"] = rule.Remediation,
            ["pack"] = rule.Pack,
        };
        if (notAssessed is { Count: > 0 }) props["notAssessed"] = string.Join(", ", notAssessed.Order(StringComparer.Ordinal));
        return new Node(NodeType.Rule, Identity.NodeId(NodeType.Rule, rule.Id), rule.Id, props, []);
    }

    public static async Task<int> RunAsync(IGraphStore store, ScanId scan, IReadOnlyList<Rule> rules, CancellationToken ct = default)
    {
        await store.RemoveNodesAsync(scan, NodeType.Finding, ct);
        await store.RemoveNodesAsync(scan, NodeType.Rule, ct);

        var nodes = await store.GetNodesAsync(scan, ct: ct).ToListAsync(ct);
        var edges = await store.GetEdgesAsync(scan, ct: ct).ToListAsync(ct);
        var (added, links) = Match(nodes, edges, rules);

        await store.AddNodesAsync(scan, added, ct);
        await store.AddEdgesAsync(scan, links, ct);
        return added.Count(n => n.Type == NodeType.Finding);
    }
}
