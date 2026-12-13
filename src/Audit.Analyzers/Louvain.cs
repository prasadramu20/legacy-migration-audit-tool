namespace Audit.Analyzers;

/// <summary>Louvain community detection on an undirected weighted graph.</summary>
static class Louvain
{
    /// <param name="graph">For each node, its neighbours and the weight of the link; both directions are given.</param>
    /// <param name="shuffle">Visits nodes in another order. Without it the order is that of the graph.</param>
    /// <returns>The group of each node.</returns>
    public static int[] Groups(Dictionary<int, double>[] graph, Random? shuffle = null)
    {
        var membership = Enumerable.Range(0, graph.Length).ToArray();
        var current = graph;
        while (true)
        {
            var community = Move(current, shuffle);
            var renumber = new Dictionary<int, int>();
            foreach (var group in community) renumber.TryAdd(group, renumber.Count);
            if (renumber.Count == current.Length) return membership;
            for (var i = 0; i < membership.Length; i++) membership[i] = renumber[community[membership[i]]];

            var folded = new Dictionary<int, double>[renumber.Count];
            for (var i = 0; i < folded.Length; i++) folded[i] = [];
            for (var a = 0; a < current.Length; a++)
                foreach (var (b, weight) in current[a])
                {
                    var (x, y) = (renumber[community[a]], renumber[community[b]]);
                    folded[x][y] = folded[x].GetValueOrDefault(y) + weight;
                }

            current = folded;
        }
    }

    /// <summary>Moves each node to the neighbouring group that gains the most, until none moves.</summary>
    static int[] Move(Dictionary<int, double>[] graph, Random? shuffle)
    {
        var degree = graph.Select(n => n.Values.Sum()).ToArray();
        var total = degree.Sum();
        var community = Enumerable.Range(0, graph.Length).ToArray();
        var weightOf = degree.ToArray();
        var order = Enumerable.Range(0, graph.Length).ToArray();
        shuffle?.Shuffle(order);

        var links = new Dictionary<int, double>();
        for (var moved = true; moved;)
        {
            moved = false;
            foreach (var node in order)
            {
                var from = community[node];
                links.Clear();
                links[from] = 0;
                foreach (var (other, weight) in graph[node])
                    if (other != node) links[community[other]] = links.GetValueOrDefault(community[other]) + weight;

                weightOf[from] -= degree[node];
                var best = from;
                var gain = links[from] - weightOf[from] * degree[node] / total;
                // In order of group number, so that a tie is settled the same way each time.
                foreach (var to in links.Keys.Order())
                {
                    var found = links[to] - weightOf[to] * degree[node] / total;
                    if (found > gain + 1e-9) (best, gain) = (to, found);
                }

                weightOf[best] += degree[node];
                if (best != from) (community[node], moved) = (best, true);
            }
        }

        return community;
    }
}
