using Audit.Schema;

namespace Audit.Analyzers;

/// <summary>Which module each node belongs to, and which modules run in a web or service process.</summary>
sealed class ModuleGraph
{
    readonly Dictionary<string, Node> _nodes;
    readonly Dictionary<string, string> _parents = new(StringComparer.Ordinal);
    readonly ILookup<string, string> _dependencies;

    public HashSet<string> Entry { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Hosted { get; } = new(StringComparer.Ordinal);

    public ModuleGraph(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges)
    {
        _nodes = nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        foreach (var edge in edges.Where(e => e.Type == EdgeType.Contains)) _parents[edge.To] = edge.From;
        _dependencies = edges.Where(e => e.Type == EdgeType.DependsOn && IsModule(e.From) && IsModule(e.To))
            .ToLookup(e => e.From, e => e.To, StringComparer.Ordinal);

        // An endpoint, or ASP.NET configuration, marks a module that runs as a web application or service.
        var entries = edges.Where(e => e.Type == EdgeType.Exposes).Select(e => e.From)
            .Concat(edges.Where(e => e.Type == EdgeType.Contains && Is(e.To, NodeType.Endpoint)).Select(e => e.From))
            .Concat(nodes.Where(n => n.Type == NodeType.Setting
                && n.Props.GetValueOrDefault(Props.Element, "").StartsWith("system.web/", StringComparison.Ordinal)).Select(n => n.Id));
        foreach (var id in entries)
            if (Of(id) is { } module) Entry.Add(module);

        foreach (var module in Entry) Hosted.UnionWith(Closure(module));
    }

    bool Is(string id, NodeType type) => _nodes.TryGetValue(id, out var node) && node.Type == type;
    bool IsModule(string id) => Is(id, NodeType.Module);

    public Node Node(string id) => _nodes[id];

    /// <summary>The modules a module depends on directly.</summary>
    public IEnumerable<string> Dependencies(string module) =>
        _dependencies[module].Where(d => d != module).Distinct().Order(StringComparer.Ordinal);

    /// <summary>The module that contains a node, or null.</summary>
    public string? Of(string id)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (seen.Add(id))
        {
            if (IsModule(id)) return id;
            if (!_parents.TryGetValue(id, out var parent)) break;
            id = parent;
        }

        return null;
    }

    /// <summary>The outermost type that holds a node, or the node itself where none does.</summary>
    public string OutermostType(string id)
    {
        var found = id;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (seen.Add(id) && !IsModule(id))
        {
            if (Is(id, NodeType.Type)) found = id;
            if (!_parents.TryGetValue(id, out var parent)) break;
            id = parent;
        }

        return found;
    }

    /// <summary>A module and every module it depends on, directly or not.</summary>
    public HashSet<string> Closure(string module)
    {
        var closure = new HashSet<string>(StringComparer.Ordinal) { module };
        var pending = new Stack<string>([module]);
        while (pending.TryPop(out var next))
            foreach (var dependency in _dependencies[next])
                if (closure.Add(dependency)) pending.Push(dependency);
        return closure;
    }
}
