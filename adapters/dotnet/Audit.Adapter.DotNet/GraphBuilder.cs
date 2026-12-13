using Audit.Schema;

namespace Audit.Adapter.DotNet;

/// <summary>Collects nodes and edges, adding evidence when one is seen again.</summary>
sealed class GraphBuilder
{
    readonly Dictionary<string, (NodeType Type, string Name, Dictionary<string, string> Props, HashSet<Evidence> Evidence)> _nodes = new(StringComparer.Ordinal);
    readonly Dictionary<(EdgeType Type, string From, string To), HashSet<Evidence>> _edges = [];

    public static string ModuleId(string key) => Identity.NodeId(NodeType.Module, key);

    /// <summary>The names of the packages and libraries a module depends on.</summary>
    public IEnumerable<string> Packages(string moduleId) => _edges.Keys
        .Where(e => e.Type == EdgeType.DependsOn && e.From == moduleId && _nodes.TryGetValue(e.To, out var node) && node.Type == NodeType.Package)
        .Select(e => _nodes[e.To].Name);

    /// <summary>Types and methods the source path found, so the binary path can attach to the same nodes.</summary>
    readonly HashSet<string> _sourceNodes = new(StringComparer.Ordinal);
    readonly Dictionary<(string Type, string Name, int Parameters), List<(string Id, bool Unresolved)>> _sourceMethods = [];

    public void SourceType(string id) => _sourceNodes.Add(id);

    public void SourceMethod(string typeId, string name, int parameters, string id, bool unresolvedParameters)
    {
        _sourceNodes.Add(id);
        if (!_sourceMethods.TryGetValue((typeId, name, parameters), out var list))
            _sourceMethods[(typeId, name, parameters)] = list = [];
        list.Add((id, unresolvedParameters));
    }

    public bool FromSource(string id) => _sourceNodes.Contains(id);

    /// <summary>
    /// The source method a compiled one stands for. When a parameter type did not resolve in source,
    /// its ID differs, so a single method with the same name and parameter count is taken to be it.
    /// </summary>
    public string? SourceMethodFor(string typeId, string name, int parameters, string id)
    {
        if (_sourceNodes.Contains(id)) return id;
        return _sourceMethods.TryGetValue((typeId, name, parameters), out var list) && list is [{ Unresolved: true } only]
            ? only.Id
            : null;
    }

    readonly HashSet<string> _readersAndWriters = new(StringComparer.Ordinal);

    /// <summary>Whether a table use is already recorded against this node.</summary>
    public bool HasData(string id) => _readersAndWriters.Contains(id);

    public bool HasEdge(EdgeType type, string from, string to) => _edges.ContainsKey((type, from, to));

    /// <summary>Records that code has a pattern, as an edge to the one node for that pattern.</summary>
    public void Has(string owner, string construct, Evidence evidence)
    {
        var node = Node(NodeType.Construct, ConstructId(construct), construct, evidence);
        Edge(EdgeType.Has, owner, node, evidence);
    }

    /// <summary>Records the tables and procedures one SQL string names, against the code that holds it.</summary>
    public void Sql(string owner, string text, Evidence evidence)
    {
        foreach (var use in SqlText.Read(text))
            if (use.Kind == SqlText.Kind.Call) Procedure(owner, use.Name, evidence);
            else if (use.Name is null) Has(owner, Constructs.UnknownTable, evidence);
            else
                Named(owner, use.Kind == SqlText.Kind.Read ? EdgeType.Reads : EdgeType.Writes, NodeType.Table, use.Name,
                    use.Prefixed ? evidence with { Confidence = Confidence.Inferred } : evidence);
    }

    /// <param name="name">Null when the code does not show it.</param>
    public void Procedure(string owner, string? name, Evidence evidence)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains(SqlText.Hole)) Has(owner, Constructs.UnknownProcedure, evidence);
        else Named(owner, EdgeType.Calls, NodeType.Procedure, name.Replace("[", "").Replace("]", "").Trim(), evidence);
    }

    // One node per name across the estate, or two modules sharing a table would not be seen to. Case and
    // the default "dbo" schema do not make another table.
    void Named(string owner, EdgeType edge, NodeType type, string name, Evidence evidence)
    {
        if (name.StartsWith("dbo.", StringComparison.OrdinalIgnoreCase)) name = name[4..];
        var node = Node(type, Identity.NodeId(type, name.ToLowerInvariant()), name, evidence);
        Edge(edge, owner, node, evidence);
        if (type == NodeType.Table) _readersAndWriters.Add(owner);
    }

    public static string ConstructId(string construct) => Identity.NodeId(NodeType.Construct, construct);

    /// <summary>Keeps a value already there, so what the source path found is preferred.</summary>
    public void SetIfAbsent(string id, string key, string value)
    {
        if (_nodes.TryGetValue(id, out var node)) node.Props.TryAdd(key, value);
    }

    public void MarkPartial(string moduleId)
    {
        if (_nodes.TryGetValue(moduleId, out var node)) node.Props[Props.Analysis] = "partial";
    }

    /// <summary>A binary holds all the code of its module, whatever source was missing.</summary>
    public void MarkComplete(string moduleId)
    {
        if (_nodes.TryGetValue(moduleId, out var node)) node.Props.Remove(Props.Analysis);
    }

    /// <param name="loc">Null when it cannot be known, as for a binary.</param>
    public string Module(string key, string name, string targetFramework, int? loc, Evidence evidence)
    {
        var id = ModuleId(key);
        var props = new List<(string, string)> { (Props.Language, "dotnet"), (Props.TargetFramework, targetFramework) };
        if (loc is { } lines) props.Add((Props.Loc, lines.ToString()));
        Node(NodeType.Module, id, name, evidence, [.. props]);
        return id;
    }

    public string Node(NodeType type, string id, string name, Evidence evidence, params (string Key, string Value)[] props)
    {
        if (!_nodes.TryGetValue(id, out var node))
            _nodes[id] = node = (type, name, props.ToDictionary(p => p.Key, p => p.Value), []);
        node.Evidence.Add(evidence);
        return id;
    }

    public void Edge(EdgeType type, string from, string to, Evidence evidence)
    {
        if (!_edges.TryGetValue((type, from, to), out var list)) _edges[(type, from, to)] = list = [];
        list.Add(evidence);
    }

    public AdapterOutput Build(string adapter, string version, IReadOnlyList<Diagnostic> diagnostics)
    {
        static List<Evidence> Ordered(IEnumerable<Evidence> evidence) =>
            [.. evidence.OrderBy(e => e.File, StringComparer.Ordinal).ThenBy(e => e.Line).ThenBy(e => e.Column)];

        return new AdapterOutput(adapter, version,
            [.. _nodes.OrderBy(n => n.Key, StringComparer.Ordinal)
                .Select(n => new Node(n.Value.Type, n.Key, n.Value.Name, n.Value.Props, Ordered(n.Value.Evidence)))],
            [.. _edges.OrderBy(e => e.Key.From, StringComparer.Ordinal).ThenBy(e => e.Key.Type).ThenBy(e => e.Key.To, StringComparer.Ordinal)
                .Select(e => new Edge(e.Key.Type, e.Key.From, e.Key.To, Ordered(e.Value)))],
            diagnostics);
    }
}
