using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Audit.Reporting;
using Audit.Store;
using Audit.Store.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Audit.Web;

/// <summary>
/// Serves the web interface (decisions 0012 and 0013), to this machine only. All it can change is to add an audit:
/// it binds to the loopback address and refuses any other Host name, so that a web page elsewhere
/// cannot reach it by pointing its own name at 127.0.0.1.
/// </summary>
public static class WebHost
{
    public static async Task RunAsync(
        string db, int port, AuditRunner audit, IReadOnlyList<IReportFormat> formats, CancellationToken ct = default,
        IReadOnlyList<IReportSection>? sections = null)
    {
        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        await using var app = Build(db, port, audit: audit, key: key, formats: formats, sections: sections);
        await app.StartAsync(ct);
        Console.WriteLine($"Web interface: {app.Urls.First()}/?key={key}  (Ctrl+C to stop)");
        Console.WriteLine("The key lets the page run audits. Do not share the address.");
        await app.WaitForShutdownAsync(ct);
    }

    /// <param name="port">0 takes any free port.</param>
    /// <param name="audit">Without it, and a key, audits cannot be started.</param>
    public static WebApplication Build(string db, int port, string? webRoot = null, AuditRunner? audit = null, string key = "",
        IReadOnlyList<IReportFormat>? formats = null, IReadOnlyList<IReportSection>? sections = null)
    {
        webRoot ??= Path.Combine(AppContext.BaseDirectory, "wwwroot");

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port));
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers.CacheControl = "no-store";

            if (context.Request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
            else if (context.Request.Method is not ("GET" or "HEAD") && !IsStartingAnAudit(context.Request))
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            else
            {
                // Nothing is loaded from elsewhere. The report in its frame carries a stricter policy of its own.
                headers.ContentSecurityPolicy =
                    "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'self'; base-uri 'none'";
                await next();
            }
        });

        MapApi(app, db, formats ?? ReportFormat.BuiltIn, sections ?? []);
        Audits.Map(app, key.Length > 0 ? audit : null, key);

        if (File.Exists(Path.Combine(webRoot, "index.html")))
        {
            var files = new PhysicalFileProvider(Path.GetFullPath(webRoot));
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
        }
        else
        {
            app.MapGet("/", () => Results.Text(
                "The web interface has not been built. Run \"npm install\" and \"npm run build\" in the ui folder, then start again.",
                statusCode: StatusCodes.Status503ServiceUnavailable));
        }

        return app;
    }

    // A page elsewhere cannot send the key header without a preflight, which is never answered.
    static bool IsStartingAnAudit(HttpRequest request) =>
        request.Method == "POST" && request.Path.Equals(Audits.Path) &&
        (request.Headers.Origin.ToString() is "" ||
         Uri.TryCreate(request.Headers.Origin, UriKind.Absolute, out var origin) && origin.IsLoopback);

    static void MapApi(
        WebApplication app, string db, IReadOnlyList<IReportFormat> formats, IReadOnlyList<IReportSection> sections)
    {
        app.MapGet("/api/formats", () => formats.Select(f => new FormatDto(f.Id, f.Name, f.Use, f.Preview)));

        app.MapGet("/api/scans", async (CancellationToken ct) =>
        {
            await using var store = await SqliteGraphStore.OpenAsync(db, ct);
            return Results.Ok((await store.GetScansAsync(ct))
                .Select(s => new ScanDto(s.Id.Value, s.Info.Root, s.Info.StartedUtc, s.Info.ToolVersion)));
        });

        app.MapGet("/api/scans/{id}", (string id, CancellationToken ct) =>
            WithReportAsync(db, id, sections, model => Results.Ok(ReportDto.From(model)), ct));

        app.MapGet("/api/scans/{id}/report.{format}", (string id, string format, bool? inline, CancellationToken ct) =>
            WithReportAsync(db, id, sections, model =>
            {
                if (formats.FirstOrDefault(f => f.Id == format) is not { } writer) return Results.NotFound();
                var content = writer.Write(model);

                // Only a format that can be shown in the page is sent without a file name, to preview and print it.
                if (inline == true && writer.Preview) return Results.Bytes(content, writer.ContentType);
                var name = FormattableString.Invariant($"migration-audit-{model.Scan.Info.StartedUtc:yyyyMMdd-HHmm}.{format}");
                return Results.File(content, writer.ContentType, name);
            }, ct));

        app.Map("/api/{**rest}", () => Results.NotFound());
    }

    static async Task<IResult> WithReportAsync(
        string db, string id, IReadOnlyList<IReportSection> sections, Func<ReportModel, IResult> result, CancellationToken ct)
    {
        await using var store = await SqliteGraphStore.OpenAsync(db, ct);
        if (await store.GetScanAsync(new ScanId(id), ct) is not { } scan) return Results.NotFound();
        try
        {
            return result(await Report.BuildAsync(store, scan, ct, sections));
        }
        catch (InvalidDataException e)
        {
            // A scan that was not analyzed must not look like one with no findings.
            return Results.Problem(e.Message, statusCode: StatusCodes.Status409Conflict);
        }
        catch (InvalidOperationException e)
        {
            return Results.Problem(e.Message, statusCode: StatusCodes.Status500InternalServerError);
        }
    }
}

public sealed record ScanDto(string Id, string Root, DateTimeOffset StartedUtc, string ToolVersion);

public sealed record FormatDto(string Id, string Name, string Use, bool Preview);

public sealed record DependencyDto(string From, string To);

public sealed record ReportDto(
    ScanDto Scan,
    string RulePacks,
    IReadOnlyList<ReportRule> Rules,
    IReadOnlyList<ReportModule> Modules,
    int TypeCount,
    int MethodCount,
    IReadOnlyList<DependencyDto> Dependencies,
    IReadOnlyList<ReportAssessment> Assessments,
    string Scoring,
    IReadOnlyList<string> CoverageNotes,
    IReadOnlyList<ReportDataStore> DataStores,
    IReadOnlyList<ReportEndpoint> Endpoints,
    IReadOnlyList<ReportPackage> Packages,
    IReadOnlyList<ReportLibrary> Libraries,
    IReadOnlyList<ReportFinding> Findings,
    IReadOnlyList<string> NotAssessed,
    IReadOnlyList<Audit.Schema.Diagnostic> Diagnostics,
    IReadOnlyList<BlockDto> Added,
    IReadOnlyList<BlockDto> Seams)
{
    public static ReportDto From(ReportModel m) => new(
        new ScanDto(m.Scan.Id.Value, m.Scan.Info.Root, m.Scan.Info.StartedUtc, m.Scan.Info.ToolVersion),
        m.RulePacks, m.Rules, m.Modules, m.TypeCount, m.MethodCount,
        [.. m.Dependencies.Select(d => new DependencyDto(d.From, d.To))],
        m.Assessments, m.Scoring, m.CoverageNotes, m.DataStores, m.Endpoints, m.Packages, m.Libraries, m.Findings, m.NotAssessed, m.Diagnostics,
        [.. m.Added.Select(BlockDto.From)],
        [.. Report.Seams(m).Concat(m.BesideDependencies).Select(BlockDto.From)]);
}

/// <summary>A piece of an added section. The page draws it without knowing what the section is about.</summary>
public sealed record BlockDto(
    string Kind, int Level, string? Text, IReadOnlyList<string>? Headers, IReadOnlyList<string[]>? Rows, IReadOnlyList<string>? Items)
{
    public static BlockDto From(Report.Block block) => block switch
    {
        Report.Heading h => new("heading", h.Level, h.Text, null, null, null),
        Report.Paragraph p => new("paragraph", p.Strong ? 1 : 0, p.Text, null, null, null),
        Report.Table t => new("table", 0, null, t.Headers, t.Rows, null),
        Report.Bullets b => new("bullets", 0, null, null, null, b.Items),
        // A diagram is drawn only in the reports.
        _ => new("paragraph", 0, "A diagram is shown in the exported report.", null, null, null),
    };
}
