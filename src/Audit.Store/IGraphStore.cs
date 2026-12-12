using Audit.Schema;

namespace Audit.Store;

public readonly record struct ScanId(string Value);

public sealed record ScanInfo(string Root, DateTimeOffset StartedUtc, string ToolVersion, string SchemaVersion);

public sealed record Scan(ScanId Id, ScanInfo Info);

public interface IGraphStore
{
    Task<ScanId> BeginScanAsync(ScanInfo info, CancellationToken ct = default);

    /// <summary>The named scan, or the latest one.</summary>
    Task<Scan?> GetScanAsync(ScanId? scan = null, CancellationToken ct = default);

    /// <summary>Every scan, latest first.</summary>
    Task<IReadOnlyList<Scan>> GetScansAsync(CancellationToken ct = default);

    Task AddNodesAsync(ScanId scan, IEnumerable<Node> nodes, CancellationToken ct = default);
    Task AddEdgesAsync(ScanId scan, IEnumerable<Edge> edges, CancellationToken ct = default);
    Task AddDiagnosticsAsync(ScanId scan, IEnumerable<Diagnostic> diagnostics, CancellationToken ct = default);

    /// <summary>Removes the nodes of one type, with their edges and evidence, so a stage can be rerun.</summary>
    Task RemoveNodesAsync(ScanId scan, NodeType type, CancellationToken ct = default);

    IAsyncEnumerable<Node> GetNodesAsync(ScanId scan, NodeType? type = null, CancellationToken ct = default);
    IAsyncEnumerable<Edge> GetEdgesAsync(ScanId scan, EdgeType? type = null, CancellationToken ct = default);
    Task<IReadOnlyList<Diagnostic>> GetDiagnosticsAsync(ScanId scan, CancellationToken ct = default);
}
