using System.Text;
using System.Text.RegularExpressions;

namespace Audit.Adapter.DotNet;

/// <summary>
/// The tables and procedures that whole or partial SQL names, found from the words around each name. It does
/// not parse SQL, so that T-SQL, Oracle and fragments are all read. A part of the string that is set at run
/// time is passed in as <see cref="Hole"/>.
/// </summary>
static partial class SqlText
{
    public const char Hole = '\u0001';

    public enum Kind { Read, Write, Call }

    /// <param name="Name">Null when the code does not show it.</param>
    /// <param name="Prefixed">A part set at run time comes before the name, as in "{prefix}Posts".</param>
    public sealed record Use(Kind Kind, string? Name, bool Prefixed = false);

    sealed record Token(string Text, bool Name, bool Glued)
    {
        public bool Is(string word) => !Glued && Text.Equals(word, StringComparison.OrdinalIgnoreCase);
    }

    static readonly HashSet<string> Starts = new(StringComparer.OrdinalIgnoreCase)
        { "SELECT", "INSERT", "UPDATE", "DELETE", "MERGE", "TRUNCATE", "WITH", "EXEC", "EXECUTE", "BEGIN", "DECLARE", "IF", "SET" };

    // Starts of a fragment. Only in capitals, or prose such as "from the list" would count.
    static readonly HashSet<string> Fragments = new(StringComparer.Ordinal)
        { "FROM", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "INTO", "UNION", "WHERE" };

    // Words that can follow a table, and so are neither a table nor an alias.
    static readonly HashSet<string> Clause = new(StringComparer.OrdinalIgnoreCase)
    {
        "WHERE", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "OUTER", "ON", "GROUP", "ORDER", "HAVING", "UNION", "MINUS",
        "INTERSECT", "EXCEPT", "SET", "VALUES", "SELECT", "OUTPUT", "USING", "WHEN", "PIVOT", "UNPIVOT", "CONNECT", "START",
        "FOR", "OPTION", "OFFSET", "FETCH", "LIMIT", "DEFAULT", "WITH", "FROM", "INSERT", "UPDATE", "DELETE", "END", "ELSE",
    };

    // string.Format places are parts set at run time.
    [GeneratedRegex(@"\{\d+(,[^{}]*)?(:[^{}]*)?\}")]
    private static partial Regex Placeholder();

    public static IReadOnlyList<Use> Read(string sql)
    {
        var t = Tokens(Placeholder().Replace(sql, Hole.ToString()));
        var uses = new List<Use>();
        var first = t.FindIndex(x => x.Text != "(");
        if (first < 0 || !Starts.Contains(t[first].Text) && !Fragments.Contains(t[first].Text)) return uses;

        var local = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // WITH names
        var aliases = new Dictionary<string, Use>(StringComparer.OrdinalIgnoreCase);
        var deleted = new List<string>(); // DELETE name FROM, where the name may be an alias
        var calls = new Stack<bool>(); // whether each open bracket belongs to a function, whose FROM is not a clause

        for (var i = 0; i + 2 < t.Count; i++)
            if (t[i].Name && t[i + 1].Is("AS") && t[i + 2].Text == "(" && (i == first + 1 || i > 0 && t[i - 1].Text == ","))
                local.Add(t[i].Text);

        bool Seen(string word, int before) => t.Take(before).Any(x => x.Is(word));

        // UPDATE is followed by SET and an assignment, unless the string stops before it gets there.
        bool Assigns(int update)
        {
            var set = t.FindIndex(update + 1, x => x.Is("SET"));
            if (set < 0) return update + 2 >= t.Count && t[update].Text == "UPDATE" || t.Skip(update).Any(x => x.Text.Contains(Hole));
            return set + 2 >= t.Count || t[set + 2].Text == "=" || t[set + 1].Text.Contains(Hole);
        }

        void Target(int i, Kind kind, bool list, bool columns = false)
        {
            while (i < t.Count && (t[i].Is("TOP") || t[i].Is("ONLY"))) i++;
            if (i >= t.Count || !t[i].Name) return;

            var name = t[i].Text;
            var next = i + 1;
            var link = name.IndexOf('@', 1); // Oracle database link
            if (link > 0) name = name[..link];

            var prefixed = name.Length > 1 && name[0] == Hole && name.IndexOf(Hole, 1) < 0;
            if (prefixed) name = name[1..];
            var unknown = name.Contains(Hole) || next < t.Count && t[next].Glued && t[next].Text.Contains(Hole);
            var ignored = !unknown && (name[0] is '@' or '#' or ':' || char.IsDigit(name[0]) || Clause.Contains(name)
                || local.Contains(name) || name.Equals("dual", StringComparison.OrdinalIgnoreCase));

            // A table function is not a table. After INTO a bracket holds the column list instead.
            if (!columns && next < t.Count && t[next].Text == "(") return;
            if (next < t.Count && t[next].Is("AS")) next++;
            string? alias = null;
            if (next < t.Count && t[next].Name && !Clause.Contains(t[next].Text) && !t[next].Text.Contains(Hole)) alias = t[next++].Text;

            // What follows must be able to follow a table, or this is prose.
            if (next < t.Count && !(t[next].Text is "," or ")" or "(" or ";" || Clause.Contains(t[next].Text) || t[next].Text.Contains(Hole)))
                return;

            if (!ignored)
            {
                var use = new Use(kind, unknown ? null : name, prefixed && !unknown);
                uses.Add(use);
                if (alias is not null) aliases[alias] = use;
            }

            if (list && next < t.Count && t[next].Text == ",") Target(next + 1, kind, list: true);
        }

        for (var i = 0; i < t.Count; i++)
        {
            var x = t[i];
            if (x.Text == "(") { calls.Push(i > 0 && t[i - 1].Name && t[i - 1].Text.ToUpperInvariant() is "EXTRACT" or "TRIM" or "SUBSTRING"); continue; }
            if (x.Text == ")") { if (calls.Count > 0) calls.Pop(); continue; }
            if (!x.Name) continue;

            var previous = i > 0 ? t[i - 1] : null;
            var after = i + 1 < t.Count ? t[i + 1] : null;

            if (x.Is("FROM") && !(calls.Count > 0 && calls.Peek()))
            {
                if (previous?.Is("DELETE") == true) Target(i + 1, Kind.Write, list: false);
                else if (i == first || Seen("SELECT", i)
                    || (t[first].Is("DELETE") || t[first].Is("UPDATE")) && (Seen("WHERE", t.Count) || Seen("JOIN", t.Count)))
                    Target(i + 1, Kind.Read, list: true);
            }
            else if (x.Is("JOIN") || x.Is("APPLY") || x.Is("USING")) Target(i + 1, Kind.Read, list: false);
            else if (x.Is("INTO"))
            {
                if (i == first || previous!.Is("INSERT") || previous.Is("MERGE") || previous.Is("ALL") || previous.Text == ")" || Seen("SELECT", i))
                    Target(i + 1, Kind.Write, list: false, columns: true);
            }
            else if (x.Is("UPDATE"))
            {
                if (previous?.Is("FOR") != true && previous?.Is("THEN") != true && Assigns(i)) Target(i + 1, Kind.Write, list: false);
            }
            else if (x.Is("DELETE") && after is { Name: true } && !after.Is("FROM") && previous?.Is("THEN") != true)
            {
                if (i + 2 < t.Count && t[i + 2].Is("FROM")) deleted.Add(after.Text);
                else if (i + 2 >= t.Count || Seen("WHERE", t.Count)) Target(i + 1, Kind.Write, list: false);
            }
            else if (x.Is("MERGE") && after?.Is("INTO") == false) Target(i + 1, Kind.Write, list: false);
            else if (x.Is("TRUNCATE") && after?.Is("TABLE") == true) Target(i + 2, Kind.Write, list: false);
            else if ((x.Is("EXEC") || x.Is("EXECUTE")) && after is { Name: true } && !after.Text.StartsWith('@'))
                uses.Add(new Use(Kind.Call, after.Text.Contains(Hole) ? null : after.Text));
        }

        // Oracle: BEGIN package.procedure(...); END;
        if (t[first].Is("BEGIN"))
            for (var i = first + 1; i + 1 < t.Count; i++)
                if (t[i].Name && t[i].Text.Contains('.') && t[i + 1].Text == "(" && (t[i - 1].Is("BEGIN") || t[i - 1].Text == ";"))
                    uses.Add(new Use(Kind.Call, t[i].Text));

        // "UPDATE o ... FROM Orders o" and "DELETE o FROM Orders o": o stands for Orders, which is written, not read.
        void Written(Use table)
        {
            uses.Remove(table);
            uses.Add(table with { Kind = Kind.Write });
        }

        foreach (var update in uses.Where(u => u.Kind == Kind.Write && u.Name is not null && aliases.ContainsKey(u.Name)).ToList())
        {
            uses.Remove(update);
            Written(aliases[update.Name!]);
        }

        foreach (var name in deleted)
            if (aliases.GetValueOrDefault(name) is { } table) Written(table);
            else if (uses.Find(u => name.Equals(u.Name, StringComparison.OrdinalIgnoreCase)) is { } named) Written(named);

        return uses.Distinct().ToList();
    }

    static List<Token> Tokens(string sql)
    {
        var tokens = new List<Token>();
        var i = 0;
        var glued = false;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (char.IsWhiteSpace(c)) { i++; glued = false; continue; }
            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-') { while (i < sql.Length && sql[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? sql.Length : end + 2;
                continue;
            }

            if (c == '\'')
            {
                var close = sql.IndexOf('\'', i + 1);
                tokens.Add(new Token("'", false, false));
                i = close < 0 ? sql.Length : close + 1;
            }
            else if (IsPart(c) || c is '[' or '"' or '`')
            {
                var text = new StringBuilder();
                while (i < sql.Length)
                {
                    c = sql[i];
                    if (c is '[' or '"' or '`')
                    {
                        var close = sql.IndexOf(c == '[' ? ']' : c, i + 1);
                        if (close < 0) { i = sql.Length; break; }
                        text.Append(sql, i + 1, close - i - 1);
                        i = close + 1;
                    }
                    else if (IsPart(c) || c == '.') { text.Append(c); i++; }
                    else break;
                }

                if (text.Length > 0) tokens.Add(new Token(text.ToString(), true, glued));
            }
            else { tokens.Add(new Token(c.ToString(), false, false)); i++; }

            glued = false;
        }

        return tokens;

        static bool IsPart(char c) => char.IsLetterOrDigit(c) || c is '_' or '#' or '@' or ':' or '$' or Hole;
    }
}
