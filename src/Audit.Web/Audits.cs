using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Audit.Web;

/// <summary>Scans, analyzes and stores one folder. The command line supplies it.</summary>
public delegate Task<AuditResult> AuditRunner(string root, CancellationToken ct);

/// <param name="Partial">True if some units could not be analysed.</param>
public sealed record AuditResult(string ScanId, bool Partial);

/// <summary>The last audit started from the web interface. State is idle, running, done or failed.</summary>
public sealed record AuditStatus(string State, string? Root = null, string? ScanId = null, bool Partial = false, string? Error = null);

public sealed record AuditRequest(string? Root);

public sealed record FolderList(string Path, string? Parent, IReadOnlyList<string> Folders);

/// <summary>
/// Starting an audit makes the tool read a folder of this machine and show what it found, so it asks
/// for a key that only the person who started the host was shown (decision 0013).
/// </summary>
static class Audits
{
    public const string Path = "/api/audits";
    const string KeyHeader = "X-Audit-Key";

    public static void Map(WebApplication app, AuditRunner? runner, string key)
    {
        var gate = new Lock();
        var status = new AuditStatus("idle");
        var stopping = app.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        var expected = Encoding.UTF8.GetBytes(key);

        bool Allowed(HttpRequest request) =>
            runner is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(request.Headers[KeyHeader].ToString()), expected);

        app.MapGet(Path, (HttpRequest request) =>
        {
            if (!Allowed(request)) return Refused();
            lock (gate) return Results.Ok(status);
        });

        app.MapPost(Path, (AuditRequest body, HttpRequest request) =>
        {
            if (!Allowed(request)) return Refused();

            var root = body.Root?.Trim().Trim('"') ?? "";
            if (!System.IO.Path.IsPathFullyQualified(root) || !Directory.Exists(root))
                return Results.Problem("Give the full path of a folder on this machine.", statusCode: StatusCodes.Status400BadRequest);

            lock (gate)
            {
                // One at a time: audits share the database.
                if (status.State == "running")
                    return Results.Problem($"An audit of {status.Root} is still running.", statusCode: StatusCodes.Status409Conflict);
                status = new AuditStatus("running", root);
            }

            _ = Task.Run(async () =>
            {
                AuditStatus ended;
                try
                {
                    var result = await runner!(root, stopping);
                    ended = new AuditStatus("done", root, result.ScanId, result.Partial);
                }
                catch (Exception e)
                {
                    // Nothing awaits this task, so every failure has to end up where it can be seen.
                    Console.Error.WriteLine($"error: {e.Message}");
                    ended = new AuditStatus("failed", root, Error: e.Message);
                }

                lock (gate) status = ended;
            });

            return Results.Accepted(Path, new AuditStatus("running", root));
        });

        // For choosing a folder. A browser cannot tell a server the path of a folder picked in its own dialog.
        app.MapGet("/api/folders", (string? path, HttpRequest request) =>
        {
            if (!Allowed(request)) return Refused();

            if (string.IsNullOrWhiteSpace(path))
                return Results.Ok(new FolderList("", null, [.. Directory.GetLogicalDrives()]));
            if (!System.IO.Path.IsPathFullyQualified(path) || !Directory.Exists(path))
                return Results.Problem("Folder not found.", statusCode: StatusCodes.Status404NotFound);

            var full = System.IO.Path.GetFullPath(path);
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            var folders = Directory.EnumerateDirectories(full, "*", options).Order(StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(new FolderList(full, Directory.GetParent(full)?.FullName ?? "", folders));
        });
    }

    static IResult Refused() => Results.Problem(
        "To run audits, open the address that the ui command printed in your terminal. It holds a key.",
        statusCode: StatusCodes.Status401Unauthorized);
}
