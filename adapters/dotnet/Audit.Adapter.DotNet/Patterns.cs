using System.Text.RegularExpressions;

namespace Audit.Adapter.DotNet;

/// <summary>
/// The name and text heuristics both paths use, so that source and binaries agree. They are
/// indicators: they can miss cases and can be wrong.
/// </summary>
static partial class Patterns
{
    /// <summary>Whether a call, written "Receiver.Method" or "Namespace.Type.Method", records what happened.</summary>
    public static bool Logs(string call) => Logging().IsMatch(call);

    public static bool Sql(string text) => Statement().IsMatch(text);

    /// <summary>
    /// Whether an SQL statement has a value joined into it. The parts are the text in order, with null where
    /// something else is put in. What runs straight into a name, such as a table or parameter prefix in
    /// "{prefix}Posts", is part of that name and not a value.
    /// </summary>
    public static bool SqlWithValue(IReadOnlyList<string?> parts)
    {
        if (!Sql(string.Join(" ", parts.OfType<string>()))) return false;

        for (var i = 0; i < parts.Count; i++)
        {
            if (parts[i] is not null) continue;
            var before = i > 0 ? parts[i - 1] : null;
            var after = parts.Skip(i + 1).FirstOrDefault(p => p is not null);
            // Straight after a quote or a LIKE wildcard it is a value, whatever follows.
            if (after is null || !RestOfName().IsMatch(after) || before is not null && (before.EndsWith('\'') || before.EndsWith('%')))
                return true;
        }

        return false;
    }

    /// <summary>Whether text ends where a value would come next, such as after "=" or "BY ".</summary>
    public static bool AwaitsValue(string text) => ValueFollows().IsMatch(text);

    [GeneratedRegex(@"^([A-Za-z_]|\]?\.[A-Za-z_\[])")]
    private static partial Regex RestOfName();

    [GeneratedRegex(@"[\s=<>(,+%']$")]
    private static partial Regex ValueFollows();

    /// <summary>Whether a method or property of this name hands out a stream over a network connection.</summary>
    public static bool OpensNetworkStream(string member) => member is "GetRequestStream" or "GetResponseStream" or "OutputStream";

    /// <summary>Whether a stream of this type holds its bytes somewhere other than a file.</summary>
    public static bool IsNotAFileStream(string type) => type is "MemoryStream" or "NetworkStream";

    /// <summary>Whether a literal is a secret: a connection string with a password, or any value under a secret name.</summary>
    public static bool Secret(string? name, string value)
    {
        if (PasswordInText().IsMatch(value)) return true;

        // "password" under a field called PasswordKey is the name of a setting, not a password.
        return name is not null && SecretName().IsMatch(name) && !NameOfSetting().IsMatch(name)
            && value.Length > 0 && !value.Contains(' ') && !SecretName().IsMatch(value);
    }

    // "Log" as a word of its own, so that Login, Logout and Catalog are not logging.
    [GeneratedRegex(@"(?<![A-Z])Log(?!in|out|on|off|ic)|(?<![A-Za-z])log(?!in|out|on|off|ic)|[Ll]ogger|[Ll]ogging|\bTrace|\bDebug\.|Console\.|ErrorSignal|ExceptionHandler\.Handle")]
    private static partial Regex Logging();

    [GeneratedRegex(@"^\s*(select\b[\s\S]*?\bfrom\b|insert\s+into\b|update\s+[\w.\[\]]+\s+set\b|delete\s+from\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Statement();

    [GeneratedRegex(@"(password|pwd)\s*=\s*[^;\s{'""]", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordInText();

    [GeneratedRegex(@"password|passwd|pwd|secret|api[-_]?key|account[-_]?key|private[-_]?key|access[-_]?token", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    // The word after the secret word: PasswordKey and SecretName name a setting, ApiKey does not.
    [GeneratedRegex(@"(password|passwd|pwd|secret|api[-_]?key|account[-_]?key|private[-_]?key|access[-_]?token)\w*(name|key|field|label|prompt|message|param|column|header|setting|path|url|regex|pattern|length|policy)$", RegexOptions.IgnoreCase)]
    private static partial Regex NameOfSetting();
}
