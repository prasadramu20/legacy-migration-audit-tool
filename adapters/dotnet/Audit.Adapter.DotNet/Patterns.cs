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
