// Spike 3: do Louvain groups on a real legacy application make sense?
//   Seams <source folder> [hubs to leave out]
using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var folder = args[0];
var leaveOut = args.Length > 1 ? int.Parse(args[1]) : 0;
var trees = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
    .Where(f => !f.Replace('\\', '/').Contains("/obj/")).Order(StringComparer.Ordinal)
    .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: f)).ToList();
var compilation = CSharpCompilation.Create("spike", trees, [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);

static string Name(ITypeSymbol t)
{
    while (t.ContainingType is { } outer) t = outer;
    return t.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
}

var references = new Dictionary<(string, string), int>();
var types = new SortedSet<string>(StringComparer.Ordinal);
foreach (var tree in trees)
{
    var model = compilation.GetSemanticModel(tree);
    foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
        .Where(d => d.Parent is not BaseTypeDeclarationSyntax))
    {
        var from = Name(model.GetDeclaredSymbol(declaration)!);
        types.Add(from);
        foreach (var name in declaration.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            var info = model.GetSymbolInfo(name);
            var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
            var used = symbol as ITypeSymbol ?? symbol?.ContainingType;
            if (used is null or IErrorTypeSymbol || !used.Locations.Any(l => l.IsInSource)) continue;
            var to = Name(used);
            if (to != from) references[(from, to)] = references.GetValueOrDefault((from, to)) + 1;
        }
    }
}

var users = references.Keys.ToLookup(k => k.Item2, k => k.Item1);
var hubs = types.OrderByDescending(t => users[t].Count()).ThenBy(t => t, StringComparer.Ordinal).Take(leaveOut).ToHashSet();
var names = types.Where(t => !hubs.Contains(t) && references.Keys.Any(k => k.Item1 == t && !hubs.Contains(k.Item2) || k.Item2 == t && !hubs.Contains(k.Item1))).ToList();
var index = names.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i);
var graph = names.Select(_ => new Dictionary<int, double>()).ToArray();
foreach (var ((a, b), count) in references)
    if (index.TryGetValue(a, out var x) && index.TryGetValue(b, out var y))
    {
        graph[x][y] = graph[x].GetValueOrDefault(y) + count;
        graph[y][x] = graph[y].GetValueOrDefault(x) + count;
    }

var clock = Stopwatch.StartNew();
var group = Louvain.Groups(graph);
Console.WriteLine($"types {types.Count}, connected {names.Count}, left alone {types.Count - names.Count - hubs.Count}, "
    + $"groups {group.Distinct().Count()}, modularity {Louvain.Modularity(graph, group):F2}, {clock.ElapsedMilliseconds} ms");
if (hubs.Count > 0) Console.WriteLine("left out as hubs: " + string.Join(", ", hubs.Select(h => $"{h} ({users[h].Count()})")));

// How much the groups depend on the order of visiting: the share of pairs grouped together that stay together.
var agreement = Enumerable.Range(1, 10).Select(seed =>
{
    var other = Louvain.Groups(graph, new Random(seed));
    int both = 0, either = 0;
    for (var i = 0; i < group.Length; i++)
        for (var j = i + 1; j < group.Length; j++)
        {
            var (a, b) = (group[i] == group[j], other[i] == other[j]);
            if (a && b) both++;
            if (a || b) either++;
        }
    return (double)both / either;
}).ToList();
Console.WriteLine($"agreement with 10 other visiting orders: {agreement.Min():P0} to {agreement.Max():P0}");

foreach (var g in Enumerable.Range(0, names.Count).GroupBy(i => group[i]).Where(g => g.Count() >= 4).OrderByDescending(g => g.Count()))
{
    var inside = g.Sum(a => graph[a].Where(e => group[e.Key] == g.Key).Sum(e => e.Value)) / 2;
    var across = g.Sum(a => graph[a].Where(e => group[e.Key] != g.Key).Sum(e => e.Value));
    Console.WriteLine($"\n{g.Count()} types, references inside {inside}, leaving {across}");
    Console.WriteLine("  " + string.Join(", ", g.OrderByDescending(i => graph[i].Values.Sum()).Take(14).Select(i => names[i].Replace("BlogEngine.", ""))));
}
