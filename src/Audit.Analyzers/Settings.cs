using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Audit.Analyzers;

/// <summary>The analyzers' part of audit.yml.</summary>
public static class RuleSettings
{
    sealed class File_
    {
        public List<string>? RulePacks { get; set; }
        public List<string>? Coverage { get; set; }
        public ScoringOptions? Scoring { get; set; }
    }

    /// <summary>
    /// The rule pack folders audit.yml lists, relative to that file. The file found in the audited
    /// folder is untrusted, so it can only name folders inside it; a file the user passes can name any.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not valid, or names a folder it may not.</exception>
    public static IReadOnlyList<string> PackFolders(string root, string? configFile) =>
        Paths(root, configFile, f => f.RulePacks, "rule pack");

    /// <summary>The Cobertura reports audit.yml lists, trusted no further than rule packs.</summary>
    /// <exception cref="InvalidDataException">The file is not valid, or names a file it may not.</exception>
    public static IReadOnlyList<string> CoverageFiles(string root, string? configFile) =>
        Paths(root, configFile, f => f.Coverage, "coverage report");

    /// <exception cref="InvalidDataException">The file is not valid.</exception>
    public static ScoringOptions Scoring(string root, string? configFile)
    {
        var (settings, path) = Read(root, configFile);
        var scoring = settings?.Scoring ?? new ScoringOptions();
        return scoring.Problem() is { } problem ? throw new InvalidDataException($"{path}: {problem}") : scoring;
    }

    static IReadOnlyList<string> Paths(string root, string? configFile, Func<File_, List<string>?> entries, string what)
    {
        var (settings, path) = Read(root, configFile);
        if (settings is null || entries(settings) is not { } listed) return [];

        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        return listed.Select(entry =>
        {
            var full = Path.GetFullPath(entry, folder);
            if (configFile is null && !IsInside(folder, full))
                throw new InvalidDataException($"{path}: {what} outside the audited folder: {entry}. Pass a settings file with --config to use it.");
            return full;
        }).ToList();
    }

    static (File_? Settings, string Path) Read(string root, string? configFile)
    {
        var path = configFile ?? Path.Combine(root, "audit.yml");
        if (!File.Exists(path)) return (null, path);
        if (configFile is null && new FileInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint)) return (null, path);

        var yaml = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();
        try { return (yaml.Deserialize<File_>(File.ReadAllText(path)), path); }
        catch (YamlDotNet.Core.YamlException e) { throw new InvalidDataException($"{path}: not valid at line {e.Start.Line}.", e); }
    }

    static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar)) return false;

        // A link at any level could lead outside.
        for (FileSystemInfo? current = File.Exists(path) ? new FileInfo(path) : new DirectoryInfo(path);
             current is not null && current.FullName.Length > root.Length;
             current = current is FileInfo file ? file.Directory : ((DirectoryInfo)current).Parent)
            if (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;

        return true;
    }
}
