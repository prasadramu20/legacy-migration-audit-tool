using Audit.Schema;

namespace Audit.Adapter.DotNet;

/// <summary>Both paths over one root, feeding one graph. Source runs first, so it is preferred.</summary>
public static class Extractor
{
    public const string Version = "0.1.0";

    /// <summary>Whether a DLL at a path under the root would be taken for someone else's library.</summary>
    public static bool IsThirdParty(string root, AuditConfig config, string name, string file)
    {
        var keys = new ModuleKeys(root, Discovery.Projects(root, config).Select(p => ProjectFile.Load(root, p)));
        return Libraries.ThirdParty(name, file, config, keys) is not null;
    }

    public static (AdapterOutput Output, int FailedUnits) Extract(
        string root, string? configFile = null, IReadOnlyList<IDotNetExtension>? extensions = null)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"Scan root not found: {root}");

        var config = AuditConfig.Load(root, configFile);
        var graph = new GraphBuilder();
        var diagnostics = new List<Diagnostic>();

        var extending = new Extending(extensions ?? [], diagnostics);

        var (projects, keys, failedProjects) = SourceExtractor.Extract(root, config, graph, diagnostics, extending);
        var (assemblies, failedAssemblies, read) = BinaryExtractor.Extract(root, config, projects, keys, graph, diagnostics, extending);
        var estate = new EstateContext(root, config, graph, diagnostics);
        extending.Run(".", e => e.Complete(estate));
        var failedFiles = ConfigExtractor.Extract(root, config, projects, keys, graph, diagnostics);
        Libraries.FromProjects(root, projects, keys, read, graph);

        if (projects.Count == 0 && assemblies == 0)
            diagnostics.Add(new Diagnostic("warning", ".", "No C# projects or .NET assemblies found."));

        return (graph.Build("dotnet", Version, diagnostics), failedProjects + failedAssemblies + failedFiles);
    }
}
