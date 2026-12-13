using System.CommandLine;
using System.Diagnostics;
using Audit.Analyzers;
using Audit.Reporting;
using Audit.Schema;
using Audit.Store;
using Audit.Store.Sqlite;
using Audit.Web;

namespace Audit.Cli;

/// <summary>Exit codes: 0 complete, 2 partial (some units were not analysed), 1 failed.</summary>
public static class Commands
{
    const int Ok = 0, Failed = 1, Partial = 2;
    const string ToolVersion = "0.2.0";

    public static RootCommand Build(string? addonFolder = null)
    {
        var addons = Addons.Load(addonFolder ?? Addons.DefaultFolder);
        string[] formats = [.. addons.Formats.Select(f => f.Id), "all"];
        var root = new Argument<DirectoryInfo>("root") { Description = "Folder to audit. It is only read." };
        var db = new Option<string>("--db") { Description = "Database file.", DefaultValueFactory = _ => "audit.db" };
        var scan = new Option<string?>("--scan") { Description = "Scan ID. Defaults to the latest." };
        var outDir = new Option<string>("--out") { Description = "Report folder.", DefaultValueFactory = _ => "audit-report" };
        var config = new Option<FileInfo?>("--config") { Description = "Settings file. Defaults to audit.yml in the audited folder." };
        var format = new Option<string>("--format") { Description = string.Join(", ", formats) + ".", DefaultValueFactory = _ => "all" };
        format.AcceptOnlyFromAmong(formats);

        var port = new Option<int>("--port") { Description = "Port on this machine.", DefaultValueFactory = _ => 5180 };

        Command Make(string name, string description, Func<ParseResult, CancellationToken, Task<int>> run, params object[] symbols)
        {
            var command = new Command(name, description);
            foreach (var symbol in symbols)
                if (symbol is Argument argument) command.Arguments.Add(argument);
                else command.Options.Add((Option)symbol);

            command.SetAction(async (result, ct) =>
            {
                try { return await run(result, ct); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
                    or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
                {
                    Console.Error.WriteLine($"error: {e.Message}");
                    return Failed;
                }
            });
            return command;
        }

        return new RootCommand("Read-only audit of a legacy application estate.")
        {
            Make("scan", "Extract the graph from source, binaries and configuration.",
                async (r, ct) => (await ScanAsync(r.GetValue(root)!, r.GetValue(db)!, r.GetValue(config), addons, ct)).Code, root, db, config),
            Make("analyze", "Match rules against a scan, then plan waves and score modules.",
                (r, ct) => AnalyzeAsync(r.GetValue(db)!, r.GetValue(scan), r.GetValue(config), addons, ct), db, scan, config),
            Make("report", "Write the report for a scan.",
                (r, ct) => ReportAsync(r.GetValue(db)!, r.GetValue(scan), r.GetValue(format)!, r.GetValue(outDir)!, addons, ct), db, scan, format, outDir),
            Make("run", "Scan, analyze and report.", async (r, ct) =>
            {
                var (code, id) = await ScanAsync(r.GetValue(root)!, r.GetValue(db)!, r.GetValue(config), addons, ct);
                if (code == Failed) return Failed;
                if (await AnalyzeAsync(r.GetValue(db)!, id, r.GetValue(config), addons, ct) != Ok) return Failed;
                if (await ReportAsync(r.GetValue(db)!, id, "all", r.GetValue(outDir)!, addons, ct) != Ok) return Failed;
                return code;
            }, root, db, outDir, config),
            Make("ui", "Open the web interface, to run audits and read them. It is served to this machine only.", async (r, ct) =>
            {
                var path = r.GetValue(db)!;
                await WebHost.RunAsync(path, r.GetValue(port), (folder, stop) => AuditAsync(folder, path, addons, stop), addons.Formats, ct, addons.Sections);
                return Ok;
            }, db, port),
        };
    }

    /// <summary>Scan and analyze, as the web interface asks for them. It reads the report from the database.</summary>
    static async Task<AuditResult> AuditAsync(string folder, string db, Addons addons, CancellationToken ct)
    {
        var (code, id) = await ScanAsync(new DirectoryInfo(folder), db, null, addons, ct);
        await AnalyzeAsync(db, id, null, addons, ct);
        return new AuditResult(id!, code == Partial);
    }

    static async Task<(int Code, string? Scan)> ScanAsync(
        DirectoryInfo root, string db, FileInfo? config, Addons addons, CancellationToken ct)
    {
        if (!root.Exists) throw new DirectoryNotFoundException($"Folder not found: {root.FullName}");

        if (config is { Exists: false }) throw new FileNotFoundException($"Settings file not found: {config.FullName}");

        var info = new ScanInfo(root.FullName, DateTimeOffset.UtcNow, ToolVersion, SchemaVersion.Current);
        var file = Path.Combine(Path.GetTempPath(), $"legacyaudit-{Guid.NewGuid():N}.jsonl");
        try
        {
            // Adapters are separate processes (decision 0003).
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
            foreach (var argument in new[] { Path.Combine(AppContext.BaseDirectory, "Audit.Adapter.DotNet.dll"), "extract", "--root", root.FullName, "--out", file })
                start.ArgumentList.Add(argument);
            if (config is not null)
            {
                start.ArgumentList.Add("--config");
                start.ArgumentList.Add(config.FullName);
            }

            if (addons.Folder is not null)
            {
                start.ArgumentList.Add("--addons");
                start.ArgumentList.Add(addons.Folder);
            }

            using var adapter = Process.Start(start) ?? throw new InvalidOperationException("The .NET adapter did not start.");
            try { await adapter.WaitForExitAsync(ct); }
            catch (OperationCanceledException) { adapter.Kill(entireProcessTree: true); throw; }

            if (adapter.ExitCode is not (Ok or Partial))
                throw new InvalidOperationException($"The .NET adapter failed with exit code {adapter.ExitCode}.");

            AdapterOutput output;
            using (var reader = new StreamReader(file)) output = JsonLines.Read(reader);

            await using var store = await SqliteGraphStore.OpenAsync(db, ct);
            var id = await Ingest.RunAsync(store, info, [output], ct);
            Console.WriteLine($"Scan {id.Value}: {output.Nodes.Count} nodes, {output.Edges.Count} edges, {output.Diagnostics.Count} diagnostics.");
            return (adapter.ExitCode, id.Value);
        }
        finally
        {
            File.Delete(file);
        }
    }

    static async Task<(SqliteGraphStore Store, Scan Scan)> OpenAsync(string db, string? id, CancellationToken ct)
    {
        if (!File.Exists(db)) throw new FileNotFoundException($"Database not found: {db}. Run scan first.");
        var store = await SqliteGraphStore.OpenAsync(db, ct);
        var scan = await store.GetScanAsync(id is null ? null : new ScanId(id), ct);
        if (scan is not null) return (store, scan);
        await store.DisposeAsync();
        throw new InvalidDataException(id is null ? "The database holds no scan." : $"Scan not found: {id}");
    }

    static async Task<int> AnalyzeAsync(string db, string? id, FileInfo? config, Addons addons, CancellationToken ct)
    {
        if (config is { Exists: false }) throw new FileNotFoundException($"Settings file not found: {config.FullName}");

        var (store, scan) = await OpenAsync(db, id, ct);
        await using var _ = store;
        string[] folders =
        [
            Path.Combine(AppContext.BaseDirectory, "rules", "dotnet"),
            .. addons.RuleFolders,
            .. RuleSettings.PackFolders(scan.Info.Root, config?.FullName),
        ];
        var count = await Blockers.RunAsync(store, scan.Id, RulePack.LoadAll(folders), ct);
        await Assessment.RunAsync(store, scan.Id, RuleSettings.Scoring(scan.Info.Root, config?.FullName),
            RuleSettings.CoverageFiles(scan.Info.Root, config?.FullName), ct);
        Console.WriteLine($"{count} findings.");
        return Ok;
    }

    static async Task<int> ReportAsync(string db, string? id, string format, string outDir, Addons addons, CancellationToken ct)
    {
        var (store, scan) = await OpenAsync(db, id, ct);
        await using var _ = store;
        var model = await Report.BuildAsync(store, scan, ct, addons.Sections);

        Directory.CreateDirectory(outDir);
        foreach (var writer in addons.Formats.Where(f => format == "all" || f.Id == format))
        {
            var path = Path.GetFullPath(Path.Combine(outDir, $"report.{writer.Id}"));
            await File.WriteAllBytesAsync(path, writer.Write(model), ct);
            Console.WriteLine(path);
        }

        return Ok;
    }
}
