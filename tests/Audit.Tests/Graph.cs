using Audit.Analyzers;
using Audit.Schema;

namespace Audit.Tests;

/// <summary>One module holding one type, built up by hand.</summary>
sealed class Graph
{
    readonly List<Node> _nodes = [];
    readonly List<Edge> _edges = [];

    readonly IReadOnlyList<Rule> _rules;

    public Graph(IReadOnlyList<Rule> rules, string module = "App")
    {
        _rules = rules;
        Add(NodeType.Module, "m:1", module);
        Add(NodeType.Type, "t:1", "Shop.A");
        _edges.Add(new Edge(EdgeType.Contains, "m:1", "t:1", []));
    }

    static Evidence At(int line) => new("Code.cs", line, 1, Confidence.Source);

    string Add(NodeType type, string id, string name, params (string, string)[] props)
    {
        if (_nodes.All(n => n.Id != id))
            _nodes.Add(new Node(type, id, name, props.ToDictionary(p => p.Item1, p => p.Item2), [At(1)]));
        return id;
    }

    Graph Link(EdgeType type, string to, params int[] lines)
    {
        _edges.Add(new Edge(type, "t:1", to, [.. (lines.Length == 0 ? [3] : lines).Select(At)]));
        return this;
    }

    public Graph Web()
    {
        _edges.Add(new Edge(EdgeType.Exposes, "t:1", Add(NodeType.Endpoint, "endpoint:1", "Cart.aspx"), []));
        return this;
    }

    public Graph Uses(string api, params int[] lines) =>
        Link(EdgeType.UsesApi, Add(NodeType.ExternalApi, "x:" + api, api, (Props.QualifiedName, api)), lines);

    public Graph Inherits(string api, params int[] lines) =>
        Link(EdgeType.Inherits, Add(NodeType.ExternalApi, "x:" + api, api, (Props.QualifiedName, api)), lines);

    public Graph Unresolved(EdgeType edge, params string[] candidates) =>
        Link(edge, Add(NodeType.ExternalApi, "x:?", candidates[0], (Props.Unresolved, "true"), (Props.Candidates, string.Join(';', candidates))));

    public Graph Has(string construct) => Link(EdgeType.Has, Add(NodeType.Construct, "c:" + construct, construct));

    public Graph Setting(string element, params (string, string)[] values)
    {
        Add(NodeType.Setting, "s:1", element, [(Props.Element, element), .. values]);
        _edges.Add(new Edge(EdgeType.Contains, "m:1", "s:1", []));
        return this;
    }

    public Graph Package(string name)
    {
        _edges.Add(new Edge(EdgeType.DependsOn, "m:1", Add(NodeType.Package, "p:1", name), []));
        return this;
    }

    public Graph Framework(string framework)
    {
        ((Dictionary<string, string>)_nodes[0].Props)[Props.TargetFramework] = framework;
        return this;
    }

    /// <summary>A use of an API from a method of a type nested in the type.</summary>
    public Graph UsesFromNested(string method, string api)
    {
        Add(NodeType.Type, "t:2", "Shop.A.Inner");
        Add(NodeType.Method, "f:" + method, method);
        _edges.Add(new Edge(EdgeType.Contains, "t:1", "t:2", []));
        _edges.Add(new Edge(EdgeType.Contains, "t:2", "f:" + method, []));
        Add(NodeType.ExternalApi, "x:" + api, api, (Props.QualifiedName, api));
        _edges.Add(new Edge(EdgeType.UsesApi, "f:" + method, "x:" + api, [At(5)]));
        return this;
    }

    public Graph Partial()
    {
        ((Dictionary<string, string>)_nodes[0].Props)[Props.Analysis] = "partial";
        return this;
    }

    public (IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges) Match() => Blockers.Match(_nodes, _edges, _rules);

    public List<Node> Findings(string rule) =>
        Match().Nodes.Where(n => n.Type == NodeType.Finding && n.Props["ruleId"] == rule).ToList();
}
