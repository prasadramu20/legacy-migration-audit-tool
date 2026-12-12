using System.Text.RegularExpressions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Audit.Adapter.DotNet;

/// <summary>
/// The adapter's part of audit.yml. Patterns are matched against paths relative to the scan root,
/// so a configuration can select files only inside it.
/// </summary>
public sealed class AuditConfig
{
    public const string FileName = "audit.yml";

    /// <summary>Paths to leave out of the audit.</summary>
    public List<string> Exclude { get; set; } = [];

    /// <summary>Assemblies to read even from folders that are skipped by default. These win over exclude.</summary>
    public List<string> Binaries { get; set; } = [];

    /// <summary>DLLs that are the estate's own code, whatever their name or folder suggests.</summary>
    public List<string> FirstParty { get; set; } = [];

    /// <summary>DLLs that are other people's libraries: listed, and not audited.</summary>
    public List<string> ThirdParty { get; set; } = [];

    /// <exception cref="InvalidDataException">The file is not valid.</exception>
    public static AuditConfig Load(string root, string? path)
    {
        if (path is null)
        {
            path = Path.Combine(root, FileName);
            if (!File.Exists(path) || !Discovery.IsInside(root, path)) return new AuditConfig();
        }

        var yaml = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties() // other stages have their own settings in the same file
            .Build();
        try
        {
            var config = yaml.Deserialize<AuditConfig>(File.ReadAllText(path)) ?? new AuditConfig();
            config.Exclude ??= [];
            config.Binaries ??= [];
            config.FirstParty ??= [];
            config.ThirdParty ??= [];
            return config;
        }
        catch (YamlDotNet.Core.YamlException e)
        {
            throw new InvalidDataException($"{path}: not valid at line {e.Start.Line}.", e);
        }
    }

    public bool Excludes(string relative) => Exclude.Any(p => Matches(p, relative));

    public bool IsFirstParty(string relative) => FirstParty.Any(p => Matches(p, relative));

    public bool IsThirdParty(string relative) => ThirdParty.Any(p => Matches(p, relative));

    public bool IncludesBinary(string relative) => Binaries.Any(p => Matches(p, relative));

    /// <summary>'**' crosses folders, '*' and '?' do not.</summary>
    static bool Matches(string pattern, string relative)
    {
        var regex = Regex.Escape(pattern.Replace('\\', '/'))
            .Replace(@"\*\*/", "(.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        return Regex.IsMatch(relative, $"^{regex}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}
