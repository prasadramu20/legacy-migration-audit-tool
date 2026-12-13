using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Audit.Analyzers;

/// <summary>Ordered from most to least severe.</summary>
public enum Severity { Blocker, High, Medium, Low }

public sealed class Rule
{
    public const string Blocker = "blocker", Nfr = "nfr";

    /// <summary>Scope of a rule about web and service processes.</summary>
    public const string Web = "web";

    public string Id { get; set; } = "";
    public int Version { get; set; }
    public string Family { get; set; } = "";
    public string Title { get; set; } = "";
    public string Category { get; set; } = "";
    public AppliesTo AppliesTo { get; set; } = new();

    /// <summary>
    /// "web" limits a rule to code that runs in a web or service process: those modules and what
    /// they depend on. For an absence it names the web and service modules themselves.
    /// </summary>
    public string? Scope { get; set; }

    /// <summary>
    /// "type" reports once for each outermost type, however many of its methods and nested types
    /// match, where one change to the type deals with them all.
    /// </summary>
    public string? Per { get; set; }

    public Match Match { get; set; } = new();
    public Severity Severity { get; set; }
    public string Effort { get; set; } = "";
    public string Remediation { get; set; } = "";

    /// <summary>The pack the rule came from, as "id version".</summary>
    [YamlIgnore]
    public string Pack { get; internal set; } = "";
}

public sealed class AppliesTo
{
    public string Language { get; set; } = "";
    public string TargetAtLeast { get; set; } = "";
}

/// <summary>
/// What a rule looks for. Any of the lists that match raise a finding; <see cref="Absent"/> stands alone.
/// A name ending in ".*" matches everything under it, where the reference was resolved or the code writes the namespace out.
/// </summary>
public sealed class Match
{
    /// <summary>APIs used, called, inherited or implemented.</summary>
    public List<string>? UsesApi { get; set; }

    /// <summary>Base types and interfaces only.</summary>
    public List<string>? Inherits { get; set; }

    /// <summary>Names that <see cref="UsesApi"/> and <see cref="Inherits"/> leave out.</summary>
    public List<string>? Except { get; set; }

    /// <summary>Code patterns the adapters recognise, such as emptyCatch.</summary>
    public List<string>? Construct { get; set; }

    public List<ConfigMatch>? ConfigElement { get; set; }

    public Absence? Absent { get; set; }

    /// <summary>Beginnings of a module's target framework, such as "silverlight".</summary>
    public List<string>? TargetFramework { get; set; }

    /// <summary>
    /// APIs that rule a <see cref="UsesApi"/> or <see cref="Inherits"/> match out where the same type or
    /// method also uses one, as generated code says that it is.
    /// </summary>
    public List<string>? UnlessUses { get; set; }

    /// <summary>Rules a match out in a module that only calls services, such as a contract declared by a client.</summary>
    public ClientOnly? UnlessClientOnly { get; set; }
}

/// <summary>
/// A module is a client only where it uses one of <see cref="Calls"/>, and has none of <see cref="Hosts"/>,
/// no service endpoint and no service in its configuration. A type that the module itself implements
/// is never ruled out.
/// </summary>
public sealed class ClientOnly
{
    public List<string> Calls { get; set; } = [];
    public List<string> Hosts { get; set; } = [];
}

public sealed class ConfigMatch
{
    public string Element { get; set; } = "";
    public string? Attribute { get; set; }

    /// <summary>Values of the attribute that match, ignoring case.</summary>
    public List<string>? Values { get; set; }

    /// <summary>Only entries whose value holds a secret.</summary>
    public bool Secret { get; set; }
}

/// <summary>Matches a web or service module that has none of these, itself or in what it depends on.</summary>
public sealed class Absence
{
    public List<string> Api { get; set; } = [];
    public List<string> Package { get; set; } = [];
}

public sealed class RulePack
{
    public string Id { get; set; } = "";
    public string Version { get; set; } = "";

    [YamlIgnore]
    public IReadOnlyList<Rule> Rules { get; private set; } = [];

    static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithCaseInsensitivePropertyMatching()
        .Build(); // An unknown property is an error, so a misspelt one does not silently disable a rule.

    /// <summary>Loads a folder holding pack.yml and rule files. Packs are data only.</summary>
    /// <exception cref="InvalidDataException">A file is invalid, or a rule ID is used twice.</exception>
    public static RulePack Load(string folder)
    {
        static T Read<T>(string path)
        {
            try { return Yaml.Deserialize<T>(File.ReadAllText(path)) ?? throw new InvalidDataException($"{path} is empty."); }
            catch (YamlDotNet.Core.YamlException e) { throw new InvalidDataException($"{path}: not a valid rule file at line {e.Start.Line}.", e); }
        }

        var manifest = Path.Combine(folder, "pack.yml");
        if (!File.Exists(manifest)) throw new InvalidDataException($"Not a rule pack, there is no pack.yml: {folder}");

        var pack = Read<RulePack>(manifest);
        if (pack.Id.Length == 0 || pack.Version.Length == 0) throw new InvalidDataException($"{manifest}: a pack needs an id and a version.");

        pack.Rules = Directory.EnumerateFiles(folder, "*.yml")
            .Where(f => Path.GetFileName(f) != "pack.yml")
            .Order(StringComparer.Ordinal)
            .Select(path =>
            {
                var rule = Read<Rule>(path);
                if (Problem(rule) is { } problem) throw new InvalidDataException($"{path}: {problem}");
                rule.Pack = $"{pack.Id} {pack.Version}";
                return rule;
            })
            .ToList();

        Unique(pack.Rules, folder);
        return pack;
    }

    /// <summary>The rules of every folder. A rule ID used twice is an error, never an override.</summary>
    public static IReadOnlyList<Rule> LoadAll(IEnumerable<string> folders)
    {
        var list = folders.ToList();
        var rules = list.SelectMany(f => Load(f).Rules).ToList();
        Unique(rules, string.Join(", ", list));
        return rules;
    }

    static void Unique(IReadOnlyList<Rule> rules, string where)
    {
        if (rules.GroupBy(r => r.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } duplicate)
            throw new InvalidDataException($"Rule ID {duplicate.Key} is used twice in {where}.");
    }

    static string? Problem(Rule rule)
    {
        var match = rule.Match;
        if (rule.Id.Length == 0 || rule.Title.Length == 0 || match is null) return "a rule needs an id, a title and a match.";
        if (rule.Family is not (Rule.Blocker or Rule.Nfr)) return "family must be blocker or nfr.";
        if (rule.Scope is not (null or Rule.Web)) return "the only scope is web.";
        if (rule.AppliesTo?.TargetAtLeast is { Length: > 0 } target && !System.Version.TryParse(target, out _))
            return "targetAtLeast must be a version such as \"9.0\".";

        if (rule.Per is not (null or "type")) return "the only value of per is type.";

        var presence = new int?[] { match.UsesApi?.Count, match.Inherits?.Count, match.Construct?.Count, match.ConfigElement?.Count, match.TargetFramework?.Count }
            .Count(c => c > 0);
        if (match.Absent is { } absent)
        {
            if (presence > 0) return "absent cannot be combined with another match.";
            if (rule.Scope != Rule.Web) return "an absent match needs scope: web.";
            return absent.Api.Count + absent.Package.Count == 0 ? "absent names nothing." : null;
        }

        if (presence == 0) return "a rule needs something to match.";
        return match.ConfigElement?.Any(c => c.Element.Length == 0 || (c.Attribute is null) != (c.Values is null)) == true
            ? "a configElement needs an element, and attribute and values go together."
            : null;
    }
}
