using System.Globalization;
using System.Text.Json;
using Audit.Schema;
using Audit.Store;

namespace Audit.Reporting;

public sealed record ReportFinding(
    string Family, string Category, string Severity, string RuleId, string Title, string Affected, string Matched,
    string Remediation, string Fingerprint, IReadOnlyList<Evidence> Evidence)
{
    /// <summary>The module or modules that hold what is affected. Empty outside any module.</summary>
    public string Module { get; init; } = "";

    /// <summary>The type that is, or holds, what is affected. Empty outside any type.</summary>
    public string Type { get; init; } = "";
}

public sealed record ReportRule(string Id, string Family, string Category, string Severity, string Title, string Remediation);

public sealed record ReportModule(string Id, string Name, string TargetFramework, string Loc, string ReadFrom);

/// <summary>The assessment of one module. A cycle of 0 means it is in none.</summary>
public sealed record ReportAssessment(
    string ModuleId, string Module, int Wave, int Cycle, string Effort, string EffortScore, string Risk, string RiskScore,
    string Blockers, string Complexity, string FanIn, string FanOut, string Coverage, string Unknown);

public sealed record ReportDataStore(string Name, string Provider, string Database);

public sealed record ReportEndpoint(string Route, string Protocol);

public sealed record ReportPackage(string Name, string Version, string Source, string UsedBy);

/// <summary>A DLL that is referred to and not audited.</summary>
public sealed record ReportLibrary(string Name, string Version, string TargetFramework, string Source, string UsedBy);

public sealed record ReportModel(
    Scan Scan,
    string RulePacks,
    IReadOnlyList<ReportRule> Rules,
    IReadOnlyList<ReportModule> Modules,
    int TypeCount,
    int MethodCount,
    IReadOnlyList<(string From, string To)> Dependencies,
    IReadOnlyList<ReportAssessment> Assessments,
    string Scoring,
    IReadOnlyList<string> CoverageNotes,
    IReadOnlyList<ReportDataStore> DataStores,
    IReadOnlyList<ReportEndpoint> Endpoints,
    IReadOnlyList<ReportPackage> Packages,
    IReadOnlyList<ReportLibrary> Libraries,
    IReadOnlyList<ReportFinding> Findings,
    IReadOnlyList<string> NotAssessed,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Sections an add-on wrote, or that say what needs one.</summary>
    public IReadOnlyList<Report.Block> Added { get; init; } = [];

    /// <summary>Sections that belong with the dependencies and seams.</summary>
    public IReadOnlyList<Report.Block> BesideDependencies { get; init; } = [];

    /// <summary>Null for a scan analyzed before seams were looked for.</summary>
    public SeamAnalysis? Seams { get; init; }
}

/// <summary>Reads a scan into the model, and writes it as Markdown or SARIF.</summary>
public static partial class Report
{
    /// <summary>The NFR categories a report answers for. Those without an installed rule are named as not assessed.</summary>
    static readonly string[] NfrCategories = ["scalability", "observability", "security", "availability", "performance", "maintainability"];

    public static async Task<ReportModel> BuildAsync(
        IGraphStore store, Scan scan, CancellationToken ct = default, IReadOnlyList<IReportSection>? sections = null)
    {
        var nodes = await store.GetNodesAsync(scan.Id, ct: ct).ToListAsync(ct);

        // Without this, a scan that was never analyzed would read as one with nothing to report.
        var ruleNodes = nodes.Where(n => n.Type == NodeType.Rule).OrderBy(n => n.Name, StringComparer.Ordinal).ToList();
        var assessments = nodes.Where(n => n.Type == NodeType.Assessment).ToList();
        if (ruleNodes.Count == 0 || assessments.Count == 0)
            throw new InvalidDataException($"Scan {scan.Id.Value} has not been analyzed. Run analyze first.");

        var edges = await store.GetEdgesAsync(scan.Id, ct: ct).ToListAsync(ct);
        var byId = nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var links = edges.Where(e => e.Type is EdgeType.Violates or EdgeType.Affects).ToLookup(e => (e.From, e.Type), e => e.To);

        var rulePacks = string.Join(", ", ruleNodes.Select(r => r.Props["pack"]).Distinct().Order(StringComparer.Ordinal));
        var rules = ruleNodes.Select(r => new ReportRule(r.Name, r.Props["family"], r.Props["category"], r.Props["severity"],
            r.Props["title"], r.Props["remediation"])).ToList();

        var parents = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var edge in edges.Where(e => e.Type == EdgeType.Contains)) parents[edge.To] = edge.From;
        string Holder(Node node, NodeType type)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var id = node.Id; seen.Add(id); id = parents.GetValueOrDefault(id, id))
                if (byId.TryGetValue(id, out var found) && found.Type == type) return found.Name;
            return "";
        }

        var all = nodes.Where(n => n.Type == NodeType.Finding).Select(f =>
        {
            var rule = byId[links[(f.Id, EdgeType.Violates)].Single()];
            var affected = byId[links[(f.Id, EdgeType.Affects)].Single()];
            return new ReportFinding(rule.Props["family"], rule.Props["category"], rule.Props["severity"], rule.Name, f.Name,
                affected.Name, f.Props["match"], rule.Props["remediation"], f.Props["fingerprint"], f.Evidence)
            { Module = Holder(affected, NodeType.Module), Type = Holder(affected, NodeType.Type) };
        });

        // A file compiled into several modules gives each the same finding, which is listed once.
        var findings = all.GroupBy(f => (f.RuleId, f.Affected, f.Matched, string.Join('\n', f.Evidence.Select(e => $"{e.File}:{e.Line} {e.Member}").Distinct())))
            .Select(g => g.OrderBy(f => f.Evidence.Count == 0 ? Confidence.Inferred : f.Evidence.Min(e => e.Confidence))
                .ThenBy(f => f.Fingerprint, StringComparer.Ordinal).First() with
            {
                Module = string.Join(", ", g.Select(f => f.Module).Where(m => m.Length > 0).Distinct().Order(StringComparer.Ordinal)),
            })
        .OrderBy(f => SeverityRank(f.Severity)).ThenBy(f => f.RuleId, StringComparer.Ordinal).ThenBy(f => f.Affected, StringComparer.Ordinal)
        .ThenBy(f => f.Fingerprint, StringComparer.Ordinal)
        .ToList();

        var modules = nodes.Where(n => n.Type == NodeType.Module)
            .Select(m => new ReportModule(m.Id, m.Name,
                m.Props.GetValueOrDefault(Props.TargetFramework, "unknown"), m.Props.GetValueOrDefault(Props.Loc, "unknown"),
                string.Join(" and ", m.Evidence.Select(e => e.Confidence == Confidence.Binary ? "binary" : "source")
                    .Distinct().OrderDescending(StringComparer.Ordinal))))
            .OrderBy(m => m.Name, StringComparer.Ordinal).ThenBy(m => m.Id, StringComparer.Ordinal)
            .ToList();

        var moduleIds = modules.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var dependencies = edges
            .Where(e => e.Type == EdgeType.DependsOn && e.From != e.To && moduleIds.Contains(e.From) && moduleIds.Contains(e.To))
            .Select(e => (e.From, e.To))
            .ToList();

        static string Prop(Node node, string name) => node.Props.GetValueOrDefault(name, "unknown");
        static int Number(Node node, string name) => int.Parse(node.Props[name], CultureInfo.InvariantCulture);

        var estate = assessments.Single(a => !links[(a.Id, EdgeType.Affects)].Any());
        var assessed = assessments.Where(a => a != estate)
            .Select(a => new ReportAssessment(links[(a.Id, EdgeType.Affects)].Single(), a.Name, Number(a, "wave"), Number(a, "cycle"),
                Prop(a, "effortBand"), Prop(a, "effort"), Prop(a, "riskBand"), Prop(a, "risk"),
                Prop(a, "blockers"), Prop(a, "complexity"), Prop(a, "fanIn"), Prop(a, "fanOut"), Prop(a, "coverage"),
                a.Props.GetValueOrDefault("unknown", "")))
            // Within a wave, lowest risk first.
            .OrderBy(a => a.Wave).ThenBy(a => a.RiskScore, StringComparer.Ordinal)
            .ThenBy(a => a.Module, StringComparer.Ordinal).ThenBy(a => a.ModuleId, StringComparer.Ordinal)
            .ToList();

        IEnumerable<Node> Of(NodeType type) =>
            nodes.Where(n => n.Type == type).OrderBy(n => n.Name, StringComparer.Ordinal).ThenBy(n => n.Id, StringComparer.Ordinal);

        var dataStores = Of(NodeType.DataStore).Select(n => new ReportDataStore(n.Name, Prop(n, Props.Provider), Prop(n, Props.Database))).ToList();
        var endpoints = Of(NodeType.Endpoint).Select(n => new ReportEndpoint(n.Name, Prop(n, Props.Protocol))).ToList();
        var users = edges.Where(e => e.Type == EdgeType.DependsOn).ToLookup(e => e.To, e => byId.GetValueOrDefault(e.From)?.Name ?? "");
        string UsedBy(Node n) => string.Join(", ", users[n.Id].Where(u => u.Length > 0).Distinct().Order(StringComparer.Ordinal));
        var isLibrary = Of(NodeType.Package).ToLookup(n => n.Props.GetValueOrDefault(Props.Kind) == Props.Library);
        var packages = isLibrary[false].Select(n => new ReportPackage(n.Name, Prop(n, Props.Version), Prop(n, Props.Source), UsedBy(n))).ToList();
        var libraries = isLibrary[true].Select(n => new ReportLibrary(
            n.Name, Prop(n, Props.Version), Prop(n, Props.TargetFramework), Prop(n, Props.Source), UsedBy(n))).ToList();

        // Absence of a finding must not read as a pass, so what could not be checked is named.
        var nfrCategories = rules.Where(r => r.Family == "nfr").Select(r => r.Category).ToHashSet(StringComparer.Ordinal);
        var unruled = NfrCategories.Where(c => !nfrCategories.Contains(c)).ToList();
        var notAssessed = ruleNodes.Where(r => r.Props.ContainsKey("notAssessed"))
            .Select(r => $"{r.Name} ({r.Props["title"]}) in {r.Props["notAssessed"]}: not all of their code was read.")
            .ToList();
        if (nfrCategories.Count == 0) notAssessed.Add("NFR readiness: no NFR rules were installed.");
        else if (unruled.Count > 0) notAssessed.Add($"No rules were installed for {string.Join(", ", unruled)}.");

        return new ReportModel(scan, rulePacks, rules, modules, Of(NodeType.Type).Count(), Of(NodeType.Method).Count(),
            dependencies, assessed, estate.Props["scoring"],
            estate.Props["notes"].Split('\n', StringSplitOptions.RemoveEmptyEntries),
            dataStores, endpoints, packages, libraries, findings, notAssessed, await store.GetDiagnosticsAsync(scan.Id, ct))
        {
            Added = Added(sections ?? [], false, nodes, edges),
            BesideDependencies = Added(sections ?? [], true, nodes, edges),
            Seams = estate.Props.TryGetValue("seams", out var seams) ? JsonSerializer.Deserialize<SeamAnalysis>(seams) : null,
        };
    }

    static int SeverityRank(string severity) => Array.IndexOf(["Blocker", "High", "Medium", "Low"], severity);

    static string Location(Evidence e)
    {
        var where = e.Line > 0 ? $"{e.File}:{e.Line}" : e.File;
        if (e.Member is not null) where += $" in {e.Member}";
        return $"{where} ({e.Confidence.ToString().ToLowerInvariant()})";
    }
}
