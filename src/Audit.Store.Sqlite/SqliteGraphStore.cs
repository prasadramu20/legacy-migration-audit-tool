using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Audit.Schema;
using Microsoft.Data.Sqlite;

namespace Audit.Store.Sqlite;

public sealed class SqliteGraphStore : IGraphStore, IAsyncDisposable
{
    readonly SqliteConnection _connection;

    SqliteGraphStore(SqliteConnection connection) => _connection = connection;

    /// <param name="path">A file path, or ":memory:".</param>
    public static async Task<SqliteGraphStore> OpenAsync(string path, CancellationToken ct = default)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false };
        var connection = new SqliteConnection(builder.ConnectionString);
        await connection.OpenAsync(ct);
        var store = new SqliteGraphStore(connection);
        await store.ExecuteAsync("""
            PRAGMA cache_size = -65536; -- 64 MB: large scans write random keys into three indexes.
            CREATE TABLE IF NOT EXISTS scan (
              id TEXT PRIMARY KEY, root TEXT NOT NULL, started_utc TEXT NOT NULL,
              tool_version TEXT NOT NULL, schema_version TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS node (
              scan_id TEXT NOT NULL REFERENCES scan(id),
              id TEXT NOT NULL, type TEXT NOT NULL, name TEXT NOT NULL, props_json TEXT NOT NULL,
              PRIMARY KEY (scan_id, id));
            CREATE TABLE IF NOT EXISTS edge (
              scan_id TEXT NOT NULL REFERENCES scan(id),
              from_id TEXT NOT NULL, type TEXT NOT NULL, to_id TEXT NOT NULL,
              PRIMARY KEY (scan_id, from_id, type, to_id));
            CREATE TABLE IF NOT EXISTS evidence (
              scan_id TEXT NOT NULL, subject_id TEXT NOT NULL,
              file TEXT NOT NULL, line INTEGER NOT NULL, col INTEGER NOT NULL, member TEXT, confidence TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS diagnostic (
              scan_id TEXT NOT NULL, level TEXT NOT NULL, unit TEXT NOT NULL, message TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_node_type ON node (scan_id, type);
            CREATE INDEX IF NOT EXISTS ix_edge_to ON edge (scan_id, to_id, type);
            CREATE INDEX IF NOT EXISTS ix_evidence_subject ON evidence (scan_id, subject_id);
            """, ct);
        return store;
    }

    public async Task<ScanId> BeginScanAsync(ScanInfo info, CancellationToken ct = default)
    {
        var id = new ScanId(Guid.CreateVersion7().ToString("N"));
        await ExecuteAsync("INSERT INTO scan VALUES ($1, $2, $3, $4, $5)", ct,
            id.Value, info.Root, info.StartedUtc.ToString("O", CultureInfo.InvariantCulture), info.ToolVersion, info.SchemaVersion);
        return id;
    }

    public async Task<Scan?> GetScanAsync(ScanId? scan = null, CancellationToken ct = default)
    {
        // The latest scan is the last one inserted.
        await using var command = Command(
            "SELECT id, root, started_utc, tool_version, schema_version FROM scan " +
            "WHERE $1 IS NULL OR id = $1 ORDER BY rowid DESC LIMIT 1", scan?.Value);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadScan(reader) : null;
    }

    public async Task<IReadOnlyList<Scan>> GetScansAsync(CancellationToken ct = default)
    {
        await using var command = Command("SELECT id, root, started_utc, tool_version, schema_version FROM scan ORDER BY rowid DESC");
        await using var reader = await command.ExecuteReaderAsync(ct);
        var scans = new List<Scan>();
        while (await reader.ReadAsync(ct)) scans.Add(ReadScan(reader));
        return scans;
    }

    static Scan ReadScan(SqliteDataReader reader) => new(new ScanId(reader.GetString(0)), new ScanInfo(reader.GetString(1),
        DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture), reader.GetString(3), reader.GetString(4)));

    public Task AddNodesAsync(ScanId scan, IEnumerable<Node> nodes, CancellationToken ct = default) => InTransactionAsync(async () =>
    {
        await using var insert = Insert("node", 5);
        await using var evidence = Insert("evidence", 7);
        foreach (var node in nodes)
        {
            await RunAsync(insert, ct, scan.Value, node.Id, node.Type.ToString(), node.Name, JsonSerializer.Serialize(node.Props));
            await AddEvidenceAsync(evidence, scan, node.Id, node.Evidence, ct);
        }
    }, ct);

    public Task AddEdgesAsync(ScanId scan, IEnumerable<Edge> edges, CancellationToken ct = default) => InTransactionAsync(async () =>
    {
        await using var insert = Insert("edge", 4, "OR IGNORE");
        await using var evidence = Insert("evidence", 7);
        foreach (var edge in edges)
        {
            await RunAsync(insert, ct, scan.Value, edge.From, edge.Type.ToString(), edge.To);
            await AddEvidenceAsync(evidence, scan, edge.Key, edge.Evidence, ct);
        }
    }, ct);

    public Task AddDiagnosticsAsync(ScanId scan, IEnumerable<Diagnostic> diagnostics, CancellationToken ct = default) => InTransactionAsync(async () =>
    {
        await using var insert = Insert("diagnostic", 4);
        foreach (var d in diagnostics) await RunAsync(insert, ct, scan.Value, d.Level, d.Unit, d.Message);
    }, ct);

    public Task RemoveNodesAsync(ScanId scan, NodeType type, CancellationToken ct = default) => InTransactionAsync(async () =>
    {
        const string ids = "(SELECT id FROM node WHERE scan_id = $1 AND type = $2)";
        await ExecuteAsync($"""
            DELETE FROM evidence WHERE scan_id = $1 AND (subject_id IN {ids} OR subject_id IN
              (SELECT from_id || '|' || type || '|' || to_id FROM edge WHERE scan_id = $1 AND (from_id IN {ids} OR to_id IN {ids})));
            DELETE FROM edge WHERE scan_id = $1 AND (from_id IN {ids} OR to_id IN {ids});
            DELETE FROM node WHERE scan_id = $1 AND type = $2;
            """, ct, scan.Value, type.ToString());
    }, ct);

    public async IAsyncEnumerable<Node> GetNodesAsync(ScanId scan, NodeType? type = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var evidence = await EvidenceAsync(scan, ofEdges: false, ct);
        await using var command = Command(
            "SELECT id, type, name, props_json FROM node WHERE scan_id = $1 AND ($2 IS NULL OR type = $2) ORDER BY id",
            scan.Value, type?.ToString());
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var id = reader.GetString(0);
            yield return new Node(Enum.Parse<NodeType>(reader.GetString(1)), id, reader.GetString(2),
                JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(3))!, [.. evidence[id]]);
        }
    }

    public async IAsyncEnumerable<Edge> GetEdgesAsync(ScanId scan, EdgeType? type = null, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var evidence = await EvidenceAsync(scan, ofEdges: true, ct);
        await using var command = Command(
            "SELECT from_id, type, to_id FROM edge WHERE scan_id = $1 AND ($2 IS NULL OR type = $2) ORDER BY from_id, type, to_id",
            scan.Value, type?.ToString());
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            // Stored type names match EdgeType, so the evidence key can be rebuilt from the row.
            var edge = new Edge(Enum.Parse<EdgeType>(reader.GetString(1)), reader.GetString(0), reader.GetString(2), []);
            yield return edge with { Evidence = [.. evidence[edge.Key]] };
        }
    }

    public async Task<IReadOnlyList<Diagnostic>> GetDiagnosticsAsync(ScanId scan, CancellationToken ct = default)
    {
        await using var command = Command("SELECT level, unit, message FROM diagnostic WHERE scan_id = $1 ORDER BY rowid", scan.Value);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<Diagnostic>();
        while (await reader.ReadAsync(ct)) result.Add(new Diagnostic(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        return result;
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    static async Task AddEvidenceAsync(
        SqliteCommand insert, ScanId scan, string subject, IReadOnlyList<Evidence> evidence, CancellationToken ct)
    {
        foreach (var e in evidence)
            await RunAsync(insert, ct, scan.Value, subject, e.File, e.Line, e.Column, e.Member, e.Confidence.ToString());
    }

    // Analyzers load the whole graph (decision 0005), so reading all evidence at once is fine.
    async Task<ILookup<string, Evidence>> EvidenceAsync(ScanId scan, bool ofEdges, CancellationToken ct)
    {
        await using var command = Command(
            // The subject of an edge is its key, which holds '|'. A node ID never does.
            "SELECT subject_id, file, line, col, member, confidence FROM evidence " +
            "WHERE scan_id = $1 AND (instr(subject_id, '|') > 0) = $2 ORDER BY rowid", scan.Value, ofEdges);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<(string Subject, Evidence Evidence)>();
        while (await reader.ReadAsync(ct))
            rows.Add((reader.GetString(0), new Evidence(reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3),
                Enum.Parse<Confidence>(reader.GetString(5)), reader.IsDBNull(4) ? null : reader.GetString(4))));
        return rows.ToLookup(r => r.Subject, r => r.Evidence, StringComparer.Ordinal);
    }

    async Task InTransactionAsync(Func<Task> work, CancellationToken ct)
    {
        await ExecuteAsync("BEGIN", ct);
        try
        {
            await work();
            await ExecuteAsync("COMMIT", ct);
        }
        catch
        {
            await ExecuteAsync("ROLLBACK", CancellationToken.None);
            throw;
        }
    }

    SqliteCommand Command(string sql, params object?[] args)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < args.Length; i++) command.Parameters.AddWithValue($"${i + 1}", args[i] ?? DBNull.Value);
        return command;
    }

    /// <summary>A command that inserts one row, prepared once for a bulk insert.</summary>
    SqliteCommand Insert(string table, int columns, string option = "")
    {
        var values = Enumerable.Range(1, columns).Select(i => $"${i}");
        var command = _connection.CreateCommand();
        command.CommandText = $"INSERT {option} INTO {table} VALUES ({string.Join(", ", values)})";
        for (var i = 1; i <= columns; i++) command.Parameters.Add(new SqliteParameter { ParameterName = $"${i}" });
        return command;
    }

    static async Task RunAsync(SqliteCommand command, CancellationToken ct, params object?[] args)
    {
        for (var i = 0; i < args.Length; i++) command.Parameters[i].Value = args[i] ?? DBNull.Value;
        await command.ExecuteNonQueryAsync(ct);
    }

    async Task ExecuteAsync(string sql, CancellationToken ct, params object?[] args)
    {
        await using var command = Command(sql, args);
        await command.ExecuteNonQueryAsync(ct);
    }
}
