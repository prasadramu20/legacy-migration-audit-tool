using System.Security.Cryptography;
using System.Text;

namespace Audit.Schema;

/// <summary>Stable IDs. File paths and line numbers are never part of them.</summary>
public static class Identity
{
    public static string NodeId(NodeType type, params string[] logicalKey) =>
        $"{Prefix(type)}:{Hash([type.ToString(), .. logicalKey])}";

    /// <summary>Identifies the same finding across scans. Excludes scan, lines, message and rule version.</summary>
    public static string Fingerprint(string ruleId, string affectedNodeId, string matchKey) =>
        Hash([ruleId, affectedNodeId, matchKey]);

    static string Prefix(NodeType type) => type switch
    {
        NodeType.Module => "m",
        NodeType.Type => "t",
        NodeType.Method => "f",
        NodeType.ExternalApi => "x",
        NodeType.Finding => "n",
        NodeType.Rule => "r",
        _ => type.ToString().ToLowerInvariant(),
    };

    static string Hash(string[] parts)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', parts)));
        return Convert.ToHexStringLower(bytes.AsSpan(0, 16));
    }
}
