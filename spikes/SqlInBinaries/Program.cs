// Spike 2: how much SQL can still be read from compiled assemblies?
//   SqlInBinaries <expected.tsv> <source folder> <dll>...
using Mono.Cecil;

var expected = File.ReadLines(args[0]).Select(l => l.Split('\t'))
    .Where(f => !f[0].StartsWith("CustomerStore.")) // mappings are read in D2, not from SQL
    .Select(f => (Method: f[0], Use: $"{f[1]}:{f[2]}")).ToList();

var methods = args[2..].SelectMany(path => ModuleDefinition.ReadModule(path).GetTypes())
    .SelectMany(t => t.Methods.Where(m => m.HasBody).Select(m => (Name: $"{t.Name}.{m.Name}", Method: m))).ToList();

var runs = new (string Name, IEnumerable<(string, string)> Strings)[]
{
    ("source", Strings.Under(args[1])),
    ("il, each literal", methods.SelectMany(m => m.Method.Body.Instructions.Where(i => i.Operand is string).Select(i => (m.Name, (string)i.Operand)))),
    ("il, stack", methods.SelectMany(m => Il.Strings(m.Method).Select(s => (m.Name, s)))),
};

foreach (var (name, strings) in runs)
{
    // A string held in a field or constant belongs to no method. It is credited where it is used.
    var found = strings.SelectMany(s => Tokenizer.Tables(s.Item2).Select(u => (Method: s.Item1, Use: u.ToString())))
        .Distinct().ToList();
    bool Same((string Method, string Use) a, (string Method, string Use) b) => a.Method == b.Method && a.Use.Equals(b.Use, StringComparison.OrdinalIgnoreCase);
    var missed = expected.Where(e => !found.Any(f => Same(e, f))).ToList();
    var extra = found.Where(f => !f.Method.StartsWith("CustomerStore.") && !expected.Any(e => Same(e, f))).ToList();
    Console.WriteLine($"{name,-18} found {expected.Count - missed.Count}/{expected.Count}, wrong {extra.Count}");
    foreach (var (method, use) in missed) Console.WriteLine($"    missed {method} {use}");
    foreach (var (method, use) in extra) Console.WriteLine($"    extra  {method} {use}");
}
