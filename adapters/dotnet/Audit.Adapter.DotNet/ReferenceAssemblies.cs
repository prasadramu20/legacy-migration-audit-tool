using Microsoft.CodeAnalysis;

namespace Audit.Adapter.DotNet;

/// <summary>Finds assemblies to compile against. They are read as metadata and never loaded.</summary>
public static class ReferenceAssemblies
{
    /// <summary>Folder named by the environment variable, then the NuGet cache, then installed targeting packs.</summary>
    static string? FrameworkFolder(string moniker)
    {
        if (!moniker.StartsWith("net") || !moniker[3..].All(char.IsAsciiDigit) || moniker.Length < 5) return null;
        var version = "v" + string.Join('.', moniker[3..].ToCharArray());

        var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        var package = Path.Combine(packages, "microsoft.netframework.referenceassemblies." + moniker);

        var candidates = new List<string>();
        if (Directory.Exists(package))
            candidates.AddRange(Directory.EnumerateDirectories(package).Order()
                .Select(v => Path.Combine(v, "build", ".NETFramework", version)));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Reference Assemblies", "Microsoft", "Framework", ".NETFramework", version));

        return candidates.LastOrDefault(c => File.Exists(Path.Combine(c, "mscorlib.dll")));
    }

    public static (IReadOnlyList<MetadataReference> References, IReadOnlyList<string> Warnings) For(string root, ProjectFile project)
    {
        var references = new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        var framework = FrameworkFolder(project.TargetFramework);

        void Add(string path) => references.TryAdd(Path.GetFileNameWithoutExtension(path), MetadataReference.CreateFromFile(path));

        foreach (var hint in project.HintPaths.Where(h => File.Exists(h) && Discovery.IsInside(root, h))) Add(hint);

        if (framework is not null)
        {
            foreach (var name in project.References.Concat(["mscorlib", "System", "System.Core"]).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                // A reference name comes from the audited project, so it must not be able to form a path.
                var path = Path.Combine(framework, Path.GetFileName(name) + ".dll");
                if (File.Exists(path)) Add(path);
                else if (!references.ContainsKey(name)) warnings.Add($"Reference not resolved: {name}");
            }
        }
        else
        {
            warnings.Add($"No reference assemblies for {project.TargetFramework}; matches on framework APIs are inferred from names.");
            warnings.AddRange(project.References.Where(r => !references.ContainsKey(r)).Select(r => $"Reference not resolved: {r}"));
        }

        return ([.. references.Values], warnings);
    }
}
