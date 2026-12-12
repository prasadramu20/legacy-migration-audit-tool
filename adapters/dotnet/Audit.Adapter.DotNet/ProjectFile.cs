using System.Xml;
using System.Xml.Linq;

namespace Audit.Adapter.DotNet;

/// <summary>
/// A project read as XML. MSBuild is never run, so nothing in the project executes.
/// Conditions, imports and properties are not evaluated.
/// </summary>
public sealed record ProjectFile(
    string Path,
    string AssemblyName,
    string TargetFramework,
    IReadOnlyList<string> SourceFiles,
    IReadOnlyList<string> References,
    IReadOnlyList<string> HintPaths,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<(string Id, string Version)> Packages,
    IReadOnlyList<string> Warnings)
{
    public static ProjectFile Load(string root, string path)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        XDocument xml;
        using (var reader = XmlReader.Create(path, settings)) xml = XDocument.Load(reader);

        var folder = System.IO.Path.GetDirectoryName(path)!;
        var warnings = new List<string>();

        IEnumerable<XElement> Elements(string name) => xml.Descendants().Where(e => e.Name.LocalName == name);
        string? Property(string name) => Elements(name).Select(e => e.Value.Trim()).FirstOrDefault(v => v.Length > 0);
        string Full(string include) => System.IO.Path.GetFullPath(include.Replace('\\', System.IO.Path.DirectorySeparatorChar), folder);
        IEnumerable<string> Includes(string name) =>
            Elements(name).Select(e => e.Attribute("Include")?.Value).OfType<string>();

        var sdkStyle = xml.Root?.Attribute("Sdk") is not null;
        // Silverlight numbers its versions like .NET Framework, so the version alone would mislead.
        var silverlight = Property("TargetFrameworkIdentifier") == "Silverlight"
            || Property("ProjectTypeGuids")?.Contains("A1591282-1198-4647-A2B1-27E5FF5F6F3B", StringComparison.OrdinalIgnoreCase) == true;
        var framework = Property("TargetFrameworkVersion") is { } version
            ? silverlight ? "silverlight" + version.TrimStart('v', 'V') : "net" + version.TrimStart('v', 'V').Replace(".", "")
            : Property("TargetFramework") ?? Property("TargetFrameworks")?.Split(';')[0] ?? "unknown";

        var sources = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        if (sdkStyle && Property("EnableDefaultCompileItems") != "false")
            sources.UnionWith(Discovery.Files(folder, "*.cs"));

        foreach (var include in Includes("Compile"))
        {
            if (include.Contains("$(") || include.Contains('*'))
            {
                warnings.Add($"Compile item not expanded: {include}");
                continue;
            }

            var file = Full(include);
            if (!Discovery.IsInside(root, file)) warnings.Add($"Source file outside the scan root skipped: {include}");
            else if (!File.Exists(file)) warnings.Add($"Source file missing: {include}");
            else sources.Add(file);
        }

        return new ProjectFile(
            path,
            Property("AssemblyName") ?? System.IO.Path.GetFileNameWithoutExtension(path),
            framework,
            [.. sources],
            [.. Includes("Reference").Select(r => r.Split(',')[0].Trim())],
            [.. Elements("HintPath").Select(e => Full(e.Value.Trim()))],
            [.. Includes("ProjectReference").Select(Full)],
            [.. Elements("PackageReference")
                .Where(e => e.Attribute("Include") is not null)
                .Select(e => (e.Attribute("Include")!.Value,
                    e.Attribute("Version")?.Value ?? e.Elements().FirstOrDefault(v => v.Name.LocalName == "Version")?.Value ?? "unknown"))],
            warnings);
    }
}
