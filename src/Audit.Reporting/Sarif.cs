using System.Text.Json;
using System.Text.Json.Nodes;
using Audit.Schema;

namespace Audit.Reporting;

public static partial class Report
{
    /// <summary>SARIF 2.1.0. Paths are relative to the scan root, and the root itself is left out.</summary>
    public static string Sarif(ReportModel model)
    {
        var ruleIndex = model.Rules.Select((r, i) => (r.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);

        static JsonObject Message(string text) => new() { ["text"] = text };
        static string Level(string severity) => severity switch
        {
            "Blocker" or "High" => "error",
            "Medium" => "warning",
            _ => "note",
        };

        var rules = model.Rules.Select(r => (JsonNode)new JsonObject
        {
            ["id"] = r.Id,
            ["shortDescription"] = Message(r.Title),
            ["help"] = Message(r.Remediation.Length > 0 ? r.Remediation : r.Title),
            ["defaultConfiguration"] = new JsonObject { ["level"] = Level(r.Severity) },
            ["properties"] = new JsonObject { ["family"] = r.Family, ["category"] = r.Category },
        });

        var results = model.Findings.Select(f => (JsonNode)new JsonObject
        {
            ["ruleId"] = f.RuleId,
            ["ruleIndex"] = ruleIndex[f.RuleId],
            ["level"] = Level(f.Severity),
            ["message"] = Message($"{f.Title}: {f.Affected}{(f.Matched.Length > 0 ? $" ({f.Matched})" : "")}"),
            ["locations"] = new JsonArray([.. f.Evidence.Select(SarifLocation).DistinctBy(l => l.ToJsonString())]),
            ["partialFingerprints"] = new JsonObject { ["legacyAudit/v1"] = f.Fingerprint },
            ["properties"] = new JsonObject
            {
                ["severity"] = f.Severity,
                ["confidence"] = f.Evidence.Count == 0 ? "unknown" : f.Evidence.Min(e => e.Confidence).ToString().ToLowerInvariant(),
            },
        });

        // So that a consumer can tell "nothing found" from "not looked at".
        var notifications = model.Diagnostics.Select(d => (JsonNode)new JsonObject
        {
            ["level"] = d.Level is "error" or "warning" ? d.Level : "note",
            ["message"] = Message($"{d.Unit}: {d.Message}"),
        });

        return new JsonObject
        {
            ["$schema"] = "https://json.schemastore.org/sarif-2.1.0.json",
            ["version"] = "2.1.0",
            ["runs"] = new JsonArray(new JsonObject
            {
                ["tool"] = new JsonObject
                {
                    ["driver"] = new JsonObject
                    {
                        ["name"] = "LegacyAudit",
                        ["version"] = model.Scan.Info.ToolVersion,
                        ["rules"] = new JsonArray([.. rules]),
                    },
                },
                ["invocations"] = new JsonArray(new JsonObject
                {
                    ["executionSuccessful"] = true,
                    ["toolExecutionNotifications"] = new JsonArray([.. notifications]),
                }),
                ["results"] = new JsonArray([.. results]),
            }),
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Compiled code has no file and line to point at, so it is named instead.</summary>
    static JsonNode SarifLocation(Evidence evidence)
    {
        if (evidence.Confidence == Confidence.Binary || evidence.Member is not null)
            return new JsonObject
            {
                ["logicalLocations"] = new JsonArray(new JsonObject
                {
                    ["fullyQualifiedName"] = evidence.Member is null ? evidence.File : $"{evidence.File}: {evidence.Member}",
                }),
            };

        var physical = new JsonObject
        {
            ["artifactLocation"] = new JsonObject
            {
                ["uri"] = string.Join('/', evidence.File.Split('/').Select(Uri.EscapeDataString)),
                ["uriBaseId"] = "SRCROOT",
            },
        };
        if (evidence.Line > 0)
            physical["region"] = new JsonObject { ["startLine"] = evidence.Line, ["startColumn"] = Math.Max(1, evidence.Column) };
        return new JsonObject { ["physicalLocation"] = physical };
    }
}
