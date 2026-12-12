namespace Audit.Adapter.DotNet;

/// <summary>Finds files under the scan root. Links are never followed, so nothing outside the root is read.</summary>
public static class Discovery
{
    /// <summary>Build output and package caches. They hold copies, not the estate itself.</summary>
    static readonly string[] Skipped = ["bin", "obj", "node_modules", "packages", ".git", ".vs"];

    public static IEnumerable<string> Files(string folder, string pattern, bool includeSkipped = false)
    {
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        foreach (var file in Directory.EnumerateFiles(folder, pattern, options)) yield return file;
        foreach (var child in Directory.EnumerateDirectories(folder, "*", options))
        {
            if (!includeSkipped && IsSkipped(Path.GetFileName(child))) continue;
            foreach (var file in Files(child, pattern, includeSkipped)) yield return file;
        }
    }

    static bool IsSkipped(string folderName) => Skipped.Contains(folderName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a path relative to the root lies in a folder that is skipped by default.</summary>
    public static bool InSkippedFolder(string relative) => relative.Split('/')[..^1].Any(IsSkipped);

    public static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    public static IReadOnlyList<string> Projects(string root, AuditConfig config) =>
        Files(root, "*.csproj").Where(p => !config.Excludes(Relative(root, p))).Order(StringComparer.OrdinalIgnoreCase).ToList();

    public static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar)) return false;

        // A link at any level below the root could point outside it.
        for (var current = path; current.Length > root.Length; current = Path.GetDirectoryName(current)!)
        {
            var info = new FileInfo(current);
            if (info.Exists || Directory.Exists(current))
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) return false;
            }
        }

        return true;
    }
}
