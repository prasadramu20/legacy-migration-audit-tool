/// <summary>Louvain community detection on an undirected weighted graph. Nodes are visited in a fixed order.</summary>
static class Louvain
{
    public static int[] Groups(Dictionary<int, double>[] graph, Random? shuffle = null)
    {
        var membership = Enumerable.Range(0, graph.Length).ToArray();
        var current = graph;
        while (true)
        {
            var community = Move(current, shuffle);
            var renumber = community.Distinct().Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);
            if (renumber.Count == current.Length) return membership;
            for (var i = 0; i < membership.Length; i++) membership[i] = renumber[community[membership[i]]];

            var folded = Enumerable.Range(0, renumber.Count).Select(_ => new Dictionary<int, double>()).ToArray();
            for (var a = 0; a < current.Length; a++)
                foreach (var (b, weight) in current[a])
                {
                    var (x, y) = (renumber[community[a]], renumber[community[b]]);
                    folded[x][y] = folded[x].GetValueOrDefault(y) + weight;
                }
            current = folded;
        }
    }

    static int[] Move(Dictionary<int, double>[] graph, Random? shuffle)
    {
        var degree = graph.Select(n => n.Values.Sum()).ToArray();
        var total = degree.Sum();
        var community = Enumerable.Range(0, graph.Length).ToArray();
        var weightOf = degree.ToArray();
        var order = Enumerable.Range(0, graph.Length).ToArray();
        shuffle?.Shuffle(order);

        for (var moved = true; moved;)
        {
            moved = false;
            foreach (var node in order)
            {
                var links = new SortedDictionary<int, double> { [community[node]] = 0 };
                foreach (var (other, weight) in graph[node])
                    if (other != node) links[community[other]] = links.GetValueOrDefault(community[other]) + weight;

                var from = community[node];
                weightOf[from] -= degree[node];
                var (best, gain) = (from, links[from] - weightOf[from] * degree[node] / total);
                foreach (var (to, weight) in links)
                    if (weight - weightOf[to] * degree[node] / total > gain + 1e-9) (best, gain) = (to, weight - weightOf[to] * degree[node] / total);
                weightOf[best] += degree[node];
                if (best != from) { community[node] = best; moved = true; }
            }
        }

        return community;
    }

    public static double Modularity(Dictionary<int, double>[] graph, int[] group)
    {
        var total = graph.Sum(n => n.Values.Sum());
        return Enumerable.Range(0, graph.Length).GroupBy(i => group[i]).Sum(g =>
            g.Sum(a => graph[a].Where(e => group[e.Key] == g.Key).Sum(e => e.Value)) / total
            - Math.Pow(g.Sum(a => graph[a].Values.Sum()) / total, 2));
    }
}
