using Audit.Adapter.DotNet;
using Audit.Schema;

// Protocol: describe | discover --root <dir> | extract --root <dir> --out <file.jsonl> [--config <audit.yml>] [--addons <dir>]
// Exit codes: 0 complete, 2 partial (some units failed), other values failed. Logs go to stderr.
string? Option(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

var root = Option("--root");
try
{
    switch (args.FirstOrDefault())
    {
        case "describe":
            Console.WriteLine($$"""{"name":"dotnet","version":"{{Extractor.Version}}","languages":["csharp"],"schemas":["{{SchemaVersion.Current}}"]}""");
            return 0;

        case "discover" when root is not null:
            var full = Path.GetFullPath(root);
            var config = AuditConfig.Load(full, Option("--config"));
            foreach (var project in Discovery.Projects(full, config)) Console.WriteLine(project);
            foreach (var assembly in BinaryExtractor.Candidates(full, config).Selected) Console.WriteLine(assembly);
            return 0;

        case "extract" when root is not null && Option("--out") is { } outFile:
            var (output, failedUnits) = Extractor.Extract(root, Option("--config"), Extensions.Load(Option("--addons")));
            using (var writer = new StreamWriter(outFile)) JsonLines.Write(writer, output);
            return failedUnits > 0 ? 2 : 0;

        default:
            Console.Error.WriteLine("usage: describe | discover --root <dir> | extract --root <dir> --out <file.jsonl> [--config <audit.yml>]");
            return 1;
    }
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
