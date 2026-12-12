using System.Text.RegularExpressions;

namespace Audit.Adapter.DotNet;

/// <summary>Code written in a web service or handler file itself, below its directive, instead of behind it.</summary>
static partial class InlineCode
{
    public static bool CanHold(string path) => Path.GetExtension(path).ToLowerInvariant() is ".asmx" or ".ashx" or ".svc";

    /// <returns>
    /// The code, with everything else blanked so that line numbers still match the file, or null when the file
    /// holds none. The flag says whether it is C#.
    /// </returns>
    public static (string? Code, bool CSharp) Read(string path)
    {
        var text = File.ReadAllText(path);
        var code = Markup().Replace(text, m => NotNewLine().Replace(m.Value, " "));
        return string.IsNullOrWhiteSpace(code) ? (null, false) : (code, CSharpLanguage().IsMatch(text));
    }

    // Server comments and directives.
    [GeneratedRegex(@"<%--.*?--%>|<%@.*?%>", RegexOptions.Singleline)]
    private static partial Regex Markup();

    [GeneratedRegex(@"[^\r\n]")]
    private static partial Regex NotNewLine();

    [GeneratedRegex(@"<%@[^>]*?\bLanguage\s*=\s*[""'](C#|CS|CSharp)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex CSharpLanguage();
}
