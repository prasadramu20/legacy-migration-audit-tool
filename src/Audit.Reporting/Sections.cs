using System.Globalization;

namespace Audit.Reporting;

/// <summary>The report's content, written once and rendered in each format.</summary>
public static partial class Report
{
    public abstract record Block;
    public sealed record Heading(int Level, string Text) : Block;
    public sealed record Paragraph(string Text, bool Strong = false) : Block;

    /// <summary>A line break in a cell is kept.</summary>
    public sealed record Table(string[] Headers, IReadOnlyList<string[]> Rows) : Block;
    public sealed record Bullets(IReadOnlyList<string> Items) : Block;

    /// <summary>The module dependency graph. Layers are migration waves.</summary>
    public sealed record Diagram(IReadOnlyList<(string Name, int Layer)> Nodes, IReadOnlyList<(int From, int To)> Edges) : Block;

    const string Warning = "This report describes internal systems. Treat it as confidential.";
    const string NfrCaveat = "NFR indicators come from reading code and configuration. They are not proof of how the system behaves, and there is no pass or fail.";
    const string WaveCaveat = "Waves express dependency order only: a module comes after what it depends on. Moving in this order may still need multi-targeting or a strangler facade. Effort and risk bands are relative, not estimates of time.";

    /// <summary>A diagram of more modules than this cannot be read.</summary>
    const int DiagramLimit = 150;

    public static List<Block> Content(ReportModel m)
    {
        var blocks = new List<Block>
        {
            new Heading(1, "Migration audit"),
            new Paragraph(Warning, Strong: true),
            new Paragraph(string.Create(CultureInfo.InvariantCulture,
                $"Root: {m.Scan.Info.Root}. Scanned {m.Scan.Info.StartedUtc:yyyy-MM-dd HH:mm} UTC with version {m.Scan.Info.ToolVersion}. Rule packs: {m.RulePacks} ({m.Rules.Count} rules).")),
        };
        var blockers = m.Findings.Where(f => f.Family != "nfr").ToList();
        var nfr = m.Findings.Where(f => f.Family == "nfr").ToList();

        Summary(m, blocks, blockers, nfr);
        Inventory(m, blocks);

        blocks.Add(new Heading(2, "Risk register"));
        blocks.Add(new Heading(3, $"Migration blockers ({blockers.Count})"));
        Findings(m, blocks, blockers);

        NfrReadiness(m, blocks, nfr);

        Dependencies(m, blocks);
        blocks.AddRange(Seams(m));
        blocks.AddRange(m.BesideDependencies);
        blocks.AddRange(m.Added);
        Waves(m, blocks);
        AuditCoverage(m, blocks);
        return blocks;
    }

    static bool HasNfrRules(ReportModel m) => m.Rules.Any(r => r.Family == "nfr");

    static void NfrReadiness(ReportModel m, List<Block> blocks, List<ReportFinding> nfr)
    {
        blocks.Add(new Heading(2, "NFR readiness"));

        // With no rules, no findings would read as a pass.
        if (!HasNfrRules(m))
        {
            blocks.Add(new Paragraph("Not assessed: no NFR rules were installed."));
            blocks.Add(new Bullets(m.NotAssessed));
            return;
        }

        blocks.Add(new Paragraph(NfrCaveat));
        blocks.Add(new Table(["Category", "Rules checked", "Findings"], m.Rules.Where(r => r.Family == "nfr")
            .GroupBy(r => r.Category).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new[] { g.Key, Text(g.Count()), Text(nfr.Count(f => f.Category == g.Key)) }).ToList()));
        blocks.Add(new Heading(3, $"NFR readiness indicators ({nfr.Count})"));
        Findings(m, blocks, nfr);
        if (m.NotAssessed.Count == 0) return;
        blocks.Add(new Heading(3, "Not assessed"));
        blocks.Add(new Bullets(m.NotAssessed));
    }

    static void Summary(ReportModel m, List<Block> blocks, List<ReportFinding> blockers, List<ReportFinding> nfr)
    {
        var sized = m.Modules.Where(x => x.Loc != "unknown").ToList();
        var lines = sized.Count == 0 ? "unknown" : string.Create(CultureInfo.InvariantCulture,
            $"{sized.Sum(x => long.Parse(x.Loc, CultureInfo.InvariantCulture))} (known for {sized.Count} of {m.Modules.Count} modules)");

        blocks.Add(new Heading(2, "Summary"));
        blocks.Add(new Table(["Measure", "Value"],
        [
            ["Modules", Text(m.Modules.Count)],
            ["Lines of code", lines],
            ["Types", Text(m.TypeCount)],
            ["Methods", Text(m.MethodCount)],
            ["Migration blocker findings", Text(blockers.Count)],
            .. new[] { "Blocker", "High", "Medium", "Low" }
                .Select(s => new[] { $"Of which {s.ToLowerInvariant()} severity", Text(blockers.Count(f => f.Severity == s)) }),
            ["NFR readiness findings", HasNfrRules(m) ? Text(nfr.Count) : "not assessed"],
            ["Migration waves", Text(m.Assessments.Select(a => a.Wave).DefaultIfEmpty(0).Max())],
        ]));

        blocks.Add(new Heading(3, "Largest risks"));
        blocks.Add(new Table(["Module", "Risk", "Effort", "Blocker findings", "Wave"], m.Assessments
            .OrderByDescending(a => a.RiskScore == "unknown" ? "" : a.RiskScore, StringComparer.Ordinal)
            .ThenBy(a => a.Module, StringComparer.Ordinal).Take(5)
            .Select(a => new[] { a.Module, a.Risk, a.Effort, a.Blockers, Text(a.Wave) }).ToList()));
    }

    static void Inventory(ReportModel m, List<Block> blocks)
    {
        blocks.Add(new Heading(2, "Inventory"));
        blocks.Add(new Heading(3, $"Modules ({m.Modules.Count})"));
        blocks.Add(new Table(["Module", "Target framework", "Lines", "Read from"],
            m.Modules.Select(x => new[] { x.Name, x.TargetFramework, x.Loc, x.ReadFrom }).ToList()));

        var frameworks = m.Modules.GroupBy(x => x.TargetFramework).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        blocks.Add(new Heading(3, $"Target frameworks ({frameworks.Count})"));
        blocks.Add(new Table(["Framework", "Modules"], frameworks.Select(g => new[] { g.Key, Text(g.Count()) }).ToList()));

        blocks.Add(new Heading(3, $"Packages ({m.Packages.Count})"));
        blocks.Add(new Table(["Package", "Version", "Listed in", "Used by"],
            m.Packages.Select(p => new[] { p.Name, p.Version, p.Source, p.UsedBy }).ToList()));
        blocks.Add(new Heading(3, $"Referenced libraries ({m.Libraries.Count})"));
        blocks.Add(new Paragraph("DLLs the estate refers to and the audit did not look into. Check that each has a version for modern .NET."));
        blocks.Add(new Table(["Library", "Version", "Built for", "Found", "Used by"],
            m.Libraries.Select(l => new[] { l.Name, l.Version, l.TargetFramework, l.Source, l.UsedBy }).ToList()));
        blocks.Add(new Heading(3, $"Data stores ({m.DataStores.Count})"));
        blocks.Add(new Table(["Name", "Provider", "Database"], m.DataStores.Select(d => new[] { d.Name, d.Provider, d.Database }).ToList()));
        blocks.Add(new Heading(3, $"Endpoints and markup ({m.Endpoints.Count})"));
        blocks.Add(new Table(["File", "Kind"], m.Endpoints.Select(e => new[] { e.Route, e.Protocol }).ToList()));
    }

    static void Findings(ReportModel m, List<Block> blocks, List<ReportFinding> findings)
    {
        if (findings.Count == 0)
        {
            blocks.Add(new Paragraph($"No finding from the {m.Rules.Count} rules checked. This is not a clean bill of health: only these rules were checked, and anything listed as not analysed was not checked."));
            return;
        }

        var rows = Grouped(findings).ToList();
        if (rows.Count < findings.Count)
            blocks.Add(new Paragraph("Findings of one rule in one file, or in one type of a compiled assembly, share a row, which lists every line. The SARIF report and the web interface list each finding."));
        blocks.Add(new Table(["Severity", "Rule", "Category", "Finding", "Affected", "Evidence", "Remediation"], rows.Select(Row).ToList()));
    }

    /// <summary>A PDF cannot break a row over pages, so a long group goes on in further rows.</summary>
    const int RowLimit = 8;

    static IEnumerable<ReportFinding[]> Grouped(List<ReportFinding> findings) => findings
        .GroupBy(f => (f.Severity, f.RuleId, f.Category, f.Title, f.Remediation, f.Module,
            // A compiled assembly is one file for all its code, so there the type is the place.
            Place: f.Evidence.Any(e => e.Member is not null)
                ? f.Type
                : string.Join('\n', f.Evidence.Select(e => e.File).Distinct().Order(StringComparer.Ordinal))))
        // What has no place to share stays on its own.
        .SelectMany(g => g.Key.Place.Length == 0 ? g.Select(f => new[] { f }) : g.Chunk(RowLimit));

    static string[] Row(ReportFinding[] findings)
    {
        var first = findings[0];
        var evidence = findings.SelectMany(f => f.Evidence).ToList();
        var places = findings.Length == 1
            ? evidence.Select(Location).Distinct()
            : evidence.Where(e => e.Member is null).GroupBy(e => (e.File, e.Confidence))
                .Select(g =>
                {
                    var lines = string.Join(", ", g.Select(e => e.Line).Where(l => l > 0).Distinct().Order());
                    return $"{g.Key.File}{(lines.Length > 0 ? ":" : "")}{lines} ({g.Key.Confidence.ToString().ToLowerInvariant()})";
                })
                .Concat(evidence.Where(e => e.Member is not null).Select(Location).Distinct());
        var affected = findings.Select(f => f.Affected).Distinct()
            .Append(string.Join(", ", findings.SelectMany(f => f.Matched.Split(", ")).Distinct()))
            .Append(first.Module.Length > 0 && findings.Any(f => f.Affected != first.Module) ? $"in {first.Module}" : "")
            .Where(x => x.Length > 0);

        return
        [
            first.Severity, first.RuleId, first.Category,
            findings.Length == 1 ? first.Title : $"{first.Title} ({findings.Length} findings)",
            string.Join('\n', affected), string.Join('\n', places), first.Remediation,
        ];
    }

    static void Dependencies(ReportModel m, List<Block> blocks)
    {
        var names = m.Modules.ToDictionary(x => x.Id, x => x.Name, StringComparer.Ordinal);
        var cycles = m.Assessments.Where(a => a.Cycle > 0).GroupBy(a => a.Cycle).OrderBy(g => g.Key).ToList();

        blocks.Add(new Heading(2, "Dependencies and cycles"));
        blocks.Add(new Table(["Module", "Depends on"], m.Dependencies
            .GroupBy(d => d.From).OrderBy(g => names[g.Key], StringComparer.Ordinal)
            .Select(g => new[] { names[g.Key], string.Join('\n', g.Select(d => names[d.To]).Order(StringComparer.Ordinal)) }).ToList()));

        blocks.Add(new Heading(3, $"Cycles ({cycles.Count})"));
        if (cycles.Count == 0) blocks.Add(new Paragraph("No cycle was found among the module dependencies that were read."));
        else
        {
            blocks.Add(new Paragraph("The modules of a cycle must move together, or the cycle must be untangled first."));
            blocks.Add(new Bullets(cycles.Select(g => string.Join(", ", g.Select(a => a.Module).Order(StringComparer.Ordinal))).ToList()));
        }

        // Modules with no dependency either way would only widen the picture.
        var linked = m.Dependencies.SelectMany(d => new[] { d.From, d.To }).ToHashSet(StringComparer.Ordinal);
        var drawn = m.Assessments.Where(a => linked.Contains(a.ModuleId)).ToList();
        if (drawn.Count < m.Assessments.Count)
            blocks.Add(new Paragraph($"Modules with no dependency on or from another module, left out of the diagram: {Text(m.Assessments.Count - drawn.Count)}."));

        if (drawn.Count > DiagramLimit)
        {
            blocks.Add(new Paragraph($"No diagram: it would not be readable with more than {DiagramLimit} modules."));
            return;
        }

        if (drawn.Count == 0) return;
        var index = drawn.Select((a, i) => (a.ModuleId, i)).ToDictionary(x => x.ModuleId, x => x.i, StringComparer.Ordinal);
        blocks.Add(new Diagram(drawn.Select(a => (a.Module, a.Wave)).ToList(),
            m.Dependencies.Select(d => (index[d.From], index[d.To])).ToList()));
    }

    const string SeamCaveat =
        "Groups of types that refer to each other more than to the rest, as places where a part might be split out. They are " +
        "suggestions to check, not a design: visiting the same code in another order can group some types differently, so " +
        "each group shows how much of it held together. Only references the audit could resolve count.";

    public static List<Block> Seams(ReportModel m)
    {
        var blocks = new List<Block> { new Heading(2, "Candidate seams") };
        if (m.Seams is not { } seams)
        {
            blocks.Add(new Paragraph("Not looked for: this scan was analyzed by an earlier version. Run analyze again."));
            return blocks;
        }

        blocks.Add(new Paragraph(SeamCaveat));
        var data = seams.UsesTables
            ? "Types that use the same table are drawn together."
            : "They ignore data: which code shares a table is not known here, and shared data often decides where a split can be made.";
        var tests = seams.TestModules.Count > 0 ? $" Left out as tests: {string.Join(", ", seams.TestModules)}." : "";
        blocks.Add(new Paragraph($"Types in a listed group: {Text(seams.Grouped)} of {Text(seams.Types)}. {data}{tests}", Strong: true));

        blocks.Add(new Heading(3, $"Groups ({Text(seams.Groups.Count)})"));
        if (seams.Groups.Count == 0) blocks.Add(new Paragraph("No group of four or more types was found."));
        else
        {
            string[] headers = ["Group", "Types", "Modules", "Main types", "References inside", "References out", "Held together"];
            var rows = seams.Groups.Select(g => new[]
            {
                Text(g.Number), Text(g.Types), string.Join('\n', g.Modules), string.Join('\n', g.MainTypes),
                Text(g.Inside), Text(g.Across), $"{Text(g.HeldTogether)}%",
            }).ToList();
            if (seams.UsesTables)
            {
                headers = [.. headers, "Tables"];
                rows = rows.Zip(seams.Groups, (row, g) => (string[])[.. row,
                    string.Join('\n', g.Tables.Select(t => g.SharedTables.Contains(t) ? $"{t} (also used outside)" : t))]).ToList();
            }

            blocks.Add(new Table(headers, rows));
        }

        if (seams.GroupsHidden > 0) blocks.Add(new Paragraph($"Smaller groups not listed: {Text(seams.GroupsHidden)}."));

        if (seams.Hubs.Count > 0)
        {
            blocks.Add(new Heading(3, $"Used too widely to group ({Text(seams.Hubs.Count)})"));
            blocks.Add(new Paragraph("Set aside before grouping. Any split has to decide what happens to these first."));
            blocks.Add(new Table(["Type or table", "Used by types"], seams.Hubs.Select(h => new[] { h.Name, Text(h.UsedBy) }).ToList()));
        }

        if (seams.Connectors.Count > 0)
        {
            blocks.Add(new Heading(3, "Types that connect groups"));
            blocks.Add(new Table(["Type", "Module", "Groups it touches"],
                seams.Connectors.Select(c => new[] { c.Type, c.Module, Text(c.Groups) }).ToList()));
        }

        return blocks;
    }

    static void Waves(ReportModel m, List<Block> blocks)
    {
        var lines = m.Modules.ToDictionary(x => x.Id, x => x.Loc, StringComparer.Ordinal);

        blocks.Add(new Heading(2, "Wave plan"));
        blocks.Add(new Paragraph(WaveCaveat));
        blocks.Add(new Table(
            ["Wave", "Module", "Effort", "Risk", "Blocker findings", "Lines", "Avg. complexity", "Used by", "Uses", "Coverage", "Unknown"],
            m.Assessments.Select(a => new[]
            {
                Text(a.Wave), a.Cycle > 0 ? $"{a.Module}\nin a cycle" : a.Module,
                $"{a.Effort} ({a.EffortScore})", $"{a.Risk} ({a.RiskScore})", a.Blockers,
                lines[a.ModuleId], a.Complexity, a.FanIn, a.FanOut, a.Coverage, a.Unknown,
            }).ToList()));
        blocks.Add(new Paragraph(m.Scoring));
        blocks.Add(new Paragraph("A file compiled into several modules counts for each of them, and is listed once in the risk register."));
        blocks.Add(new Paragraph("NFR findings change no band and no wave. Findings in files that belong to no module are not counted against any."));
    }

    static void AuditCoverage(ReportModel m, List<Block> blocks)
    {
        blocks.Add(new Heading(2, "Coverage of the audit"));
        blocks.Add(new Paragraph("Findings by the strongest evidence each one has."));
        blocks.Add(new Table(["Confidence", "Findings"], Enum.GetValues<Schema.Confidence>()
            .Select(c => new[] { c.ToString().ToLowerInvariant(), Text(m.Findings.Count(f => f.Evidence.Count > 0 && f.Evidence.Min(e => e.Confidence) == c)) })
            .ToList()));
        if (m.CoverageNotes.Count > 0) blocks.Add(new Bullets(m.CoverageNotes));

        blocks.Add(new Heading(3, $"Not analysed or partly analysed ({m.Diagnostics.Count})"));
        blocks.Add(new Table(["Level", "Unit", "Message"], m.Diagnostics.Select(d => new[] { d.Level, d.Unit, d.Message }).ToList()));
    }

    static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
