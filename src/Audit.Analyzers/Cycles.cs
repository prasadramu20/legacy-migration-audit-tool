namespace Audit.Analyzers;

/// <summary>Strongly connected components, by Tarjan's algorithm without recursion.</summary>
public static class Cycles
{
    /// <returns>
    /// Every node in exactly one component. A component comes after all those it points to, so for
    /// a dependency graph the order is already dependencies first.
    /// </returns>
    public static IReadOnlyList<IReadOnlyList<string>> Components(
        IEnumerable<string> nodes, Func<string, IEnumerable<string>> next)
    {
        var components = new List<IReadOnlyList<string>>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var low = new Dictionary<string, int>(StringComparer.Ordinal);
        var open = new Stack<string>();
        var isOpen = new HashSet<string>(StringComparer.Ordinal);
        var walk = new Stack<(string Node, IEnumerator<string> Next)>();

        void Enter(string node)
        {
            index[node] = low[node] = index.Count;
            open.Push(node);
            isOpen.Add(node);
            walk.Push((node, next(node).GetEnumerator()));
        }

        foreach (var root in nodes)
        {
            if (index.ContainsKey(root)) continue;
            Enter(root);

            while (walk.TryPeek(out var frame))
            {
                var (node, targets) = frame;
                if (targets.MoveNext())
                {
                    var target = targets.Current;
                    if (!index.ContainsKey(target)) Enter(target);
                    else if (isOpen.Contains(target)) low[node] = Math.Min(low[node], index[target]);
                    continue;
                }

                walk.Pop();
                targets.Dispose();
                if (walk.TryPeek(out var parent)) low[parent.Node] = Math.Min(low[parent.Node], low[node]);
                if (low[node] != index[node]) continue;

                var component = new List<string>();
                string member;
                do
                {
                    member = open.Pop();
                    isOpen.Remove(member);
                    component.Add(member);
                } while (member != node);
                components.Add(component);
            }
        }

        return components;
    }
}
