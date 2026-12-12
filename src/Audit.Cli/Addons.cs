using System.Reflection;
using Audit.Reporting;

namespace Audit.Cli;

/// <summary>
/// Add-on packs, one folder each: rule packs under rules/, and report formats in Audit.Addon.*.dll.
/// The DLLs are run, so packs are read only from a folder the user controls, never from audited code.
/// </summary>
public sealed record Addons(IReadOnlyList<string> RuleFolders, IReadOnlyList<IReportFormat> Formats)
{
    public const string Variable = "LEGACYAUDIT_ADDONS";

    /// <summary>The folder LEGACYAUDIT_ADDONS names, or else "addons" beside the program.</summary>
    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } named ? named : Path.Combine(AppContext.BaseDirectory, "addons");

    /// <exception cref="InvalidDataException">A pack cannot be loaded, or repeats a report format.</exception>
    public static Addons Load(string folder)
    {
        var rules = new List<string>();
        var formats = ReportFormat.BuiltIn.ToList();
        if (!Directory.Exists(folder)) return new(rules, formats);

        foreach (var pack in Directory.EnumerateDirectories(Path.GetFullPath(folder)).Order(StringComparer.Ordinal))
        {
            var packRules = Path.Combine(pack, "rules");
            if (Directory.Exists(packRules)) rules.AddRange(Directory.EnumerateDirectories(packRules).Order(StringComparer.Ordinal));

            foreach (var file in Directory.EnumerateFiles(pack, "Audit.Addon.*.dll").Order(StringComparer.Ordinal))
                formats.AddRange(FormatsIn(file));
        }

        if (formats.GroupBy(f => f.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } repeated)
            throw new InvalidDataException($"The report format {repeated.Key} is supplied twice in {folder}.");
        return new(rules, formats);
    }

    static List<IReportFormat> FormatsIn(string file)
    {
        try
        {
            return Assembly.LoadFrom(file).GetExportedTypes()
                .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IReportFormat).IsAssignableFrom(t))
                .Select(t => (IReportFormat)Activator.CreateInstance(t)!)
                .OrderBy(f => f.Id, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException or ReflectionTypeLoadException or MissingMethodException)
        {
            throw new InvalidDataException($"Add-on could not be loaded: {file}. Rebuild it against this version. {e.Message}", e);
        }
    }
}
